using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // Discover candidate keys before touching the destination. Both paths verify
    // every element so distributions that change partway through can fall back.
    private static bool TrySortFewIntegerKeys<T>(Span<T> values)
        where T : unmanaged, IBinaryInteger<T>
    {
        ref T input = ref MemoryMarshal.GetReference(values);
        T first = input;
        var a = Vector512.Create(first);
        var head = Vector512.LoadUnsafe(ref input);
        var firstMatches = Vector512.Equals(head, a);
        ulong firstMask = Vector512.ExtractMostSignificantBits(firstMatches);
        int width = Vector512<T>.Count;
        int different = BitOperations.TrailingZeroCount(~firstMask);
        if (different == width)
            return false;

        // A random full-width vector almost never repeats its first key.
        if (firstMask != 1)
        {
            T second = Unsafe.Add(ref input, different);
            var b = Vector512.Create(second);
            if (Vector512.EqualsAll(firstMatches | Vector512.Equals(head, b), Vector512<T>.AllBitsSet))
                return TryCountTwoIntegerKeys(values, first, second, a, b);
        }

        if (values.Length < 1024)
            return false;
        if (firstMask == 1 && !Vector512.EqualsAny(Vector512.LoadUnsafe(ref input, (nuint)width), a) &&
            !Vector512.EqualsAny(Vector512.LoadUnsafe(ref input, (nuint)(2 * width)), a) &&
            !Vector512.EqualsAny(Vector512.LoadUnsafe(ref input, (nuint)(3 * width)), a))
            return false;

        return TryCountSmallIntegerAlphabet(values);
    }

    private static bool TryCountTwoIntegerKeys<T>(Span<T> values, T first, T second,
        Vector512<T> a, Vector512<T> b) where T : unmanaged, IBinaryInteger<T>
    {
        ref T input = ref MemoryMarshal.GetReference(values);
        var count = Vector512<T>.Zero;
        int i = 0, width = Vector512<T>.Count;
        for (; i <= values.Length - width; i += width)
        {
            var keys = Vector512.LoadUnsafe(ref input, (nuint)i);
            var matches = Vector512.Equals(keys, a);
            if (!Vector512.EqualsAll(matches | Vector512.Equals(keys, b), Vector512<T>.AllBitsSet))
                return false;
            count -= matches;
        }

        int frequency = int.CreateTruncating(Vector512.Sum(count));
        for (; i < values.Length; i++)
        {
            T key = Unsafe.Add(ref input, i);
            if (key == first) frequency++;
            else if (key != second) return false;
        }

        if (first > second)
        {
            (first, second) = (second, first);
            frequency = values.Length - frequency;
        }
        values[..frequency].Fill(first);
        values[frequency..].Fill(second);
        return true;
    }

    private static bool TryCountSmallIntegerAlphabet<T>(Span<T> values)
        where T : unmanaged, IBinaryInteger<T>
    {
        const int Capacity = 8;
        Span<T> keys = stackalloc T[Capacity];
        int used = 0;
        foreach (T key in values[..64])
        {
            if (keys[..used].Contains(key)) continue;
            if (used == Capacity) return false;
            keys[used++] = key;
        }

        var alphabet = keys[..used];
        InsertionInteger(alphabet);
        Span<int> counts = stackalloc int[Capacity];
        counts.Clear();
        int width = Vector512<T>.Count;
        ref T input = ref MemoryMarshal.GetReference(values);
        int vectorEnd = values.Length - values.Length % width;

        // Count each key over a cache-resident block while retaining the input
        // for the fallback. Distinct keys make the sum an exact coverage check.
        const int BlockLength = 2048;
        for (int start = 0; start < vectorEnd;)
        {
            int end = start + Math.Min(BlockLength, vectorEnd - start);
            int blockMatches = 0;
            for (int keyIndex = 0; keyIndex < used; keyIndex++)
            {
                var key = Vector512.Create(keys[keyIndex]);
                var count = Vector512<T>.Zero;
                for (int i = start; i < end; i += width)
                    count -= Vector512.Equals(Vector512.LoadUnsafe(ref input, (nuint)i), key);
                int frequency = int.CreateTruncating(Vector512.Sum(count));
                counts[keyIndex] += frequency;
                blockMatches += frequency;
            }
            if (blockMatches != end - start) return false;
            start = end;
        }

        for (int i = vectorEnd; i < values.Length; i++)
        {
            int index = alphabet.IndexOf(Unsafe.Add(ref input, i));
            if (index < 0) return false;
            counts[index]++;
        }

        int offset = 0;
        for (int i = 0; i < used; i++)
        {
            values.Slice(offset, counts[i]).Fill(keys[i]);
            offset += counts[i];
        }
        return true;
    }
}
