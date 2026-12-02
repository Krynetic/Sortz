using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    private const int MsdBuckets = 256;

    // Distribute by the high byte using independent histograms and disjoint
    // scatter ranges. Finish each bucket with cache-local stable byte passes.
    private static bool TrySortMsdRadix<T>(Span<T> values, ulong sign)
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
        int workers = Math.Min(ParallelSortProcessorCount, length >> 16);
        T[]? input = null;
        T[]? scratch = null;
        int[]? offsets = null;
        try
        {
            input = ArrayPool<T>.Shared.Rent(length);
            scratch = ArrayPool<T>.Shared.Rent(length);
            offsets = ArrayPool<int>.Shared.Rent(workers * MsdBuckets);
            offsets.AsSpan(0, workers * MsdBuckets).Clear();
            values.CopyTo(input);
            T[] source = input;
            T[] target = scratch;
            int[] positions = offsets;

            Parallel.For(0, workers, SortParallelOptions, worker =>
            {
                int start = ParallelBoundary(length, worker, workers);
                int end = ParallelBoundary(length, worker + 1, workers);
                CountMsdBuckets<T>(source.AsSpan(start, end - start),
                    positions.AsSpan(worker * MsdBuckets, MsdBuckets), shift, sign);
            });

            // Rows start as frequencies and become disjoint write offsets.
            // After scattering, the last row contains cumulative bucket ends.
            int cursor = 0;
            for (int bucket = 0; bucket < MsdBuckets; bucket++)
            {
                int start = cursor;
                for (int worker = 0; worker < workers; worker++)
                {
                    ref int frequency = ref positions[worker * MsdBuckets + bucket];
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
                ScatterMsdByte<T>(source.AsSpan(start, end - start), target.AsSpan(0, length),
                    positions.AsSpan(worker * MsdBuckets, MsdBuckets), shift, sign);
            });

            int lastWorker = (workers - 1) * MsdBuckets;
            Parallel.For(0, MsdBuckets, SortParallelOptions, bucket =>
            {
                int start = bucket == 0 ? 0 : positions[lastWorker + bucket - 1];
                int end = positions[lastWorker + bucket];
                if (end > start)
                    FinishMsdBucket(target.AsSpan(start, end - start), source.AsSpan(start, end - start));
            });

            source.AsSpan(0, length).CopyTo(values);
            return true;
        }
        finally
        {
            if (offsets is not null) ArrayPool<int>.Shared.Return(offsets);
            if (scratch is not null) ArrayPool<T>.Shared.Return(scratch);
            if (input is not null) ArrayPool<T>.Shared.Return(input);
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

    private static void CountMsdBuckets<T>(ReadOnlySpan<T> values, Span<int> offsets, int shift, ulong sign)
        where T : unmanaged, IBinaryInteger<T>
    {
        ref int histogram = ref MemoryMarshal.GetReference(offsets);
        foreach (T value in values)
            Unsafe.Add(ref histogram, (byte)((ulong.CreateTruncating(value) ^ sign) >> shift))++;
    }

    private static void FinishMsdBucket<T>(Span<T> source, Span<T> destination)
        where T : unmanaged, IBinaryInteger<T>
    {
        if (Unsafe.SizeOf<T>() == sizeof(int) && source.Length >= 2048)
        {
            FinishMsdInt32(MemoryMarshal.Cast<T, int>(source), MemoryMarshal.Cast<T, int>(destination));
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
                ScatterMsdByte(destination, source, offsets, shift, 0);
            else
                ScatterMsdByte(source, destination, offsets, shift, 0);
            inDestination = !inDestination;
        }
        if (!inDestination)
            source.CopyTo(destination);
    }

    private static void FinishMsdInt32(Span<int> source, Span<int> destination)
    {
        const int Buckets = 4096;
        Span<int> counts = stackalloc int[2 * Buckets];
        counts.Clear();
        ref int histogram = ref MemoryMarshal.GetReference(counts);
        foreach (int value in source)
        {
            Unsafe.Add(ref histogram, value & (Buckets - 1))++;
            Unsafe.Add(ref histogram, Buckets + ((value >> 12) & (Buckets - 1)))++;
        }

        Span<int> low = counts[..Buckets];
        Span<int> high = counts[Buckets..];
        bool lowVaries = low[source[0] & (Buckets - 1)] != source.Length;
        bool highVaries = high[(source[0] >> 12) & (Buckets - 1)] != source.Length;
        if (lowVaries)
        {
            PrefixPrimitive(low);
            ScatterWide(source, destination, low, 0, Buckets - 1);
            if (!highVaries) return;
            PrefixPrimitive(high);
            ScatterWide(destination, source, high, 12, Buckets - 1);
        }
        else if (highVaries)
        {
            PrefixPrimitive(high);
            ScatterWide(source, destination, high, 12, Buckets - 1);
            return;
        }
        source.CopyTo(destination);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ScatterMsdByte<T>(ReadOnlySpan<T> source, Span<T> destination,
        Span<int> offsets, int shift, ulong sign) where T : unmanaged, IBinaryInteger<T>
    {
        ref T input = ref MemoryMarshal.GetReference(source);
        ref T output = ref MemoryMarshal.GetReference(destination);
        ref int positions = ref MemoryMarshal.GetReference(offsets);
        for (int i = 0; i < source.Length; i++)
        {
            T value = Unsafe.Add(ref input, i);
            int digit = (byte)((ulong.CreateTruncating(value) ^ sign) >> shift);
            Unsafe.Add(ref output, Unsafe.Add(ref positions, digit)++) = value;
        }
    }
}
