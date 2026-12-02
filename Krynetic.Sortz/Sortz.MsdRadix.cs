using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
#if NET10_0_OR_GREATER
using System.Runtime.Intrinsics.X86;
#endif
using System.Threading;
using System.Threading.Tasks;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    private const int MsdBuckets = 256;

    // Distribute by the highest digit using independent histograms and disjoint
    // scatter ranges, then finish the cache-local buckets independently.
    private static unsafe bool TrySortMsdRadix<T>(Span<T> values, ulong sign)
        where T : unmanaged, IBinaryInteger<T>
    {
        // The cheaper 32-bit LSD path needs a wider parallel advantage.
        int minimumWorkers = Unsafe.SizeOf<T>() == sizeof(int) ? 4 : 2;
        if (ParallelSortProcessorCount < minimumWorkers || Volatile.Read(ref parallelSortActive) != 0)
            return false;

        int shift = (Unsafe.SizeOf<T>() - 1) * 8;
        if (!HasDistributedHighByte<T>(values, shift, sign) ||
            Interlocked.CompareExchange(ref parallelSortActive, 1, 0) != 0)
            return false;

        int length = values.Length;
        int width = 8;
        if (length >= 8388608)
        {
            int targetWidth = BitOperations.Log2((uint)length) - 14;
            if (Unsafe.SizeOf<T>() == sizeof(int))
            {
                if (length >= 33554432)
                    width = Math.Min(targetWidth, 12);
            }
            else if (Vector512.IsHardwareAccelerated)
            {
                width = Math.Clamp(targetWidth, 10, 12);
            }
        }
        int buckets = 1 << width;
        int majorShift = Unsafe.SizeOf<T>() * 8 - width;
        int mask = buckets - 1;
        int workers = Math.Min(ParallelSortProcessorCount, length >> 16);
        T[]? scratch = null;
        int[]? offsets = null;
        try
        {
            scratch = ArrayPool<T>.Shared.Rent(length);
            offsets = ArrayPool<int>.Shared.Rent(workers * buckets);
            offsets.AsSpan(0, workers * buckets).Clear();
            T[] target = scratch;
            int[] positions = offsets;

            // Parallel.For joins its workers before returning, so every
            // access to the caller's span stays inside this pin.
            fixed (T* pointer = values)
            {
                nint address = (nint)pointer;
                Parallel.For(0, workers, SortParallelOptions, worker =>
                {
                    int start = ParallelBoundary(length, worker, workers);
                    int end = ParallelBoundary(length, worker + 1, workers);
                    CountMsdBuckets<T>(new Span<T>((T*)address + start, end - start),
                        positions.AsSpan(worker * buckets, buckets), majorShift, sign, mask);
                });

                // Rows start as frequencies and become disjoint write offsets.
                // After scattering, the last row contains cumulative bucket ends.
                int cursor = 0;
                for (int bucket = 0; bucket < buckets; bucket++)
                {
                    int start = cursor;
                    for (int worker = 0; worker < workers; worker++)
                    {
                        ref int frequency = ref positions[worker * buckets + bucket];
                        int count = frequency;
                        frequency = cursor;
                        cursor += count;
                    }
                    if (cursor - start > (length >> 3))
                        return false;
                }

                Parallel.For(0, workers, SortParallelOptions, worker =>
                {
                    int start = ParallelBoundary(length, worker, workers);
                    int end = ParallelBoundary(length, worker + 1, workers);
                    ScatterMsdDigit<T>(new Span<T>((T*)address + start, end - start), target.AsSpan(0, length),
                        positions.AsSpan(worker * buckets, buckets), majorShift, sign, mask);
                });

                int lastWorker = (workers - 1) * buckets;
                Parallel.For(0, buckets, SortParallelOptions, bucket =>
                {
                    int start = bucket == 0 ? 0 : positions[lastWorker + bucket - 1];
                    int end = positions[lastWorker + bucket];
                    if (end > start)
                        FinishMsdBucket(target.AsSpan(start, end - start), new Span<T>((T*)address + start, end - start), majorShift);
                });
            }
            return true;
        }
        finally
        {
            if (offsets is not null) ArrayPool<int>.Shared.Return(offsets);
            if (scratch is not null) ArrayPool<T>.Shared.Return(scratch);
            Volatile.Write(ref parallelSortActive, 0);
        }
    }

    private static bool HasDistributedHighByte<T>(ReadOnlySpan<T> values, int shift, ulong sign)
        where T : unmanaged, IBinaryInteger<T>
    {
        Span<int> sample = stackalloc int[MsdBuckets];
        sample.Clear();
        int stride = values.Length >> 4;
        for (int block = 0; block < 16; block++)
            CountMsdBuckets(values.Slice(block * stride, 16), sample, shift, sign);
        return sample.IndexOfAnyInRange(33, int.MaxValue) < 0;
    }

    private static void CountMsdBuckets<T>(ReadOnlySpan<T> values, Span<int> offsets, int shift, ulong sign, int mask = 255)
        where T : unmanaged, IBinaryInteger<T>
    {
        ref int histogram = ref MemoryMarshal.GetReference(offsets);
        foreach (T value in values)
            Unsafe.Add(ref histogram, (int)(((ulong.CreateTruncating(value) ^ sign) >> shift) & (uint)mask))++;
    }

    private static void FinishMsdBucket<T>(Span<T> source, Span<T> destination, int majorShift)
        where T : unmanaged, IBinaryInteger<T>
    {
        if (Unsafe.SizeOf<T>() == sizeof(ulong) && Vector512.IsHardwareAccelerated &&
            (majorShift < 56 || source.Length is >= 1024 and <= 2500 or >= 8192 and <= 65536) &&
            TryFinishMsdWithNetworks(source, destination, majorShift))
            return;

        if (Unsafe.SizeOf<T>() == sizeof(int) && source.Length >= 2048)
        {
            FinishMsdInt32(MemoryMarshal.Cast<T, int>(source), MemoryMarshal.Cast<T, int>(destination), majorShift);
            return;
        }

        const int Buckets = 256;
        // The major digit is already fixed within this bucket.
        int digits = Unsafe.SizeOf<T>() - 1;
        Span<int> counts = stackalloc int[digits * Buckets];
        counts.Clear();
        ref int histogram = ref MemoryMarshal.GetReference(counts);
        ref T input = ref MemoryMarshal.GetReference(source);
        int length = source.Length;
        for (int i = 0; i < length; i++)
        {
            ulong key = ulong.CreateTruncating(Unsafe.Add(ref input, i));
            Unsafe.Add(ref histogram, (byte)key)++;
            Unsafe.Add(ref histogram, Buckets + (byte)(key >> 8))++;
            Unsafe.Add(ref histogram, 2 * Buckets + (byte)(key >> 16))++;
            if (Unsafe.SizeOf<T>() == sizeof(ulong))
            {
                Unsafe.Add(ref histogram, 3 * Buckets + (byte)(key >> 24))++;
                Unsafe.Add(ref histogram, 4 * Buckets + (byte)(key >> 32))++;
                Unsafe.Add(ref histogram, 5 * Buckets + (byte)(key >> 40))++;
                Unsafe.Add(ref histogram, 6 * Buckets + (byte)(key >> 48))++;
            }
        }

        ulong first = ulong.CreateTruncating(input);
        bool inDestination = false;
        for (int digit = 0; digit < digits; digit++)
        {
            int shift = digit * 8;
            var offsets = counts.Slice(digit * Buckets, Buckets);
            if (offsets[(byte)(first >> shift)] == length)
                continue;

            PrefixPrimitive(offsets);
            if (inDestination)
                ScatterMsdDigit(destination, source, offsets, shift, 0);
            else
                ScatterMsdDigit(source, destination, offsets, shift, 0);
            inDestination = !inDestination;
        }
        if (!inDestination)
            source.CopyTo(destination);
    }

    private static bool TryFinishMsdWithNetworks<T>(Span<T> source, Span<T> destination, int majorShift)
        where T : unmanaged, IBinaryInteger<T>
    {
        int width = majorShift < 56 && source.Length >= 8192 ? 9 : 8;
        int shift = majorShift - width;
        int buckets = 1 << width;
        Span<int> offsets = stackalloc int[buckets];
        offsets.Clear();
        CountMsdBuckets<T>(source, offsets, shift, 0, buckets - 1);
        if (offsets.IndexOfAnyInRange(129, int.MaxValue) >= 0)
            return false;

        PrefixPrimitive(offsets);
        ScatterMsdDigit<T>(source, destination, offsets, shift, 0, buckets - 1);
        int start = 0;
        foreach (int end in offsets)
        {
            if (end - start > 1)
            {
                var bucket = MemoryMarshal.Cast<T, ulong>(destination[start..end]);
#if NET10_0_OR_GREATER
                if (bucket.Length <= 32 && Avx512F.IsSupported)
                    SimdSort.SortPartialUInt64(bucket);
                else
#endif
                    SimdSort.SortUInt64(bucket);
            }
            start = end;
        }
        return true;
    }

    private static void FinishMsdInt32(Span<int> source, Span<int> destination, int majorShift)
    {
        int lowBits = (majorShift + 1) >> 1;
        int lowCount = 1 << lowBits;
        int highCount = 1 << (majorShift - lowBits);
        int lowMask = lowCount - 1;
        int highMask = highCount - 1;
        Span<int> counts = stackalloc int[lowCount + highCount];
        counts.Clear();
        ref int histogram = ref MemoryMarshal.GetReference(counts);
        foreach (int value in source)
        {
            Unsafe.Add(ref histogram, value & lowMask)++;
            Unsafe.Add(ref histogram, lowCount + ((value >> lowBits) & highMask))++;
        }

        Span<int> low = counts[..lowCount];
        Span<int> high = counts[lowCount..];
        bool lowVaries = low[source[0] & lowMask] != source.Length;
        bool highVaries = high[(source[0] >> lowBits) & highMask] != source.Length;
        if (lowVaries)
        {
            PrefixPrimitive(low);
            ScatterWide(source, destination, low, 0, (uint)lowMask);
            if (!highVaries) return;
            PrefixPrimitive(high);
            ScatterWide(destination, source, high, lowBits, (uint)highMask);
        }
        else if (highVaries)
        {
            PrefixPrimitive(high);
            ScatterWide(source, destination, high, lowBits, (uint)highMask);
            return;
        }
        source.CopyTo(destination);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ScatterMsdDigit<T>(ReadOnlySpan<T> source, Span<T> destination,
        Span<int> offsets, int shift, ulong sign, int mask = 255) where T : unmanaged, IBinaryInteger<T>
    {
        ref T input = ref MemoryMarshal.GetReference(source);
        ref T output = ref MemoryMarshal.GetReference(destination);
        ref int positions = ref MemoryMarshal.GetReference(offsets);
        for (int i = 0; i < source.Length; i++)
        {
            T value = Unsafe.Add(ref input, i);
            int digit = (int)(((ulong.CreateTruncating(value) ^ sign) >> shift) & (uint)mask);
            Unsafe.Add(ref output, Unsafe.Add(ref positions, digit)++) = value;
        }
    }
}
