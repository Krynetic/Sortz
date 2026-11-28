using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // Called only for signed/unsigned 64-bit integers on AVX-512.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool CheckOrdered64<T>(ref T data, int length, int i, bool descending)
        where T : unmanaged, IComparable<T>
    {
        for (; i <= length - 32; i += 32)
        {
            var a = AdjacentDisorder64(ref data, i, descending);
            var b = AdjacentDisorder64(ref data, i + 8, descending);
            var c = AdjacentDisorder64(ref data, i + 16, descending);
            var d = AdjacentDisorder64(ref data, i + 24, descending);
            if (Vector512.ExtractMostSignificantBits(a | b | c | d) != 0) return false;
        }
        for (; i <= length - 8; i += 8)
            if (Vector512.ExtractMostSignificantBits(AdjacentDisorder64(ref data, i, descending)) != 0)
                return false;
        return i == length || Vector512.ExtractMostSignificantBits(
            AdjacentDisorder64(ref data, length - 8, descending)) == 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<T> AdjacentDisorder64<T>(ref T data, int i, bool descending)
        where T : unmanaged
    {
        var a = Vector512.LoadUnsafe(ref data, (nuint)(i - 1));
        var b = Vector512.LoadUnsafe(ref data, (nuint)i);
        return descending ? Vector512.LessThan(a, b) : Vector512.GreaterThan(a, b);
    }

    // Gather only inversion endpoints, sort those keys and validate the
    // boundaries adjacent to each changed slot. A failed check preserves
    // the entire permutation, so the caller can still sort exactly.
    private static bool TryRepairSparseVector<T>(Span<T> values)
        where T : unmanaged, IComparable<T>
    {
        int length = values.Length;
        int capacity = length >> 2;
        int width = Vector512<T>.Count;
        int[]? rentedPositions = null;
        T[]? rentedCandidates = null;
        try
        {
            Span<int> positions = capacity <= 1024 ? stackalloc int[capacity] :
                (rentedPositions = ArrayPool<int>.Shared.Rent(capacity)).AsSpan(0, capacity);
            Span<T> candidates = capacity <= 512 ? stackalloc T[capacity] :
                (rentedCandidates = ArrayPool<T>.Shared.Rent(capacity)).AsSpan(0, capacity);
            ref T data = ref MemoryMarshal.GetReference(values);
            int count = 0, last = -1, i = 1;
            for (; i <= length - width; i += width)
            {
                var a = Vector512.LoadUnsafe(ref data, (nuint)(i - 1));
                var b = Vector512.LoadUnsafe(ref data, (nuint)i);
                var ordered = Vector512.LessThanOrEqual(a, b);
                if (typeof(T) == typeof(float)) ordered |= ~Vector512.Equals(a, a);
                uint mask = (uint)(~Vector512.ExtractMostSignificantBits(ordered)) &
                    ((1u << width) - 1u);
                while (mask != 0)
                {
                    int right = i + BitOperations.TrailingZeroCount(mask);
                    mask &= mask - 1;
                    if (!AddSparsePair(ref data, positions, candidates, ref count, ref last, right))
                        return false;
                }
            }
            for (; i < length; i++)
                if (Unsafe.Add(ref data, i - 1).CompareTo(Unsafe.Add(ref data, i)) > 0 &&
                    !AddSparsePair(ref data, positions, candidates, ref count, ref last, i))
                    return false;

            if (count == 0) return true;
            // Directly use the existing exact sorters for these candidates.
            // Their count is bounded to one quarter of the original length.
            Sort(candidates[..count]);
            for (int j = 0; j < count; j++)
            {
                int index = positions[j];
                T key = candidates[j];
                if (index != 0 && (j == 0 || positions[j - 1] != index - 1) &&
                    Unsafe.Add(ref data, index - 1).CompareTo(key) > 0)
                    return false;
                if (index + 1 != length && (j + 1 == count || positions[j + 1] != index + 1) &&
                    key.CompareTo(Unsafe.Add(ref data, index + 1)) > 0)
                    return false;
            }
            for (int j = 0; j < count; j++)
                Unsafe.Add(ref data, positions[j]) = candidates[j];
            return true;
        }
        finally
        {
            if (rentedPositions is not null) ArrayPool<int>.Shared.Return(rentedPositions);
            if (rentedCandidates is not null) ArrayPool<T>.Shared.Return(rentedCandidates);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool AddSparsePair<T>(ref T data, Span<int> positions, Span<T> candidates,
        ref int count, ref int last, int right)
    {
        bool adjacent = last == right - 1;
        if (count > positions.Length - (adjacent ? 1 : 2)) return false;
        if (!adjacent)
        {
            positions[count] = right - 1;
            candidates[count++] = Unsafe.Add(ref data, right - 1);
        }
        positions[count] = right;
        candidates[count++] = Unsafe.Add(ref data, right);
        last = right;
        return true;
    }
}
