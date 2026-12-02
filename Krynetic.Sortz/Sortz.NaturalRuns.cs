using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // A rising run followed by a falling run can be merged by consuming the two
    // ends. Sampling only determines whether to attempt a full validation.
    private static bool TryMergeBitonicIntegerRuns<T>(Span<T> values)
        where T : unmanaged, IBinaryInteger<T>
    {
        int length = values.Length;
        if (values[0] > values[1] || values[^2] < values[^1] ||
            values[length / 4] > values[length / 4 + 1] ||
            values[length - length / 4 - 1] < values[length - length / 4])
            return false;

        int low = 1, high = length - 1;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (values[middle - 1] <= values[middle]) low = middle + 1;
            else high = middle;
        }

        int split = low;
        int width = Vector512<T>.Count;
        if (split <= width || length - split <= width)
            return false;

        ref T input = ref MemoryMarshal.GetReference(values);
        ref T second = ref Unsafe.Add(ref input, split);
        if (!IsOrderedVector512<T, AscendingOrder>(ref input, 1, split) ||
            !IsOrderedVector512<T, DescendingOrder>(ref second, 1, length - split))
            return false;

        T[]? rented = null;
        Span<T> scratch = length <= 2048 ? stackalloc T[length] :
            (rented = ArrayPool<T>.Shared.Rent(length)).AsSpan(0, length);
        try
        {
            ref T output = ref MemoryMarshal.GetReference(scratch);
            int left = 0;
            if (Avx512F.IsSupported)
                left = InterleaveIntegerRuns(ref input, ref output, split, length);
            int right = length - 1 - left, offset = 2 * left;
            while (left < split && right >= split)
            {
                T a = Unsafe.Add(ref input, left);
                T b = Unsafe.Add(ref input, right);
                if (a <= b)
                {
                    Unsafe.Add(ref output, offset++) = a;
                    left++;
                }
                else
                {
                    Unsafe.Add(ref output, offset++) = b;
                    right--;
                }
            }

            if (left < split)
                values[left..split].CopyTo(scratch[offset..]);
            else
                for (; right >= split; right--)
                    Unsafe.Add(ref output, offset++) = Unsafe.Add(ref input, right);
            scratch.CopyTo(values);
            return true;
        }
        finally
        {
            if (rented is not null) ArrayPool<T>.Shared.Return(rented);
        }
    }
    // Merge a full block when its two runs interleave exactly. Checking the
    // next left key also proves that the last emitted lane precedes the tail.
    private static int InterleaveIntegerRuns<T>(ref T input, ref T output, int split, int length)
        where T : unmanaged, IBinaryInteger<T>
    {
        int width = Vector512<T>.Count;
        int left = 0;
        int limit = Math.Min(split - width - 1, length - split - width);
        for (; left <= limit; left += width)
        {
            var a = Vector512.LoadUnsafe(ref input, (nuint)left);
            var next = Vector512.LoadUnsafe(ref input, (nuint)(left + 1));
            var b = Vector512.LoadUnsafe(ref input, (nuint)(length - left - width));
            if (Unsafe.SizeOf<T>() == sizeof(int))
                b = Vector512.Shuffle(b.AsUInt32(), Vector512.Create(15u, 14, 13, 12, 11, 10, 9, 8,
                    7, 6, 5, 4, 3, 2, 1, 0)).As<uint, T>();
            else
                b = Vector512.Shuffle(b.AsUInt64(), Vector512.Create(7UL, 6, 5, 4, 3, 2, 1, 0)).As<ulong, T>();

            if (!Vector512.LessThanOrEqualAll(a, b) || !Vector512.LessThanOrEqualAll(b, next))
                break;

            if (Unsafe.SizeOf<T>() == sizeof(int))
            {
                ref uint target = ref Unsafe.As<T, uint>(ref output);
                Avx512F.PermuteVar16x32x2(a.AsUInt32(), Vector512.Create(0u, 16, 1, 17, 2, 18, 3, 19,
                    4, 20, 5, 21, 6, 22, 7, 23), b.AsUInt32()).StoreUnsafe(ref target, (nuint)(2 * left));
                Avx512F.PermuteVar16x32x2(a.AsUInt32(), Vector512.Create(8u, 24, 9, 25, 10, 26, 11, 27,
                    12, 28, 13, 29, 14, 30, 15, 31), b.AsUInt32()).StoreUnsafe(ref target, (nuint)(2 * left + width));
            }
            else
            {
                ref ulong target = ref Unsafe.As<T, ulong>(ref output);
                Avx512F.PermuteVar8x64x2(a.AsUInt64(), Vector512.Create(0UL, 8, 1, 9, 2, 10, 3, 11),
                    b.AsUInt64()).StoreUnsafe(ref target, (nuint)(2 * left));
                Avx512F.PermuteVar8x64x2(a.AsUInt64(), Vector512.Create(4UL, 12, 5, 13, 6, 14, 7, 15),
                    b.AsUInt64()).StoreUnsafe(ref target, (nuint)(2 * left + width));
            }
        }
        return left;
    }

}
