using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // One parallel sort per process prevents nested and concurrent sorts from
    // multiplying worker counts. Other calls retain the existing fast paths.
    private static int parallelSortActive;
    private static readonly int ParallelSortProcessorCount = Math.Min(8, Environment.ProcessorCount);
    private static readonly ParallelOptions SortParallelOptions = new()
    {
        TaskScheduler = TaskScheduler.Default,
        MaxDegreeOfParallelism = Math.Max(1, ParallelSortProcessorCount)
    };

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TrySortParallelReference<T>(Span<T> values, IComparer<T> comparer)
    {
        if (ParallelSortProcessorCount < 2 || Volatile.Read(ref parallelSortActive) != 0 ||
            !HasParallelDisorder<T>(values, comparer))
            return false;

        if (Interlocked.CompareExchange(ref parallelSortActive, 1, 0) != 0)
            return false;

        try
        {
            int workers = 2;
            while (workers * 2 <= ParallelSortProcessorCount &&
                   values.Length / (workers * 2) >= 1024)
                workers *= 2;

            if (values.Length > 32768 || !TrySortParallelPartitions(values, comparer, Math.Min(workers, 4)))
                SortParallelRuns(values, comparer, workers);
            return true;
        }
        finally
        {
            Volatile.Write(ref parallelSortActive, 0);
        }
    }

    // Partition a scratch copy into disjoint ordered ranges before dispatching.
    // This removes merge passes and a second pooled array for medium inputs.
    // Reject severely imbalanced partitions without touching the caller span.
    private static bool TrySortParallelPartitions<T>(Span<T> values, IComparer<T> comparer, int workers)
    {
        int length = values.Length;
        var pool = ArrayPool<T>.Shared;
        T[] scratch = pool.Rent(length);
        try
        {
            values.CopyTo(scratch.AsSpan(0, length));
            int first = PartitionParallelRange(scratch, 0, length, comparer);
            if (first < length / 8 || first > length - length / 8)
                return false;
            if (workers == 2)
            {
                Parallel.Invoke(SortParallelOptions,
                    () => Sort(scratch.AsSpan(0, first), comparer),
                    () => Sort(scratch.AsSpan(first, length - first), comparer));
            }
            else
            {
                int left = PartitionParallelRange(scratch, 0, first, comparer);
                int right = PartitionParallelRange(scratch, first, length, comparer);
                if (left < first / 8 || left > first - first / 8 ||
                    right - first < (length - first) / 8 ||
                    length - right < (length - first) / 8)
                    return false;
                Parallel.Invoke(SortParallelOptions,
                    () => Sort(scratch.AsSpan(0, left), comparer),
                    () => Sort(scratch.AsSpan(left, first - left), comparer),
                    () => Sort(scratch.AsSpan(first, right - first), comparer),
                    () => Sort(scratch.AsSpan(right, length - right), comparer));
            }
            scratch.AsSpan(0, length).CopyTo(values);
            return true;
        }
        finally
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                scratch.AsSpan(0, length).Clear();
            pool.Return(scratch);
        }
    }

    private static int PartitionParallelRange<T>(T[] array, int start, int end, IComparer<T> comparer)
    {
        ref T data = ref MemoryMarshal.GetArrayDataReference(array);
        T a = Unsafe.Add(ref data, start);
        T b = Unsafe.Add(ref data, start + ((end - start) >> 1));
        T c = Unsafe.Add(ref data, end - 1);
        if (comparer.Compare(a, b) > 0) (a, b) = (b, a);
        if (comparer.Compare(b, c) > 0) (b, c) = (c, b);
        if (comparer.Compare(a, b) > 0) b = a;
        T pivot = b;
        int left = start, right = end - 1;
        while (left <= right)
        {
            while (left <= right && comparer.Compare(Unsafe.Add(ref data, left), pivot) < 0)
                left++;
            while (left <= right && comparer.Compare(Unsafe.Add(ref data, right), pivot) > 0)
                right--;
            if (left > right) break;
            ref T l = ref Unsafe.Add(ref data, left++);
            ref T r = ref Unsafe.Add(ref data, right--);
            (l, r) = (r, l);
        }
        return left;
    }

    private static bool HasParallelDisorder<T>(ReadOnlySpan<T> values, IComparer<T> comparer)
    {
        ref T data = ref MemoryMarshal.GetReference(values);
        for (int block = 0; block < 4; block++)
        {
            int offset = (values.Length >> 2) * block;
            int ascending = 0, descending = 0;
            for (int i = 0; i < 8; i++)
            {
                int c = comparer.Compare(Unsafe.Add(ref data, offset + i),
                    Unsafe.Add(ref data, offset + i + 1));
                ascending += c < 0 ? 1 : 0;
                descending += c > 0 ? 1 : 0;
            }
            if (ascending < 2 || descending < 2) return false;
        }
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ParallelBoundary(int length, int index, int parts) =>
        (int)((long)length * index / parts);

    private static void SortParallelRuns<T>(Span<T> values, IComparer<T> comparer, int workers)
    {
        int length = values.Length;
        var pool = ArrayPool<T>.Shared;
        T[] first = pool.Rent(length);
        T[]? second = null;
        bool clear = RuntimeHelpers.IsReferenceOrContainsReferences<T>();
        try
        {
            second = pool.Rent(length);
            values.CopyTo(first.AsSpan(0, length));

            // Only managed arrays cross thread boundaries: caller spans can be
            // stack-backed, native-backed, or slices of movable managed memory.
            Parallel.For(0, workers, SortParallelOptions, worker =>
            {
                int start = ParallelBoundary(length, worker, workers);
                int end = ParallelBoundary(length, worker + 1, workers);
                Sort(first.AsSpan(start, end - start), comparer);
            });

            T[] source = first, target = second;
            for (int run = 1; run < workers; run *= 2)
            {
                int groupSize = run * 2;
                Parallel.For(0, workers, SortParallelOptions, worker =>
                {
                    int group = worker / groupSize * groupSize;
                    int start = ParallelBoundary(length, group, workers);
                    int middle = ParallelBoundary(length, group + run, workers);
                    int end = ParallelBoundary(length, group + groupSize, workers);
                    int outputStart = ParallelBoundary(length, worker, workers);
                    int outputEnd = ParallelBoundary(length, worker + 1, workers);

                    MergeParallelRange(source, target, start, middle, end,
                        outputStart, outputEnd, comparer);
                });
                (source, target) = (target, source);
            }

            source.AsSpan(0, length).CopyTo(values);
        }
        finally
        {
            if (clear)
            {
                first.AsSpan(0, length).Clear();
                if (second is not null) second.AsSpan(0, length).Clear();
            }
            if (second is not null) pool.Return(second);
            pool.Return(first);
        }
    }

    // Find a diagonal in the merge matrix. Equal values are consumed from the
    // left run first; this gives adjacent workers disjoint input ranges.
    private static int MergeParallelRank<T>(ref T data, int start, int middle, int end,
        int rank, IComparer<T> comparer)
    {
        int leftLength = middle - start, rightLength = end - middle;
        int lo = Math.Max(0, rank - rightLength), hi = Math.Min(rank, leftLength);
        while (lo < hi)
        {
            int left = lo + ((hi - lo) >> 1);
            int right = rank - left;
            if (right > 0 && left < leftLength &&
                comparer.Compare(Unsafe.Add(ref data, middle + right - 1),
                    Unsafe.Add(ref data, start + left)) >= 0)
                lo = left + 1;
            else
                hi = left;
        }
        return lo;
    }

    private static void MergeParallelRange<T>(T[] source, T[] target, int start, int middle,
        int end, int outputStart, int outputEnd, IComparer<T> comparer)
    {
        ref T input = ref MemoryMarshal.GetArrayDataReference(source);
        ref T output = ref MemoryMarshal.GetArrayDataReference(target);

        if (comparer.Compare(Unsafe.Add(ref input, middle - 1),
            Unsafe.Add(ref input, middle)) <= 0)
        {
            source.AsSpan(outputStart, outputEnd - outputStart)
                .CopyTo(target.AsSpan(outputStart));
            return;
        }

        int rank = outputStart - start;
        int leftCount = MergeParallelRank(ref input, start, middle, end, rank, comparer);
        int left = start + leftCount, right = middle + rank - leftCount;
        int write = outputStart;
        while (write < outputEnd && left < middle && right < end)
        {
            ref T a = ref Unsafe.Add(ref input, left);
            ref T b = ref Unsafe.Add(ref input, right);
            if (comparer.Compare(a, b) <= 0)
            {
                Unsafe.Add(ref output, write++) = a;
                left++;
            }
            else
            {
                Unsafe.Add(ref output, write++) = b;
                right++;
            }
        }

        // CopyTo uses the runtime's vectorized memmove and GC write barriers.
        int remaining = outputEnd - write;
        if (remaining != 0)
            source.AsSpan(left < middle ? left : right, remaining)
                .CopyTo(target.AsSpan(write));
    }
}
