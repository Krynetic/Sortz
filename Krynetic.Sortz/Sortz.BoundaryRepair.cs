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

    // Sort only inversion endpoints, leaving the monotonic remainder intact.
    // Validate every affected boundary before writing any candidate back.
    // Dense disorder and cases that require moving unselected keys fall back.
    private static bool TryRepairStringEndpoints<TComparer>(Span<string?> values, TComparer comparer)
        where TComparer : struct, IComparer<string?>
    {
        int length = values.Length;
        if (length < 64 || length > 65536) return false;
        ref string? source = ref MemoryMarshal.GetReference(values);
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
        string?[]? rentedCandidates = null;
        try
        {
            Span<int> positions = capacity <= 1024 ? stackalloc int[capacity] :
                (rentedPositions = ArrayPool<int>.Shared.Rent(capacity)).AsSpan(0, capacity);
            ReferenceRepairBuffer<string?> local = default;
            Span<string?> localSpan = local;
            Span<string?> candidates = capacity <= localSpan.Length ? localSpan[..capacity] :
                (rentedCandidates = ArrayPool<string?>.Shared.Rent(capacity)).AsSpan(0, capacity);

            int count = 0, last = -1;
            string? previous = source;
            for (int i = 1; i < length; i++)
            {
                string? current = Unsafe.Add(ref source, i);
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
                SortOrdinalPacked(candidates[..count]);
            else
                IntroSort(candidates[..count], comparer, 2 * (BitOperations.Log2((uint)count) + 1));

            for (int i = 0; i < count; i++)
            {
                int position = positions[i];
                string? candidate = candidates[i];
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
            if (rentedCandidates is not null) ArrayPool<string?>.Shared.Return(rentedCandidates, clearArray: true);
            if (rentedPositions is not null) ArrayPool<int>.Shared.Return(rentedPositions);
        }
    }
}
