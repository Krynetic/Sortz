using System.Numerics;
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
            int high = (int)((bits ^ ((bits >> 63) & long.MaxValue)) >> 32);
            Unsafe.Add(ref key, i) = (high & prefixMask) | i;
        }

        SimdSort.SortInt32(keys);

        // Gather before touching the input. The original doubles remain intact,
        // including both zero signs, subnormals and infinity representations.
        Span<double> ordered = stackalloc double[length];
        ref double output = ref MemoryMarshal.GetReference(ordered);
        for (i = 0; i < length; i++)
            Unsafe.Add(ref output, i) =
                Unsafe.Add(ref input, (int)((uint)Unsafe.Add(ref key, i) & indexMask));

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

        ordered.CopyTo(values);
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
