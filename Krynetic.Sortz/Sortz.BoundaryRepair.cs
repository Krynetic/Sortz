using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // CompareTo places every NaN before numeric values. Strip boundary runs
    // without transforming or reordering individual NaN bit patterns.
    private static bool TryOrderedFloating<T>(Span<T> values)
        where T : unmanaged, IFloatingPointIeee754<T>, IComparable<T>
    {
        if (values.Length < 2) return true;
        if (T.IsNaN(values[0]))
        {
            int first = 1;
            while (first < values.Length && T.IsNaN(values[first])) first++;
            return TryOrderedNumeric(values[first..]);
        }

        if (!T.IsNaN(values[^1])) return TryOrderedNumeric(values);

        int end = values.Length - 1;
        while (end > 0 && T.IsNaN(values[end - 1])) end--;
        Span<T> numbers = values[..end];
        bool descending = numbers[0].CompareTo(numbers[^1]) >= 0;
        if (!TryOrderedNumeric(numbers, reverseDescending: false)) return false;

        // A descending numeric run plus trailing NaNs needs just one reversal.
        // An ascending run plus trailing NaNs needs a rotation instead.
        if (!descending) numbers.Reverse();
        values.Reverse();
        return true;
    }

    private readonly struct OrdinalRepairComparer : IComparer<string?>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Compare(string? a, string? b) => string.CompareOrdinal(a, b);
    }

    private readonly struct CultureRepairComparer(CompareInfo compare) : IComparer<string?>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Compare(string? a, string? b) => compare.Compare(a, b, CompareOptions.None);
    }

    private readonly struct ComparableRepairComparer<T> : IComparer<T>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Compare(T a, T b) => ComparableReference(a).CompareTo(b);
    }

    // Sort only inversion endpoints, leaving the monotonic remainder intact.
    // Validate every affected boundary before writing any candidate back.
    // Dense disorder and cases that require moving unselected keys fall back.
    private static bool TryRepairEndpoints<T, TComparer>(Span<T> values, TComparer comparer)
        where TComparer : struct, IComparer<T>
    {
        int length = values.Length;
        if (length < 64 || length > 65536) return false;
        ref T source = ref MemoryMarshal.GetReference(values);
        for (int block = 0; block < 4; block++)
        {
            int start = 1 + (length >> 2) * block;
            int inversions = 0;
            for (int i = start; i < start + 8; i++)
                if (comparer.Compare(Unsafe.Add(ref source, i - 1), Unsafe.Add(ref source, i)) > 0 &&
                    ++inversions > 2)
                    return false;
        }

        int capacity = length >> 2;
        int[]? rentedPositions = null;
        T[]? rentedCandidates = null;
        try
        {
            Span<int> positions = capacity <= 1024 ? stackalloc int[capacity] :
                (rentedPositions = ArrayPool<int>.Shared.Rent(capacity)).AsSpan(0, capacity);
            ReferenceRepairBuffer<T> local = default;
            Span<T> localSpan = local;
            Span<T> candidates = capacity <= localSpan.Length ? localSpan[..capacity] :
                (rentedCandidates = ArrayPool<T>.Shared.Rent(capacity)).AsSpan(0, capacity);

            int count = 0, last = -1;
            T previous = source;
            for (int i = 1; i < length; i++)
            {
                T current = Unsafe.Add(ref source, i);
                if (comparer.Compare(previous, current) > 0)
                {
                    bool adjacent = last == i - 1;
                    if (count > capacity - (adjacent ? 1 : 2)) return false;
                    if (!adjacent)
                    {
                        positions[count] = i - 1;
                        candidates[count++] = previous;
                    }
                    positions[count] = i;
                    candidates[count++] = current;
                    last = i;
                }
                previous = current;
            }

            if (count == 0) return true;
            if (typeof(TComparer) == typeof(OrdinalRepairComparer))
                SortOrdinalPacked(MemoryMarshal.CreateSpan(
                    ref Unsafe.As<T, string?>(ref MemoryMarshal.GetReference(candidates)), count));
            else if (typeof(T) == typeof(decimal))
                SortDecimal(MemoryMarshal.CreateSpan(
                    ref Unsafe.As<T, decimal>(ref MemoryMarshal.GetReference(candidates)), count));
            else
                IntroSort(candidates[..count], comparer, 2 * (BitOperations.Log2((uint)count) + 1));

            for (int i = 0; i < count; i++)
            {
                int position = positions[i];
                T candidate = candidates[i];
                if (position != 0 && (i == 0 || positions[i - 1] != position - 1) &&
                    comparer.Compare(Unsafe.Add(ref source, position - 1), candidate) > 0)
                    return false;
                if (position + 1 != length && (i + 1 == count || positions[i + 1] != position + 1) &&
                    comparer.Compare(candidate, Unsafe.Add(ref source, position + 1)) > 0)
                    return false;
            }

            for (int i = 0; i < count; i++)
                Unsafe.Add(ref source, positions[i]) = candidates[i];
            return true;
        }
        finally
        {
            if (rentedCandidates is not null) ArrayPool<T>.Shared.Return(rentedCandidates,
                clearArray: RuntimeHelpers.IsReferenceOrContainsReferences<T>());
            if (rentedPositions is not null) ArrayPool<int>.Shared.Return(rentedPositions);
        }
    }
}
