using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // A sorted projection is a permutation of the original source indices.
    // Mark completed cycles by restoring identity indices, retaining every
    // prefix bit for the exact collision repair that follows.
    private static void ApplyProjectedCycles<T, TIndex>(Span<T> values, Span<TIndex> keys, TIndex mask)
        where TIndex : unmanaged, IBinaryInteger<TIndex>
    {
        ref T data = ref MemoryMarshal.GetReference(values);
        ref TIndex projected = ref MemoryMarshal.GetReference(keys);
        for (int i = 0; i < keys.Length; i++)
        {
            int source = int.CreateTruncating(Unsafe.Add(ref projected, i) & mask);
            if (source == i) continue;
            T saved = Unsafe.Add(ref data, i);
            int destination = i;
            do
            {
                ref TIndex key = ref Unsafe.Add(ref projected, destination);
                source = int.CreateTruncating(key & mask);
                key = (key & ~mask) | TIndex.CreateTruncating(destination);
                Unsafe.Add(ref data, destination) = source == i ? saved : Unsafe.Add(ref data, source);
                destination = source;
            } while (destination != i);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SortBoolean128(ref byte data)
    {
        int count = BitOperations.PopCount(Vector512.ExtractMostSignificantBits(
            Vector512.Equals(Vector512.LoadUnsafe(ref data), Vector512<byte>.Zero))) +
            BitOperations.PopCount(Vector512.ExtractMostSignificantBits(
                Vector512.Equals(Vector512.LoadUnsafe(ref data, 64), Vector512<byte>.Zero)));
        ReadOnlySpan<byte> indices = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63];
        var lanes = Vector512.LoadUnsafe(ref MemoryMarshal.GetReference(indices));
        var threshold = Vector512.Create((byte)count);
        var one = Vector512.Create((byte)1);
        (Vector512.GreaterThanOrEqual(lanes, threshold) & one).StoreUnsafe(ref data);
        (Vector512.GreaterThanOrEqual(lanes + Vector512.Create((byte)64), threshold) & one).StoreUnsafe(ref data, 64);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong WideInversionMask(ref ulong words, int left, bool signed, bool descending)
    {
        var a = Vector512.LoadUnsafe(ref words, (nuint)left * 2);
        var b = Vector512.LoadUnsafe(ref words, (nuint)(left + 1) * 2);
        return descending ? WideInversionMask(b, a, signed) : WideInversionMask(a, b, signed);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong WideInversionMask(Vector512<ulong> a, Vector512<ulong> b, bool signed)
    {
        // Full-width random keys almost never share the high 64 bits.
        // Strictly ordered high lanes prove all four comparisons at once.
        ulong less = signed
            ? Vector512.ExtractMostSignificantBits(Vector512.LessThan(a.AsInt64(), b.AsInt64()))
            : Vector512.ExtractMostSignificantBits(Vector512.LessThan(a, b));
        if ((less & 0xaaUL) == 0xaaUL) return 0;
        ulong greater = Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(a, b));
        ulong high = signed
            ? Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(a.AsInt64(), b.AsInt64())) >> 1
            : greater >> 1;
        ulong equal = Vector512.ExtractMostSignificantBits(Vector512.Equals(a, b)) >> 1;
        return (high | (equal & greater)) & 0x55UL;
    }

    private static bool TryReverseOrderedWide<T>(Span<T> values) where T : unmanaged, IComparable<T>
    {
        const int Width = 4;
        bool signed = typeof(T) == typeof(Int128);
        int length = values.Length;
        ref T input = ref MemoryMarshal.GetReference(values);
        ref ulong words = ref Unsafe.As<T, ulong>(ref input);
        var order = Vector512.Create(6UL, 7UL, 4UL, 5UL, 2UL, 3UL, 0UL, 1UL);
        int left = 0, right = length;

        for (; right - left >= 2 * Width; left += Width, right -= Width)
        {
            int other = right - Width;
            var lower = Vector512.LoadUnsafe(ref words, (nuint)left * 2);
            var upper = Vector512.LoadUnsafe(ref words, (nuint)other * 2);
            if (WideInversionMask(Vector512.LoadUnsafe(ref words, (nuint)(left + 1) * 2), lower, signed) != 0 ||
                WideInversionMask(upper, Vector512.LoadUnsafe(ref words, (nuint)(other - 1) * 2), signed) != 0)
            {
                RestoreWideEnds(ref words, left, length, order);
                return false;
            }
            Vector512.Shuffle(upper, order).StoreUnsafe(ref words, (nuint)left * 2);
            Vector512.Shuffle(lower, order).StoreUnsafe(ref words, (nuint)other * 2);
        }

        for (int i = left + 1; i < right; i++)
        {
            if (Unsafe.Add(ref input, i - 1).CompareTo(Unsafe.Add(ref input, i)) < 0)
            {
                RestoreWideEnds(ref words, left, length, order);
                return false;
            }
        }

        values[left..right].Reverse();
        return true;
    }

    private static void RestoreWideEnds(ref ulong words, int paired, int length, Vector512<ulong> order)
    {
        for (int i = 0; i < paired; i += 4)
        {
            int other = length - 4 - i;
            var lower = Vector512.LoadUnsafe(ref words, (nuint)i * 2);
            var upper = Vector512.LoadUnsafe(ref words, (nuint)other * 2);
            Vector512.Shuffle(upper, order).StoreUnsafe(ref words, (nuint)i * 2);
            Vector512.Shuffle(lower, order).StoreUnsafe(ref words, (nuint)other * 2);
        }
    }

    // Only the inversion endpoints can change on sparse transpositions.
    // Failure leaves a valid permutation for the general projected sorter.
    private static bool TryRepairSmallWide(Span<UInt128> values)
    {
        int length = values.Length;
        ref UInt128 input = ref MemoryMarshal.GetReference(values);
        ref ulong words = ref Unsafe.As<UInt128, ulong>(ref input);
        UInt128 inversions = 0;
        int i = 0, count = 0;
        for (; i <= length - 5; i += 4)
        {
            ulong mask = WideInversionMask(ref words, i, false, false);
            if (mask == 0) continue;
            count += BitOperations.PopCount(mask);
            if (count > 16 || (i < 16 && count > 4)) return false;
            uint packed = (uint)((mask & 1) | ((mask >> 1) & 2) |
                ((mask >> 2) & 4) | ((mask >> 3) & 8));
            inversions |= (UInt128)packed << i;
        }
        for (; i < length - 1; i++)
            if (Unsafe.Add(ref input, i) > Unsafe.Add(ref input, i + 1))
                inversions |= UInt128.One << i;
        UInt128 positions = inversions | (inversions << 1);
        ulong low = (ulong)positions, high = (ulong)(positions >> 64);
        count = BitOperations.PopCount(low) + BitOperations.PopCount(high);
        if (count == 0) return true;
        if (count > 32) return false;
        Span<UInt128> candidates = stackalloc UInt128[count];
        int n = 0;
        for (ulong bits = low; bits != 0; bits &= bits - 1)
            candidates[n++] = Unsafe.Add(ref input, BitOperations.TrailingZeroCount(bits));
        for (ulong bits = high; bits != 0; bits &= bits - 1)
            candidates[n++] = Unsafe.Add(ref input, 64 + BitOperations.TrailingZeroCount(bits));
        candidates.Sort();
        n = 0;
        for (ulong bits = low; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref input, BitOperations.TrailingZeroCount(bits)) = candidates[n++];
        for (ulong bits = high; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref input, 64 + BitOperations.TrailingZeroCount(bits)) = candidates[n++];
        return TryOrderedUInt128(values);
    }
}
