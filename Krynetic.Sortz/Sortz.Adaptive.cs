using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // The endpoints establish the only possible monotonic direction.
    // Overlapping vector loads check every adjacent pair, including boundaries.
    // Floating point NaNs fail the vector check and use the exact scalar ordering
    // in the adaptive or general sorter instead.
    private static bool TryOrderedNumeric<T>(Span<T> values, bool reverseDescending = true)
        where T : unmanaged, IComparable<T>
    {
        ref T data = ref MemoryMarshal.GetReference(values);
        int length = values.Length;
        if (length < 2) return true;

        bool descending = data.CompareTo(Unsafe.Add(ref data, length - 1)) > 0;
        int i = 1;
        if (Vector512.IsHardwareAccelerated && Vector512<T>.IsSupported && length > Vector512<T>.Count)
        {
            if (!descending)
                return IsOrderedVector512<T, AscendingOrder>(ref data, 1, length);

            int width = Vector512<T>.Count;
            if (reverseDescending && length >= 2 * width &&
                (Unsafe.SizeOf<T>() != 1 || Avx512Vbmi.IsSupported))
                return TryReverseOrdered512(values);

            if (!IsOrderedVector512<T, DescendingOrder>(ref data, 1, length))
                return false;
            if (reverseDescending)
                values.Reverse();
            return true;
        }

        // Reject disorder quickly without setting up vectors on random inputs.
        for (; i < Math.Min(length, 5); i++)
        {
            int c = Unsafe.Add(ref data, i - 1).CompareTo(Unsafe.Add(ref data, i));
            if (descending ? c < 0 : c > 0) return false;
        }

        if (Vector256.IsHardwareAccelerated && Vector256<T>.IsSupported)
        {
            int width = Vector256<T>.Count;
            for (; i <= length - width; i += width)
            {
                var a = Vector256.LoadUnsafe(ref data, (nuint)(i - 1));
                var b = Vector256.LoadUnsafe(ref data, (nuint)i);
                if (!(descending ? Vector256.GreaterThanOrEqualAll(a, b) :
                    Vector256.LessThanOrEqualAll(a, b))) return false;
            }
        }

        else if (Vector128.IsHardwareAccelerated && Vector128<T>.IsSupported)
        {
            int width = Vector128<T>.Count;
            for (; i <= length - width; i += width)
            {
                var a = Vector128.LoadUnsafe(ref data, (nuint)(i - 1));
                var b = Vector128.LoadUnsafe(ref data, (nuint)i);
                if (!(descending ? Vector128.GreaterThanOrEqualAll(a, b) :
                    Vector128.LessThanOrEqualAll(a, b))) return false;
            }
        }

        for (; i < length; i++)
        {
            int c = Unsafe.Add(ref data, i - 1).CompareTo(Unsafe.Add(ref data, i));
            if (descending ? c < 0 : c > 0) return false;
        }

        if (descending && reverseDescending) values.Reverse();
        return true;
    }

    private static bool TryReverseOrdered512<T>(Span<T> values)
        where T : unmanaged, IComparable<T>
    {
        int width = Vector512<T>.Count;
        int left = 0, right = values.Length;
        ref T input = ref MemoryMarshal.GetReference(values);
        if (PreferDirectBuckets && values.Length >= 8 * width)
        {
            for (; right - left >= 4 * width; left += 2 * width, right -= 2 * width)
            {
                int other = right - 2 * width;
                var first = Vector512.LoadUnsafe(ref input, (nuint)left);
                var second = Vector512.LoadUnsafe(ref input, (nuint)(left + width));
                var third = Vector512.LoadUnsafe(ref input, (nuint)other);
                var fourth = Vector512.LoadUnsafe(ref input, (nuint)(other + width));
                var ordered = Vector512.GreaterThanOrEqual(first, Vector512.LoadUnsafe(ref input, (nuint)(left + 1)))
                    & Vector512.GreaterThanOrEqual(second, Vector512.LoadUnsafe(ref input, (nuint)(left + width + 1)))
                    & Vector512.GreaterThanOrEqual(Vector512.LoadUnsafe(ref input, (nuint)(other - 1)), third)
                    & Vector512.GreaterThanOrEqual(Vector512.LoadUnsafe(ref input, (nuint)(other + width - 1)), fourth);
                if (!Vector512.EqualsAll(ordered.AsByte(), Vector512.Create(byte.MaxValue)))
                {
                    RestoreReversedEnds(ref input, left, values.Length);
                    return false;
                }

                ReverseLanes(fourth).StoreUnsafe(ref input, (nuint)left);
                ReverseLanes(third).StoreUnsafe(ref input, (nuint)(left + width));
                ReverseLanes(second).StoreUnsafe(ref input, (nuint)other);
                ReverseLanes(first).StoreUnsafe(ref input, (nuint)(other + width));
            }
        }

        for (; right - left >= 2 * width; left += width, right -= width)
        {
            int other = right - width;
            var lower = Vector512.LoadUnsafe(ref input, (nuint)left);
            var upper = Vector512.LoadUnsafe(ref input, (nuint)other);
            if (!Vector512.GreaterThanOrEqualAll(lower, Vector512.LoadUnsafe(ref input, (nuint)(left + 1))) ||
                !Vector512.GreaterThanOrEqualAll(Vector512.LoadUnsafe(ref input, (nuint)(other - 1)), upper))
            {
                RestoreReversedEnds(ref input, left, values.Length);
                return false;
            }

            ReverseLanes(upper).StoreUnsafe(ref input, (nuint)left);
            ReverseLanes(lower).StoreUnsafe(ref input, (nuint)other);
        }

        for (int i = left + 1; i < right; i++)
        {
            if (Unsafe.Add(ref input, i - 1).CompareTo(Unsafe.Add(ref input, i)) < 0)
            {
                RestoreReversedEnds(ref input, left, values.Length);
                return false;
            }
        }

        values[left..right].Reverse();
        return true;
    }

    private static void RestoreReversedEnds<T>(ref T input, int reversed, int length) where T : unmanaged
    {
        int width = Vector512<T>.Count;
        for (int i = 0; i < reversed; i += width)
        {
            int j = length - width - i;
            var a = Vector512.LoadUnsafe(ref input, (nuint)i);
            var b = Vector512.LoadUnsafe(ref input, (nuint)j);
            ReverseLanes(b).StoreUnsafe(ref input, (nuint)i);
            ReverseLanes(a).StoreUnsafe(ref input, (nuint)j);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<T> ReverseLanes<T>(Vector512<T> values) where T : unmanaged
    {
        if (Unsafe.SizeOf<T>() == 8)
            return Vector512.Shuffle(values.AsUInt64(), Vector512.Create(7UL, 6, 5, 4, 3, 2, 1, 0)).As<ulong, T>();
        if (Unsafe.SizeOf<T>() == 4)
            return Vector512.Shuffle(values.AsUInt32(), Vector512.Create(15u, 14, 13, 12, 11, 10, 9, 8,
                7, 6, 5, 4, 3, 2, 1, 0)).As<uint, T>();
        if (Unsafe.SizeOf<T>() == 2)
            return Vector512.Shuffle(values.AsUInt16(), Vector512.Create((ushort)31, 30, 29, 28, 27, 26, 25, 24,
                23, 22, 21, 20, 19, 18, 17, 16, 15, 14, 13, 12, 11, 10, 9, 8,
                7, 6, 5, 4, 3, 2, 1, 0)).As<ushort, T>();
        ReadOnlySpan<byte> indices = [63, 62, 61, 60, 59, 58, 57, 56, 55, 54, 53, 52, 51, 50, 49, 48,
            47, 46, 45, 44, 43, 42, 41, 40, 39, 38, 37, 36, 35, 34, 33, 32, 31, 30, 29, 28, 27, 26,
            25, 24, 23, 22, 21, 20, 19, 18, 17, 16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0];
        return Vector512.Shuffle(values.AsByte(), Vector512.LoadUnsafe(ref MemoryMarshal.GetReference(indices))).As<byte, T>();
    }

    private readonly struct AscendingOrder;
    private readonly struct DescendingOrder;

    private static bool IsOrderedVector512<T, TOrder>(ref T data, int index, int length)
        where T : unmanaged
    {
        int width = Vector512<T>.Count;
        int offset = index - 1;
        int last = length - width - 1;
        for (; offset <= last - 3 * width; offset += 4 * width)
        {
            var ordered = OrderedVector512<T, TOrder>(ref data, offset)
                & OrderedVector512<T, TOrder>(ref data, offset + width)
                & OrderedVector512<T, TOrder>(ref data, offset + 2 * width)
                & OrderedVector512<T, TOrder>(ref data, offset + 3 * width);
            if (!Vector512.EqualsAll(ordered.AsByte(), Vector512.Create(byte.MaxValue)))
                return false;
        }
        for (; offset < last; offset += width)
            if (!Vector512.EqualsAll(OrderedVector512<T, TOrder>(ref data, offset).AsByte(), Vector512.Create(byte.MaxValue)))
                return false;

        return Vector512.EqualsAll(OrderedVector512<T, TOrder>(ref data, last).AsByte(), Vector512.Create(byte.MaxValue));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<T> OrderedVector512<T, TOrder>(ref T data, int offset)
        where T : unmanaged
    {
        var left = Vector512.LoadUnsafe(ref data, (nuint)offset);
        var right = Vector512.LoadUnsafe(ref data, (nuint)(offset + 1));
        return typeof(TOrder) == typeof(DescendingOrder)
            ? Vector512.GreaterThanOrEqual(left, right)
            : Vector512.LessThanOrEqual(left, right);
    }

    // Ordinal strings do not need an interface comparer call per adjacent pair.
    private static bool TryOrderedOrdinal(Span<string?> values)
    {
        ref string? data = ref MemoryMarshal.GetReference(values);
        int length = values.Length;
        string? previous = data;
        bool descending = string.CompareOrdinal(previous, Unsafe.Add(ref data, length - 1)) > 0;
        if (PreferDirectBuckets && length >= 4096 &&
            CheckLatin1OrdinalPrefixes(ref data, length, descending) is bool ordered)
        {
            if (ordered && descending) values.Reverse();
            return ordered;
        }

        if (descending)
        {
            int i = 1;
            int probe = Math.Min(length, 4);
            for (; i < probe; i++)
            {
                string? current = Unsafe.Add(ref data, i);
                if (string.CompareOrdinal(previous, current) < 0) return false;
                previous = current;
            }

            // Compare cached ordinal prefixes before invoking the full comparer.
            if (length >= 64 && BitConverter.IsLittleEndian &&
                previous is not null && previous.Length >= 4)
            {
                ulong prior = OrdinalPrefix4(previous);
                for (; i < length; i++)
                {
                    string? current = Unsafe.Add(ref data, i);
                    if (current is null || current.Length < 4)
                        break;
                    ulong prefix = OrdinalPrefix4(current);
                    if (prior < prefix ||
                        (prior == prefix && string.CompareOrdinal(previous, current) < 0))
                        return false;
                    prior = prefix;
                    previous = current;
                }
            }

            for (; i < length; i++)
            {
                string? current = Unsafe.Add(ref data, i);
                if (string.CompareOrdinal(previous, current) < 0) return false;
                previous = current;
            }
        }
        else
        {
            int i = 1;
            // Keep the quick scalar rejection for random inputs.
            int probe = Math.Min(length, 4);
            for (; i < probe; i++)
            {
                string? current = Unsafe.Add(ref data, i);
                if (string.CompareOrdinal(previous, current) > 0) return false;
                previous = current;
            }

            // A four-code-unit prefix is sufficient to determine the exact
            // ordinal direction whenever it differs. Cache the preceding
            // prefix; equal prefixes and short/null strings use full comparison.
            if (length >= 64 && BitConverter.IsLittleEndian &&
                previous is not null && previous.Length >= 4)
            {
                ulong prior = OrdinalPrefix4(previous);
                for (; i < length; i++)
                {
                    string? current = Unsafe.Add(ref data, i);
                    if (current is null || current.Length < 4)
                        break;
                    ulong prefix = OrdinalPrefix4(current);
                    if (prior > prefix ||
                        (prior == prefix && string.CompareOrdinal(previous, current) > 0))
                        return false;
                    prior = prefix;
                    previous = current;
                }
            }

            for (; i < length; i++)
            {
                string? current = Unsafe.Add(ref data, i);
                if (string.CompareOrdinal(previous, current) > 0) return false;
                previous = current;
            }
        }
        if (descending) values.Reverse();
        return true;
    }

    private static bool? CheckLatin1OrdinalPrefixes(ref string? data, int length, bool descending)
    {
        string? previous = data;
        if (previous is null || previous.Length < 8 || !TryLatin1OrdinalPrefix(previous, out ulong prior))
            return null;

        for (int index = 1; index < length; index++)
        {
            string? current = Unsafe.Add(ref data, index);
            if (current is null || current.Length < 8 || !TryLatin1OrdinalPrefix(current, out ulong prefix))
                return null;
            if ((descending ? prior < prefix : prior > prefix) ||
                (prior == prefix && (descending ? string.CompareOrdinal(previous, current) < 0
                    : string.CompareOrdinal(previous, current) > 0)))
                return false;
            prior = prefix;
            previous = current;
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryLatin1OrdinalPrefix(string value, out ulong prefix)
    {
        ref ushort data = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(value.AsSpan()));
        var chars = Vector128.LoadUnsafe(ref data);
        if (Vector128.GreaterThanAny(chars, Vector128.Create((ushort)255)))
        {
            prefix = 0;
            return false;
        }

        var indices = Vector128.Create((byte)14, 12, 10, 8, 6, 4, 2, 0,
            0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80);
        prefix = Ssse3.Shuffle(chars.AsByte(), indices).AsUInt64().ToScalar();
        return true;
    }

    // Keep a monotonic subsequence and sort only the discarded elements.
    // Limit scratch to one eighth of the input; if the estimate was wrong,
    // reconstruct the permutation and let the existing radix path finish.
    private static bool TrySparseRepair<T>(Span<T> values, bool allowCompaction = true)
        where T : unmanaged, IComparable<T>
    {
        int length = values.Length;
        int inversions = 0;
        ref T data = ref MemoryMarshal.GetReference(values);
        // The numeric callers have 32- or 64-bit lanes, so sixteen
        // adjacent pairs fit exactly in one or two vectors.
        if (Vector512.IsHardwareAccelerated && Vector512<T>.IsSupported && Unsafe.SizeOf<T>() >= 4)
        {
            int width = Vector512<T>.Count;
            for (int i = 1; i <= 16; i += width)
            {
                var a = Vector512.LoadUnsafe(ref data, (nuint)(i - 1));
                var b = Vector512.LoadUnsafe(ref data, (nuint)i);
                var order = Vector512.LessThanOrEqual(a, b);
                if (typeof(T) == typeof(float) || typeof(T) == typeof(double))
                    order |= ~Vector512.Equals(a, a);
                ulong ordered = Vector512.ExtractMostSignificantBits(order);
                inversions += width - BitOperations.PopCount(ordered);
                if (inversions > 4) return false;
            }
        }
        else if ((typeof(T) == typeof(short) || typeof(T) == typeof(ushort)) &&
            Vector256.IsHardwareAccelerated)
        {
            uint disorderMask = Vector256.ExtractMostSignificantBits(Vector256.GreaterThan(
                Vector256.LoadUnsafe(ref data), Vector256.LoadUnsafe(ref data, 1)));
            if (BitOperations.PopCount(disorderMask) > 4) return false;
        }
        else
        {
            for (int i = 1; i <= 16; i++)
                if (Unsafe.Add(ref data, i - 1).CompareTo(Unsafe.Add(ref data, i)) > 0 &&
                    ++inversions > 4)
                    return false;
        }

        // Reject locally ordered prefixes followed by globally random data.
        if (length >= 256)
        {
            int stride = length >> 2;
            for (int block = 1; block <= 3; block++)
            {
                int start = stride * block;
                if ((typeof(T) == typeof(short) || typeof(T) == typeof(ushort)) &&
                    Vector128.IsHardwareAccelerated)
                {
                    uint disorderMask = Vector128.ExtractMostSignificantBits(Vector128.GreaterThan(
                        Vector128.LoadUnsafe(ref data, (nuint)(start - 1)),
                        Vector128.LoadUnsafe(ref data, (nuint)start)));
                    if (BitOperations.PopCount(disorderMask) > 3) return false;
                }
                else
                {
                    inversions = 0;
                    for (int i = start; i < start + 8; i++)
                        if (Unsafe.Add(ref data, i - 1).CompareTo(Unsafe.Add(ref data, i)) > 0 &&
                            ++inversions > 3)
                            return false;
                }
            }
        }

        // A compact key retains the order of the high words. Repair the
        // projected permutation first and resolve collisions at full width.
        if (allowCompaction && PreferDirectBuckets && length is >= 1024 and <= 16384 &&
            (typeof(T) == typeof(Int128) || typeof(T) == typeof(UInt128)) &&
            TryProjectedCompact(values, Comparer<T>.Default, typeof(T) == typeof(Int128), sparseOnly: true))
            return true;

#if NET10_0_OR_GREATER
        if (allowCompaction && length is >= 1024 and <= 16384 && Avx512F.IsSupported &&
            (typeof(T) == typeof(int) || typeof(T) == typeof(uint) ||
             typeof(T) == typeof(long) || typeof(T) == typeof(ulong) ||
             (PreferDirectBuckets && (typeof(T) == typeof(float) || typeof(T) == typeof(double))) ||
             (Avx512Vbmi2.IsSupported && (typeof(T) == typeof(short) || typeof(T) == typeof(ushort)))) &&
            TryCompactDisorder(values))
            return true;
#endif

        int capacity = length >> 3;
        T[]? rented = null;
        Span<T> rejected = capacity <= 512 ? stackalloc T[capacity] :
            (rented = ArrayPool<T>.Shared.Rent(capacity)).AsSpan(0, capacity);
        try
        {
            int kept = 1, dropped = 0;
            for (int read = 1; read < length; read++)
            {
                T current = Unsafe.Add(ref data, read);
                T previous = Unsafe.Add(ref data, kept - 1);
                if (previous.CompareTo(current) <= 0)
                {
                    int end = read + 1;
                    if (Vector512.IsHardwareAccelerated && Vector512<T>.IsSupported)
                    {
                        int width = Vector512<T>.Count;
                        while (end <= length - width)
                        {
                            var a = Vector512.LoadUnsafe(ref data, (nuint)(end - 1));
                            var b = Vector512.LoadUnsafe(ref data, (nuint)end);
                            var order = Vector512.LessThanOrEqual(a, b);
                            if (typeof(T) == typeof(float) || typeof(T) == typeof(double))
                                order |= ~Vector512.Equals(a, a);
                            ulong mask = Vector512.ExtractMostSignificantBits(order);
                            int run = Math.Min(width, BitOperations.TrailingZeroCount(~mask));
                            end += run;
                            if (run != width) break;
                        }
                    }
                    else if ((typeof(T) == typeof(Int128) || typeof(T) == typeof(UInt128)) &&
                        Vector512.IsHardwareAccelerated && BitConverter.IsLittleEndian)
                    {
                        // Each 128-bit value occupies two 64-bit lanes.
                        // High halves decide order unless they are equal.
                        ref ulong words = ref Unsafe.As<T, ulong>(ref data);
                        while (end <= length - 4)
                        {
                            var a = Vector512.LoadUnsafe(ref words, (nuint)(end - 1) * 2);
                            var b = Vector512.LoadUnsafe(ref words, (nuint)end * 2);
                            ulong low = Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(a, b));
                            ulong high = typeof(T) == typeof(Int128)
                                ? Vector512.ExtractMostSignificantBits(Vector512.GreaterThan(a.AsInt64(), b.AsInt64())) >> 1
                                : low >> 1;
                            ulong equal = Vector512.ExtractMostSignificantBits(Vector512.Equals(a, b)) >> 1;
                            ulong wideInversionMask = (high | (equal & low)) & 0x55UL;
                            if (wideInversionMask != 0)
                            {
                                end += BitOperations.TrailingZeroCount(wideInversionMask) >> 1;
                                break;
                            }
                            end += 4;
                        }
                    }
                    else if (Vector256.IsHardwareAccelerated && Vector256<T>.IsSupported)
                    {
                        int width = Vector256<T>.Count;
                        while (end <= length - width)
                        {
                            var a = Vector256.LoadUnsafe(ref data, (nuint)(end - 1));
                            var b = Vector256.LoadUnsafe(ref data, (nuint)end);
                            var order = Vector256.LessThanOrEqual(a, b);
                            if (typeof(T) == typeof(float) || typeof(T) == typeof(double))
                                order |= ~Vector256.Equals(a, a);
                            uint mask = Vector256.ExtractMostSignificantBits(order);
                            int run = Math.Min(width, BitOperations.TrailingZeroCount(~mask));
                            end += run;
                            if (run != width) break;
                        }
                    }
                    else if (Vector128.IsHardwareAccelerated && Vector128<T>.IsSupported)
                    {
                        int width = Vector128<T>.Count;
                        while (end <= length - width)
                        {
                            var a = Vector128.LoadUnsafe(ref data, (nuint)(end - 1));
                            var b = Vector128.LoadUnsafe(ref data, (nuint)end);
                            var order = Vector128.LessThanOrEqual(a, b);
                            if (typeof(T) == typeof(float) || typeof(T) == typeof(double))
                                order |= ~Vector128.Equals(a, a);
                            uint mask = Vector128.ExtractMostSignificantBits(order);
                            int run = Math.Min(width, BitOperations.TrailingZeroCount(~mask));
                            end += run;
                            if (run != width) break;
                        }
                    }
                    while (end < length &&
                        Unsafe.Add(ref data, end - 1).CompareTo(Unsafe.Add(ref data, end)) <= 0)
                        end++;
                    int count = end - read;
                    if (kept != read)
                        values.Slice(read, count).CopyTo(values.Slice(kept, count));
                    kept += count;
                    read = end - 1;
                    continue;
                }

                // An increasing cluster of high outliers can poison the
                // monotonic prefix. Remove a short suffix if doing so admits
                // the current value; otherwise it is probably a low outlier.
                const int Lookback = 8;
                int cut = kept - 1;
                int limit = Math.Max(0, kept - Lookback);
                while (cut > limit && Unsafe.Add(ref data, cut - 1).CompareTo(current) > 0)
                    cut--;

                bool removeSuffix = cut == 0 ||
                    Unsafe.Add(ref data, cut - 1).CompareTo(current) <= 0;
                int removeCount = removeSuffix ? kept - cut : 1;
                if (removeCount > capacity - dropped)
                {
                    // Nothing from the current read has been modified yet.
                    // Restore the full permutation before the radix fallback.
                    values[read..].CopyTo(values[kept..]);
                    rejected[..dropped].CopyTo(values[(length - dropped)..]);
                    return false;
                }

                if (removeSuffix)
                {
                    values.Slice(cut, removeCount).CopyTo(rejected.Slice(dropped, removeCount));
                    dropped += removeCount;
                    Unsafe.Add(ref data, cut) = current;
                    kept = cut + 1;
                }
                else
                {
                    rejected[dropped++] = current;
                }
            }

            if (dropped == 0) return true;
            Sort(rejected[..dropped]);
            MergeDisorderedKeys(values, kept, rejected[..dropped]);
            return true;
        }
        finally
        {
            if (rented is not null) ArrayPool<T>.Shared.Return(rented);
        }
    }
    private static void MergeDisorderedKeys<T>(Span<T> values, int kept, ReadOnlySpan<T> rejected)
        where T : unmanaged, IComparable<T>
    {
        ref T data = ref MemoryMarshal.GetReference(values);
        // Backward merging cannot overwrite an unread kept element.
        int left = kept - 1, right = rejected.Length - 1, output = values.Length - 1;
        while (right >= 0)
        {
            T key = rejected[right--];
            // The JIT folds these type checks for each value-type instantiation.
            if (typeof(T) == typeof(short) || typeof(T) == typeof(ushort) ||
                typeof(T) == typeof(int) || typeof(T) == typeof(uint) ||
                typeof(T) == typeof(long) || typeof(T) == typeof(ulong) ||
                typeof(T) == typeof(nint) || typeof(T) == typeof(nuint) ||
                typeof(T) == typeof(float) || typeof(T) == typeof(double) ||
                typeof(T) == typeof(Int128) || typeof(T) == typeof(UInt128))
            {
                if (left >= 0 && Unsafe.Add(ref data, left).CompareTo(key) > 0)
                {
                    // Size-specific lookback: amortize one cache-line move
                    // for narrow/wide keys, preserving the measured 32/64-bit path.
                    int probe = Unsafe.SizeOf<T>() <= 2 ? 16 : Unsafe.SizeOf<T>() >= 16 ? 4 : 8;
                    if (left >= probe - 1 && Unsafe.Add(ref data, left - probe + 1).CompareTo(key) > 0)
                    {
                        int hi = left - probe + 1;
                        int step = probe;
                        while (step <= left && Unsafe.Add(ref data, left - step).CompareTo(key) > 0)
                        {
                            hi = left - step;
                            if (step > left / 2) { step = left + 1; break; }
                            step <<= 1;
                        }

                        int lo = Math.Max(0, left - step + 1);
                        while (lo < hi)
                        {
                            int mid = lo + ((hi - lo) >> 1);
                            if (Unsafe.Add(ref data, mid).CompareTo(key) <= 0) lo = mid + 1;
                            else hi = mid;
                        }

                        int count = left - lo + 1;
                        values.Slice(lo, count).CopyTo(values.Slice(output - count + 1, count));
                        output -= count;
                        left = lo - 1;
                    }
                    else
                    {
                        do
                        {
                            Unsafe.Add(ref data, output--) = Unsafe.Add(ref data, left--);
                        } while (left >= 0 && Unsafe.Add(ref data, left).CompareTo(key) > 0);
                    }
                }
            }
            else
            {
                int moved = 0;
                while (left >= 0 && moved < 8 && Unsafe.Add(ref data, left).CompareTo(key) > 0)
                {
                    Unsafe.Add(ref data, output--) = Unsafe.Add(ref data, left--);
                    moved++;
                }

                // Gallop across long runs, then move them with one memmove.
                if (moved == 8 && left >= 0 && Unsafe.Add(ref data, left).CompareTo(key) > 0)
                {
                    int hi = left + 1, step = 1;
                    while (step <= left && Unsafe.Add(ref data, left - step).CompareTo(key) > 0)
                    {
                        if (step > left / 2) { step = left + 1; break; }
                        step <<= 1;
                    }

                    int lo = Math.Max(0, left - step + 1);
                    while (lo < hi)
                    {
                        int mid = lo + ((hi - lo) >> 1);
                        if (Unsafe.Add(ref data, mid).CompareTo(key) <= 0) lo = mid + 1;
                        else hi = mid;
                    }

                    int count = left - lo + 1;
                    values.Slice(lo, count).CopyTo(values.Slice(output - count + 1, count));
                    output -= count;
                    left -= count;
                }
            }
            Unsafe.Add(ref data, output--) = key;
        }
    }

    private static void MergeDisjoint<T>(Span<T> output, ReadOnlySpan<T> retained, ReadOnlySpan<T> outliers)
        where T : unmanaged, IComparable<T>
    {
        ref T good = ref MemoryMarshal.GetReference(retained);
        ref T target = ref MemoryMarshal.GetReference(output);
        int width = Vector512<T>.Count;
        int left = 0, index = 0;
        foreach (T key in outliers)
        {
            while (left <= retained.Length - width && Unsafe.Add(ref good, left + width - 1).CompareTo(key) <= 0)
            {
                Vector512.LoadUnsafe(ref good, (nuint)left).StoreUnsafe(ref target, (nuint)index);
                left += width;
                index += width;
            }

            while (left < retained.Length && Unsafe.Add(ref good, left).CompareTo(key) <= 0)
                Unsafe.Add(ref target, index++) = Unsafe.Add(ref good, left++);
            Unsafe.Add(ref target, index++) = key;
        }

        retained[left..].CopyTo(output[index..]);
    }

#if NET10_0_OR_GREATER
    private static bool TryCompactDisorder<T>(Span<T> values) where T : unmanaged, IComparable<T>
    {
        int length = values.Length;
        int width = Vector512<T>.Count;
        int maximumRejected = length >> 2;
        T[]? rented = null;
        Span<T> ordered = length * Unsafe.SizeOf<T>() <= 32768 ? stackalloc T[length] :
            (rented = ArrayPool<T>.Shared.Rent(length)).AsSpan(0, length);
        Span<T> rejected = stackalloc T[maximumRejected + width];
        try
        {
            ref T source = ref MemoryMarshal.GetReference(values);
            ref T good = ref MemoryMarshal.GetReference(ordered);
            ref T bad = ref MemoryMarshal.GetReference(rejected);
            int kept = 0, dropped = 0;
            if (source.CompareTo(Unsafe.Add(ref source, 1)) <= 0) Unsafe.Add(ref good, kept++) = source;
            else Unsafe.Add(ref bad, dropped++) = source;

            int i = 1;
            for (; i < length - width; i += width)
            {
                var current = Vector512.LoadUnsafe(ref source, (nuint)i);
                var left = Vector512.LoadUnsafe(ref source, (nuint)(i - 1));
                var right = Vector512.LoadUnsafe(ref source, (nuint)(i + 1));
                var mask = Vector512.GreaterThan(left, current) | Vector512.GreaterThan(current, right);
                // When the two neighbors are ordered, only the middle key
                // needs to move. The retained run is validated before merging.
                if (PreferDirectBuckets)
                    mask &= Vector512.LessThanOrEqual(left, right);
                int rejectedCount = Vector512.CountWhereAllBitsSet(mask);
                if (dropped + rejectedCount > maximumRejected)
                    return false;
                if (rejectedCount == 0)
                {
                    current.StoreUnsafe(ref good, (nuint)kept);
                }
                else if (Unsafe.SizeOf<T>() == sizeof(ushort))
                {
                    Avx512Vbmi2.Compress(Vector512<ushort>.Zero, (~mask).AsUInt16(), current.AsUInt16())
                        .As<ushort, T>().StoreUnsafe(ref good, (nuint)kept);
                    Avx512Vbmi2.Compress(Vector512<ushort>.Zero, mask.AsUInt16(), current.AsUInt16())
                        .As<ushort, T>().StoreUnsafe(ref bad, (nuint)dropped);
                }
                else if (Unsafe.SizeOf<T>() == sizeof(int))
                {
                    Avx512F.Compress(Vector512<uint>.Zero, (~mask).AsUInt32(), current.AsUInt32())
                        .As<uint, T>().StoreUnsafe(ref good, (nuint)kept);
                    Avx512F.Compress(Vector512<uint>.Zero, mask.AsUInt32(), current.AsUInt32())
                        .As<uint, T>().StoreUnsafe(ref bad, (nuint)dropped);
                }
                else
                {
                    Avx512F.Compress(Vector512<ulong>.Zero, (~mask).AsUInt64(), current.AsUInt64())
                        .As<ulong, T>().StoreUnsafe(ref good, (nuint)kept);
                    Avx512F.Compress(Vector512<ulong>.Zero, mask.AsUInt64(), current.AsUInt64())
                        .As<ulong, T>().StoreUnsafe(ref bad, (nuint)dropped);
                }
                kept += width - rejectedCount;
                dropped += rejectedCount;
            }
            for (; i < length; i++)
            {
                T key = Unsafe.Add(ref source, i);
                if (Unsafe.Add(ref source, i - 1).CompareTo(key) <= 0 &&
                    (i + 1 == length || key.CompareTo(Unsafe.Add(ref source, i + 1)) <= 0))
                    Unsafe.Add(ref good, kept++) = key;
                else
                {
                    if (dropped == maximumRejected) return false;
                    Unsafe.Add(ref bad, dropped++) = key;
                }
            }

            var retained = ordered[..kept];
            if (!IsOrderedVector512<T, AscendingOrder>(ref good, 1, kept) &&
                !TrySparseRepair(retained, allowCompaction: false))
                return false;

            var outliers = rejected[..dropped];
            Sort(outliers);
            if (PreferDirectBuckets)
                MergeDisjoint(values, retained, outliers);
            else
            {
                retained.CopyTo(values);
                MergeDisorderedKeys(values, kept, outliers);
            }
            return true;
        }
        finally { if (rented is not null) ArrayPool<T>.Shared.Return(rented); }
    }
#endif

}
