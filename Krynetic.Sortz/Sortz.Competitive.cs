using System.Numerics;
using System.Globalization;
using System.Buffers.Binary;
using System.Runtime.Intrinsics.X86;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // Called only for a non-NaN span of 64..256 elements with Vector512 support.
    // IEEE sign folding gives a monotone signed integer key. Retain the high
    // bits, use the low bits for the source index and compare full doubles
    // only inside equal-prefix groups. Never convert the actual double values.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void SortSmallDoubleProjected(Span<double> values)
    {
        int length = values.Length;
        int indexBits = BitOperations.Log2((uint)(length - 1)) + 1;
        uint indexMask = (1u << indexBits) - 1;
        int prefixMask = unchecked((int)~indexMask);
        Span<int> keys = stackalloc int[length];
        ref int key = ref MemoryMarshal.GetReference(keys);
        ref double input = ref MemoryMarshal.GetReference(values);
        var magnitude = Vector512.Create(long.MaxValue);
        var mask = Vector512.Create(prefixMask);
        var offsets = Vector512.Create(0, 1, 2, 3, 4, 5, 6, 7,
            8, 9, 10, 11, 12, 13, 14, 15);

        int i = 0;
        for (; i <= length - 16; i += 16)
        {
            var a = Vector512.LoadUnsafe(ref input, (nuint)i).AsInt64();
            var b = Vector512.LoadUnsafe(ref input, (nuint)(i + 8)).AsInt64();
            a = (a ^ ((a >> 63) & magnitude)) >> 32;
            b = (b ^ ((b >> 63) & magnitude)) >> 32;
            var packed = (Vector512.Narrow(a, b) & mask) |
                (offsets + Vector512.Create(i));
            packed.StoreUnsafe(ref key, (nuint)i);
        }
        for (; i < length; i++)
        {
            long bits = BitConverter.DoubleToInt64Bits(Unsafe.Add(ref input, i));
            int projectedHigh = (int)((bits ^ ((bits >> 63) & long.MaxValue)) >> 32);
            Unsafe.Add(ref key, i) = (projectedHigh & prefixMask) | i;
        }

        ulong low = 0, high = 0;
        bool repaired = length <= 128 && TryRepairSmallProjected(keys, out low, out high);
        Span<double> ordered = stackalloc double[length];
        if (repaired)
        {
            ApplySparseProjectedPermutation(values, keys, indexMask, low, high);
            ordered = values;
        }
        else
        {
            SimdSort.SortInt32(keys);
            // Gather before touching the input. The original doubles remain intact.
            ref double target = ref MemoryMarshal.GetReference(ordered);
            for (i = 0; i < length; i++)
                Unsafe.Add(ref target, i) =
                    Unsafe.Add(ref input, (int)((uint)Unsafe.Add(ref key, i) & indexMask));
        }
        ref double output = ref MemoryMarshal.GetReference(ordered);

        for (int next = 1; next < length; next++)
        {
            next = NextProjectedCollision(ref key, next, length, indexMask);
            if (next == length) break;
            int start = next - 1, end = next + 1;
            int prefix = Unsafe.Add(ref key, start) & prefixMask;
            while (end < length && (Unsafe.Add(ref key, end) & prefixMask) == prefix)
                end++;

            // Guard clustered inputs against quadratic collision repair.
            if (end - start > 16)
                ordered.Slice(start, end - start).Sort();
            else
                for (i = next; i < end; i++)
                {
                    double value = Unsafe.Add(ref output, i);
                    int j = i;
                    while (j > start && Unsafe.Add(ref output, j - 1) > value)
                    {
                        Unsafe.Add(ref output, j) = Unsafe.Add(ref output, j - 1);
                        j--;
                    }
                    Unsafe.Add(ref output, j) = value;
                }
            next = end;
        }

        if (!repaired) ordered.CopyTo(values);
    }

    // Sort only endpoints of adjacent inversions, then verify the entire span.
    // If displaced keys were not all captured, the caller sorts the still-valid
    // permutation using its original full SIMD network.
    // The mask is bounded to 128 positions; no value is dropped or fabricated.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool TryRepairSmallProjected(Span<int> keys, out ulong low, out ulong high)
    {
        low = high = 0;
        int length = keys.Length;
        ref int data = ref MemoryMarshal.GetReference(keys);
        ulong first = Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(
            Vector512.LoadUnsafe(ref data), Vector512.LoadUnsafe(ref data, 1)));
        if (BitOperations.PopCount(first) > 4)
            return false;

        int i;
        if (length == 128)
        {
            // Fixed shifts avoid the variable UInt128 shifts on this hot path.
            // Each bit denotes the LEFT endpoint of an inverted adjacent pair.
            ulong a = first |
                (ProjectedInversionMask(ref data, 16) << 16) |
                (ProjectedInversionMask(ref data, 32) << 32) |
                (ProjectedInversionMask(ref data, 48) << 48);
            ulong b = ProjectedInversionMask(ref data, 64) |
                (ProjectedInversionMask(ref data, 80) << 16) |
                (ProjectedInversionMask(ref data, 96) << 32) |
                (ProjectedInversionMask(ref data, 111) << 47);
            low = a | (a << 1);
            high = b | (b << 1) | (a >> 63);
        }
        else
        {
            UInt128 inversions = (UInt128)first << 1;
            i = 17;
            for (; i <= length - 16; i += 16)
                inversions |= (UInt128)ProjectedInversionMask(ref data, i - 1) << i;

            // Overlap the last vector to cover all remaining adjacent pairs.
            if (i < length)
            {
                int tail = length - 16;
                inversions |= (UInt128)ProjectedInversionMask(ref data, tail - 1) << tail;
            }

            UInt128 positions = inversions | (inversions >> 1);
            low = (ulong)positions;
            high = (ulong)(positions >> 64);
        }

        if ((low | high) == 0) return true;
        int count = BitOperations.PopCount(low) + BitOperations.PopCount(high);
        if (count > 32) return false;

        Span<int> candidates = stackalloc int[count];
        ref int buffer = ref MemoryMarshal.GetReference(candidates);
        int n = 0;
        for (ulong bits = low; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref buffer, n++) = Unsafe.Add(ref data, BitOperations.TrailingZeroCount(bits));
        for (ulong bits = high; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref buffer, n++) = Unsafe.Add(ref data, 64 + BitOperations.TrailingZeroCount(bits));

        if (count >= 8)
            SimdSort.SortInt32(candidates);
        else
            candidates.Sort();

        n = 0;
        for (ulong bits = low; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref data, BitOperations.TrailingZeroCount(bits)) = Unsafe.Add(ref buffer, n++);
        for (ulong bits = high; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref data, 64 + BitOperations.TrailingZeroCount(bits)) = Unsafe.Add(ref buffer, n++);

        // Only accept a fully ordered result. Unlike heuristic sampling,
        // this check covers every adjacent pair, including the final lane.
        for (i = 1; i <= length - 16; i += 16)
            if (Vector512.GreaterThanAny(
                Vector512.LoadUnsafe(ref data, (nuint)(i - 1)),
                Vector512.LoadUnsafe(ref data, (nuint)i)))
                return false;
        if (i < length)
            return !Vector512.GreaterThanAny(
                Vector512.LoadUnsafe(ref data, (nuint)(length - 17)),
                Vector512.LoadUnsafe(ref data, (nuint)(length - 16)));
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ProjectedInversionMask(ref int data, int left) =>
        Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(
            Vector512.LoadUnsafe(ref data, (nuint)left),
            Vector512.LoadUnsafe(ref data, (nuint)(left + 1))));

    // Two overlapping vectors cover all 127 adjacent byte pairs. Repair
    // only sparse inversion endpoints; the SIMD network handles dense input
    // or an unsuccessful repair of the still-valid permutation.
    private static bool TryRepairByte128(Span<byte> values)
    {
        ref byte data = ref MemoryMarshal.GetReference(values);
        ulong a = Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(
            Vector512.LoadUnsafe(ref data), Vector512.LoadUnsafe(ref data, 1)));
        if (BitOperations.PopCount(a) > 12) return false;
        ulong b = Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(
            Vector512.LoadUnsafe(ref data, 63), Vector512.LoadUnsafe(ref data, 64)));
        ulong low = a | (a << 1);
        ulong high = b | (b >> 1) | (a >> 63);
        // b bit zero represents pair (63,64); all other bits represent
        // right endpoints in the upper half.
        int count = BitOperations.PopCount(low) + BitOperations.PopCount(high);
        if (count > 32) return false;
        if (count == 0) return true;
        Span<byte> candidates = stackalloc byte[32];
        int n = 0;
        for (ulong bits = low; bits != 0; bits &= bits - 1)
            candidates[n++] = Unsafe.Add(ref data, BitOperations.TrailingZeroCount(bits));
        for (ulong bits = high; bits != 0; bits &= bits - 1)
            candidates[n++] = Unsafe.Add(ref data, 64 + BitOperations.TrailingZeroCount(bits));
        candidates[..count].Sort();
        n = 0;
        for (ulong bits = low; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref data, BitOperations.TrailingZeroCount(bits)) = candidates[n++];
        for (ulong bits = high; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref data, 64 + BitOperations.TrailingZeroCount(bits)) = candidates[n++];
        return !Vector512.GreaterThanAny(Vector512.LoadUnsafe(ref data), Vector512.LoadUnsafe(ref data, 1)) &&
            !Vector512.GreaterThanAny(Vector512.LoadUnsafe(ref data, 63), Vector512.LoadUnsafe(ref data, 64));
    }

    // Exact sparse repair for decimal: unlike compaction, do not move the
    // ordered majority or rent storage. Reject random inputs early and
    // validate all boundaries of the candidate permutation before writing.
    private static bool TryRepairSmallDecimal(Span<decimal> values)
    {
        ref decimal data = ref MemoryMarshal.GetReference(values);
        int length = values.Length;
        Span<int> positions = stackalloc int[32];
        Span<decimal> candidates = stackalloc decimal[32];
        int count = 0, last = -1, inversions = 0;
        for (int i = 1; i < length; i++)
        {
            if (decimal.Compare(Unsafe.Add(ref data, i - 1), Unsafe.Add(ref data, i)) <= 0)
                continue;
            if (++inversions > 16 || (i <= 16 && inversions > 4)) return false;
            if (last != i - 1)
            {
                if (count == 32) return false;
                positions[count] = i - 1;
                candidates[count++] = Unsafe.Add(ref data, i - 1);
            }
            if (count == 32) return false;
            positions[count] = i;
            candidates[count++] = Unsafe.Add(ref data, i);
            last = i;
        }
        if (count == 0) return true;
        candidates[..count].Sort();
        for (int i = 0; i < count; i++)
        {
            int position = positions[i];
            decimal value = candidates[i];
            if (position != 0 && (i == 0 || positions[i - 1] != position - 1) &&
                decimal.Compare(Unsafe.Add(ref data, position - 1), value) > 0)
                return false;
            if (position + 1 != length && (i + 1 == count || positions[i + 1] != position + 1) &&
                decimal.Compare(value, Unsafe.Add(ref data, position + 1)) > 0)
                return false;
        }
        for (int i = 0; i < count; i++)
            Unsafe.Add(ref data, positions[i]) = candidates[i];
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint SingleInversionMask(ref float data, int index)
    {
        var a = Vector512.LoadUnsafe(ref data, (nuint)index);
        var b = Vector512.LoadUnsafe(ref data, (nuint)(index + 1));
        // CompareTo puts all NaNs before numbers, and both zeros compare equal.
        var inversion = Vector512.GreaterThan(a, b) |
            (Vector512.Equals(a, a) & ~Vector512.Equals(b, b));
        return (uint)Vector512.ExtractMostSignificantBits(inversion);
    }

    private static bool TryRepairSingleEndpoints(Span<float> values)
    {
        int length = values.Length;
        ref float data = ref MemoryMarshal.GetReference(values);
        if (BitOperations.PopCount(SingleInversionMask(ref data, 0)) > 4)
            return false;
        int stride = length >> 2;
        for (int block = 1; block <= 3; block++)
            if (BitOperations.PopCount(SingleInversionMask(ref data, block * stride)) > 5)
                return false;

        int capacity = length / 6;
        Span<int> positions = stackalloc int[capacity];
        Span<float> candidates = stackalloc float[capacity];
        int count = 0, last = -1;
        int index = 0;
        for (; index <= length - 17; index += 16)
        {
            uint mask = SingleInversionMask(ref data, index);
            while (mask != 0)
            {
                int position = index + BitOperations.TrailingZeroCount(mask);
                mask &= mask - 1;
                if (position != last)
                {
                    if (count == capacity) return false;
                    positions[count] = position;
                    candidates[count++] = Unsafe.Add(ref data, position);
                }
                if (count == capacity) return false;
                last = position + 1;
                positions[count] = last;
                candidates[count++] = Unsafe.Add(ref data, last);
            }
        }
        for (; index < length - 1; index++)
        {
            if (Unsafe.Add(ref data, index).CompareTo(Unsafe.Add(ref data, index + 1)) <= 0)
                continue;
            if (index != last)
            {
                if (count == capacity) return false;
                positions[count] = index;
                candidates[count++] = Unsafe.Add(ref data, index);
            }
            if (count == capacity) return false;
            last = index + 1;
            positions[count] = last;
            candidates[count++] = Unsafe.Add(ref data, last);
        }
        if (count == 0) return true;
        SortSingle(candidates[..count]);
        for (int i = 0; i < count; i++)
        {
            int position = positions[i];
            float value = candidates[i];
            if (position != 0 && (i == 0 || positions[i - 1] != position - 1) &&
                Unsafe.Add(ref data, position - 1).CompareTo(value) > 0)
                return false;
            if (position + 1 != length && (i + 1 == count || positions[i + 1] != position + 1) &&
                value.CompareTo(Unsafe.Add(ref data, position + 1)) > 0)
                return false;
        }
        for (int i = 0; i < count; i++)
            Unsafe.Add(ref data, positions[i]) = candidates[i];
        return true;
    }

    // Direct repair for supported 32/64-bit integer lanes. On failure the
    // input is still a permutation, so the existing SIMD sort remains exact.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool TryRepairSmallInteger<T>(Span<T> values)
        where T : unmanaged, IComparable<T>
    {
        int length = values.Length;
        int width = Vector512<T>.Count;
        ref T data = ref MemoryMarshal.GetReference(values);
        UInt128 inversions = 0;
        int i = 1;
        int probe = 0;
        for (; i <= 16; i += width)
        {
            ulong mask = Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(
                Vector512.LoadUnsafe(ref data, (nuint)(i - 1)),
                Vector512.LoadUnsafe(ref data, (nuint)i)));
            probe += BitOperations.PopCount(mask);
            if (probe > 4) return false;
            inversions |= (UInt128)mask << i;
        }
        for (; i <= length - width; i += width)
        {
            ulong mask = Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(
                Vector512.LoadUnsafe(ref data, (nuint)(i - 1)),
                Vector512.LoadUnsafe(ref data, (nuint)i)));
            inversions |= (UInt128)mask << i;
        }
        if (i < length)
        {
            int tail = length - width;
            ulong mask = Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(
                Vector512.LoadUnsafe(ref data, (nuint)(tail - 1)),
                Vector512.LoadUnsafe(ref data, (nuint)tail)));
            inversions |= (UInt128)mask << tail;
        }
        if (inversions == 0) return true;
        UInt128 positions = inversions | (inversions >> 1);
        ulong low = (ulong)positions, high = (ulong)(positions >> 64);
        int count = BitOperations.PopCount(low) + BitOperations.PopCount(high);
        if (count > 32) return false;

        Span<T> candidates = stackalloc T[count];
        ref T scratch = ref MemoryMarshal.GetReference(candidates);
        int n = 0;
        for (ulong bits = low; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref scratch, n++) = Unsafe.Add(ref data, BitOperations.TrailingZeroCount(bits));
        for (ulong bits = high; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref scratch, n++) = Unsafe.Add(ref data, 64 + BitOperations.TrailingZeroCount(bits));

        candidates.Sort();

        n = 0;
        for (ulong bits = low; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref data, BitOperations.TrailingZeroCount(bits)) = Unsafe.Add(ref scratch, n++);
        for (ulong bits = high; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref data, 64 + BitOperations.TrailingZeroCount(bits)) = Unsafe.Add(ref scratch, n++);

        for (i = 1; i <= length - width; i += width)
            if (Vector512.GreaterThanAny(
                Vector512.LoadUnsafe(ref data, (nuint)(i - 1)),
                Vector512.LoadUnsafe(ref data, (nuint)i)))
                return false;
        return i >= length || !Vector512.GreaterThanAny(
            Vector512.LoadUnsafe(ref data, (nuint)(length - width - 1)),
            Vector512.LoadUnsafe(ref data, (nuint)(length - width)));
    }

    // The verified sparse key repair leaves all unmarked source indices in
    // place. Gather the marked references/values before writing any of them.
    // Inline arrays keep reference-containing scratch visible to the GC.
    [InlineArray(32)]
    private struct SparseProjectedBuffer<T>
    {
        private T element;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ApplySparseProjectedPermutation<T>(Span<T> values, ReadOnlySpan<int> keys,
        uint indexMask, ulong low, ulong high)
    {
        if ((low | high) == 0) return;
        SparseProjectedBuffer<T> buffer = default;
        ref T input = ref MemoryMarshal.GetReference(values);
        ref T scratch = ref buffer[0];
        ref int key = ref MemoryMarshal.GetReference(keys);
        int n = 0;

        for (ulong bits = low; bits != 0; bits &= bits - 1)
        {
            int p = BitOperations.TrailingZeroCount(bits);
            Unsafe.Add(ref scratch, n++) =
                Unsafe.Add(ref input, (int)((uint)Unsafe.Add(ref key, p) & indexMask));
        }
        for (ulong bits = high; bits != 0; bits &= bits - 1)
        {
            int p = 64 + BitOperations.TrailingZeroCount(bits);
            Unsafe.Add(ref scratch, n++) =
                Unsafe.Add(ref input, (int)((uint)Unsafe.Add(ref key, p) & indexMask));
        }

        n = 0;
        for (ulong bits = low; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref input, BitOperations.TrailingZeroCount(bits)) = Unsafe.Add(ref scratch, n++);
        for (ulong bits = high; bits != 0; bits &= bits - 1)
            Unsafe.Add(ref input, 64 + BitOperations.TrailingZeroCount(bits)) = Unsafe.Add(ref scratch, n++);
    }

    // Callers establish little-endian BMI2 support and at least 64 elements.
    // Every code unit must share the same high bits. Removing those shared
    // bits is an exact ordinal prefix projection, not an ASCII assumption.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool TryPackAlignedOrdinal32(ReadOnlySpan<string?> values, Span<int> keys,
        uint symbolMask, int indexBits)
    {
        string? first = values[0];
        if (first is null || first.Length < 4) return false;
        const ulong lanes = 0x0001000100010001UL;
        ulong mask = symbolMask * lanes;
        ulong repeatedBase = ((ulong)first[0] & ~(ulong)symbolMask) * lanes;
        ulong reversedMask = BinaryPrimitives.ReverseEndianness(mask);
        ref string? source = ref MemoryMarshal.GetReference(values);
        ref int destination = ref MemoryMarshal.GetReference(keys);
        for (int i = 0; i < values.Length; i++)
        {
            string? value = Unsafe.Add(ref source, i);
            if (value is null || value.Length < 4) return false;
            ulong raw = ReadOrdinal4(value);
            if ((raw & ~mask) != repeatedBase) return false;
            ulong prefix = Bmi2.X64.ParallelBitExtract(BinaryPrimitives.ReverseEndianness(raw), reversedMask);
            Unsafe.Add(ref destination, i) = (int)((prefix << indexBits) | (uint)i);
        }
        return true;
    }

    // The default string comparer is culture-sensitive. Capture the current
    // CompareInfo once, avoid repeated comparer dispatch, and keep the two
    // monotonic directions in separate loops. Equal collation keys are valid.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool TryOrderedCultureStrings(Span<string?> values)
    {
        CompareInfo compare = CultureInfo.CurrentCulture.CompareInfo;
        ref string? data = ref MemoryMarshal.GetReference(values);
        string? previous = data;
        int length = values.Length;
        int i = 1, order = 0;
        for (; i < length; i++)
        {
            string? current = Unsafe.Add(ref data, i);
            order = compare.Compare(previous, current, CompareOptions.None);
            previous = current;
            if (order != 0) break;
        }
        if (i == length) return true;
        if (order > 0)
        {
            for (++i; i < length; i++)
            {
                string? current = Unsafe.Add(ref data, i);
                if (compare.Compare(previous, current, CompareOptions.None) < 0)
                    return false;
                previous = current;
            }
            values.Reverse();
        }
        else
        {
            for (++i; i < length; i++)
            {
                string? current = Unsafe.Add(ref data, i);
                if (compare.Compare(previous, current, CompareOptions.None) > 0)
                    return false;
                previous = current;
            }
        }
        return true;
    }

    // Only read four UTF-16 units after the caller has checked Length >= 4.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ReadOrdinal4(string value) =>
        Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<char, byte>(
            ref MemoryMarshal.GetReference(value.AsSpan())));

    // Little-endian input: reverse the four 16-bit lanes (not their bytes).
    // Unsigned comparison of the result is lexicographic UTF-16 comparison.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong OrdinalPrefix4(string value)
    {
        ulong raw = ReadOrdinal4(value);
        return BitOperations.RotateLeft(
            ((raw & 0x0000ffff0000ffffUL) << 16) |
            ((raw >> 16) & 0x0000ffff0000ffffUL), 32);
    }
}
