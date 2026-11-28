using System.Buffers;
using System.Globalization;
using System.Numerics;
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

    // Decimal prefix extraction is independent per value. Use the same
    // exact normalization as the sequential path, with bounded workers
    // and pooled arrays so no caller-owned span crosses a thread boundary.
    private static bool TryParallelDecimalProjection(ReadOnlySpan<decimal> values,
        Span<int> keys, uint indexMask, out uint first, out uint varying)
    {
        first = varying = 0;
        int length = values.Length;
        if (length < 8192 || ParallelSortProcessorCount < 2 ||
            Volatile.Read(ref parallelSortActive) != 0)
            return false;

        // Parallel projection pays off on the sparse path; random inputs
        // should avoid the array copies and scheduling overhead.
        int disorder = 0;
        for (int i = 1; i <= 16; i++)
            if (decimal.Compare(values[i - 1], values[i]) > 0 && ++disorder > 4)
                return false;
        int stride = length >> 2;
        for (int block = 1; block <= 3; block++)
        {
            disorder = 0;
            int start = block * stride;
            for (int i = start; i < start + 8; i++)
                if (decimal.Compare(values[i - 1], values[i]) > 0 && ++disorder > 3)
                    return false;
        }
        if (Interlocked.CompareExchange(ref parallelSortActive, 1, 0) != 0)
            return false;

        decimal[]? source = null;
        int[]? destination = null;
        try
        {
            source = ArrayPool<decimal>.Shared.Rent(length);
            destination = ArrayPool<int>.Shared.Rent(length);
            values.CopyTo(source.AsSpan(0, length));
            Span<int> parts = stackalloc int[4];
            uint firstPrefix = ((uint)(DecimalPrefix(source[0], parts) >> 32) ^
                0x80000000u) & ~indexMask;
            int differences = 0;
            int workers = Math.Min(ParallelSortProcessorCount, Math.Max(2, length / 2048));
            decimal[] input = source;
            int[] output = destination;
            Parallel.For(0, workers, SortParallelOptions, worker =>
            {
                Span<int> localParts = stackalloc int[4];
                int start = ParallelBoundary(length, worker, workers);
                int end = ParallelBoundary(length, worker + 1, workers);
                uint local = 0;
                for (int i = start; i < end; i++)
                {
                    uint prefix = ((uint)(DecimalPrefix(input[i], localParts) >> 32) ^
                        0x80000000u) & ~indexMask;
                    output[i] = (int)(prefix | (uint)i);
                    local |= prefix ^ firstPrefix;
                }
                Interlocked.Or(ref differences, (int)local);
            });
            destination.AsSpan(0, length).CopyTo(keys);
            first = firstPrefix;
            varying = (uint)differences;
            return true;
        }
        finally
        {
            if (destination is not null) ArrayPool<int>.Shared.Return(destination);
            if (source is not null) ArrayPool<decimal>.Shared.Return(source);
            Volatile.Write(ref parallelSortActive, 0);
        }
    }

    // Exact culture comparison can dominate a large ordered string sort.
    // Probe first to keep random/sparse disorder on the sequential path.
    // Every adjacent pair, including chunk boundaries, is checked once.
    private static bool? TryParallelCultureOrder(ReadOnlySpan<string?> values,
        CompareInfo compare, bool descending)
    {
        int length = values.Length;
        if (length < 4096 || ParallelSortProcessorCount < 2 ||
            Volatile.Read(ref parallelSortActive) != 0)
            return null;

        for (int block = 0; block < 4; block++)
        {
            int start = 1 + (length >> 2) * block;
            for (int i = start; i < start + 8; i++)
            {
                int order = compare.Compare(values[i - 1], values[i], CompareOptions.None);
                if (descending ? order < 0 : order > 0) return false;
            }
        }

        if (Interlocked.CompareExchange(ref parallelSortActive, 1, 0) != 0)
            return null;

        string?[]? rented = null;
        try
        {
            rented = ArrayPool<string?>.Shared.Rent(length);
            values.CopyTo(rented.AsSpan(0, length));
            string?[] source = rented;
            int workers = Math.Min(ParallelSortProcessorCount, Math.Max(2, length / 1024));
            int invalid = 0;
            Parallel.For(0, workers, SortParallelOptions, (worker, state) =>
            {
                int start = 1 + ParallelBoundary(length - 1, worker, workers);
                int end = 1 + ParallelBoundary(length - 1, worker + 1, workers);
                string? previous = source[start - 1];
                for (int i = start; i < end; i++)
                {
                    // Poll only periodically: an ordered run is the usual
                    // case after the probes, and comparisons dominate cost.
                    if ((i & 63) == 0 && state.IsStopped) return;
                    string? current = source[i];
                    int order = compare.Compare(previous, current, CompareOptions.None);
                    if (descending ? order < 0 : order > 0)
                    {
                        Interlocked.Exchange(ref invalid, 1);
                        state.Stop();
                        return;
                    }
                    previous = current;
                }
            });
            return invalid == 0;
        }
        finally
        {
            if (rented is not null)
            {
                rented.AsSpan(0, length).Clear();
                ArrayPool<string?>.Shared.Return(rented);
            }
            Volatile.Write(ref parallelSortActive, 0);
        }
    }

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

            SortParallelRuns(values, comparer, workers);
            return true;
        }
        finally
        {
            Volatile.Write(ref parallelSortActive, 0);
        }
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
                SortComparableParallelChunk(first.AsSpan(start, end - start), comparer);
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

    // Parallel sorting is only dispatched for non-string reference types
    // implementing IComparable<T> with their default comparer.
    private static void SortComparableParallelChunk<T>(Span<T> values, IComparer<T> comparer)
    {
        if (TryOrdered(values, comparer)) return;
        int depth = 2 * (System.Numerics.BitOperations.Log2((uint)values.Length) + 1);
        int first = 0;
        ref T data = ref MemoryMarshal.GetReference(values);
        for (int i = 0; i < values.Length; i++)
        {
            ref T item = ref Unsafe.Add(ref data, i);
            if (item is null)
            {
                ref T target = ref Unsafe.Add(ref data, first++);
                (target, item) = (item, target);
            }
        }
        var nonNull = values[first..];
        if (nonNull.Length < 256 || !TryRepairParallelLegacy(nonNull))
            SortComparableParallelLegacy(nonNull, depth);
    }

    // Preserve the original main-branch worker algorithms independently of
    // sequential tuning: medium random reference benchmarks responded differently.
    // Compact a monotonic subsequence and merge only the rejected keys.
    // On failure restore the permutation before falling back to introsort.
    private static bool TryRepairParallelLegacy<T>(Span<T> values)
    {
        int length = values.Length;
        int disorder = 0;
        for (int i = 1; i <= 16; i++)
            if (((IComparable<T>)values[i]!).CompareTo(values[i - 1]) < 0 && ++disorder > 4)
                return false;

        // Reject random input before renting scratch or compacting references.
        for (int block = 1; block <= 3; block++)
        {
            int start = (length >> 2) * block;
            disorder = 0;
            for (int i = start; i < start + 8; i++)
                if (((IComparable<T>)values[i]!).CompareTo(values[i - 1]) < 0 && ++disorder > 2)
                    return false;
        }

        int capacity = Math.Max(8, length >> 3);
        T[] rented = ArrayPool<T>.Shared.Rent(capacity);
        Span<T> rejected = rented.AsSpan(0, capacity);
        int kept = 1, dropped = 0;
        try
        {
            for (int read = 1; read < length; read++)
            {
                T key = values[read];
                var comparable = (IComparable<T>)key!;
                if (comparable.CompareTo(values[kept - 1]) >= 0)
                {
                    if (kept != read) values[kept] = key;
                    kept++;
                    continue;
                }

                int cut = kept - 1, limit = Math.Max(0, kept - 8);
                while (cut > limit && comparable.CompareTo(values[cut - 1]) < 0)
                    cut--;
                bool removeSuffix = cut == 0 || comparable.CompareTo(values[cut - 1]) >= 0;
                int count = removeSuffix ? kept - cut : 1;
                if (count > capacity - dropped)
                {
                    values[read..].CopyTo(values[kept..]);
                    rejected[..dropped].CopyTo(values[(length - dropped)..]);
                    return false;
                }

                if (removeSuffix)
                {
                    values.Slice(cut, count).CopyTo(rejected[dropped..]);
                    dropped += count;
                    values[cut] = key;
                    kept = cut + 1;
                }
                else rejected[dropped++] = key;
            }

            if (dropped == 0) return true;
            SortComparableParallelLegacy(rejected[..dropped], 2 * (BitOperations.Log2((uint)dropped) + 1));
            int left = kept, output = length;
            for (int right = dropped - 1; right >= 0; right--)
            {
                T key = rejected[right];
                var comparable = (IComparable<T>)key!;
                int lo = 0, hi = left;
                while (lo < hi)
                {
                    int mid = lo + ((hi - lo) >> 1);
                    if (comparable.CompareTo(values[mid]) < 0) hi = mid;
                    else lo = mid + 1;
                }

                int count = left - lo;
                output -= count;
                if (count != 0) values.Slice(lo, count).CopyTo(values[output..]);
                values[--output] = key;
                left = lo;
            }
            return true;
        }
        finally
        {
            ArrayPool<T>.Shared.Return(rented, clearArray: true);
        }
    }

    private static void SortComparableParallelLegacy<T>(Span<T> values, int depth)
    {
        while (values.Length > 16)
        {
            if (depth-- == 0)
            {
                HeapSort(values, Comparer<T>.Default);
                return;
            }

            ref T data = ref MemoryMarshal.GetReference(values);
            int last = values.Length - 1, middle = last >> 1;
            T a = data, b = Unsafe.Add(ref data, middle), c = Unsafe.Add(ref data, last);
            if (((IComparable<T>)a!).CompareTo(b) > 0) (a, b) = (b, a);
            if (((IComparable<T>)a!).CompareTo(c) > 0) (a, c) = (c, a);
            if (((IComparable<T>)b!).CompareTo(c) > 0) (b, c) = (c, b);
            data = a;
            Unsafe.Add(ref data, middle) = Unsafe.Add(ref data, last - 1);
            Unsafe.Add(ref data, last - 1) = b;
            Unsafe.Add(ref data, last) = c;

            var pivot = (IComparable<T>)b!;
            int left;
            if (values.Length >= 256)
                left = PartitionComparableIndexed(ref data, last - 2, pivot);
            else
            {
                left = 0;
                int right = last - 1;
                while (true)
                {
                    do { left++; } while (left < last - 1 &&
                        pivot.CompareTo(Unsafe.Add(ref data, left)) > 0);
                    do { right--; } while (right > 0 &&
                        pivot.CompareTo(Unsafe.Add(ref data, right)) < 0);
                    if (left >= right) break;
                    ref T l = ref Unsafe.Add(ref data, left);
                    ref T r = ref Unsafe.Add(ref data, right);
                    (l, r) = (r, l);
                }
            }

            Unsafe.Add(ref data, last - 1) = Unsafe.Add(ref data, left);
            Unsafe.Add(ref data, left) = b;
            Span<T> lower = values[..left], upper = values[(left + 1)..];
            if (lower.Length < upper.Length)
            {
                SortComparableParallelLegacy(lower, depth);
                values = upper;
            }
            else
            {
                SortComparableParallelLegacy(upper, depth);
                values = lower;
            }
        }

        ref T input = ref MemoryMarshal.GetReference(values);
        for (int i = 1; i < values.Length; i++)
        {
            T key = Unsafe.Add(ref input, i);
            var comparable = (IComparable<T>)key!;
            if (comparable.CompareTo(Unsafe.Add(ref input, i - 1)) >= 0)
                continue;
            int j = i;
            do
            {
                Unsafe.Add(ref input, j) = Unsafe.Add(ref input, j - 1);
                j--;
            } while (j > 0 && comparable.CompareTo(Unsafe.Add(ref input, j - 1)) < 0);
            Unsafe.Add(ref input, j) = key;
        }
    }

    private static int PartitionComparableIndexed<T>(ref T data, int right, IComparable<T> pivot)
    {
        const int Block = 32;
        Span<int> indices = stackalloc int[Block * 2];
        ref int leftIndices = ref MemoryMarshal.GetReference(indices);
        ref int rightIndices = ref Unsafe.Add(ref leftIndices, Block);
        int left = 1, lc = 0, rc = 0, li = 0, ri = 0;

        while (right - left + 1 >= Block * 2)
        {
            if (lc == 0)
            {
                li = 0;
                for (int i = 0; i < Block; i++)
                {
                    Unsafe.Add(ref leftIndices, lc) = i;
                    lc += pivot.CompareTo(Unsafe.Add(ref data, left + i)) <= 0 ? 1 : 0;
                }
            }

            if (rc == 0)
            {
                ri = 0;
                for (int i = 0; i < Block; i++)
                {
                    Unsafe.Add(ref rightIndices, rc) = i;
                    rc += pivot.CompareTo(Unsafe.Add(ref data, right - i)) >= 0 ? 1 : 0;
                }
            }

            int swaps = Math.Min(lc, rc);
            for (int i = 0; i < swaps; i++)
            {
                ref T a = ref Unsafe.Add(ref data, left + Unsafe.Add(ref leftIndices, li + i));
                ref T b = ref Unsafe.Add(ref data, right - Unsafe.Add(ref rightIndices, ri + i));
                (a, b) = (b, a);
            }

            lc -= swaps; rc -= swaps; li += swaps; ri += swaps;
            if (lc == 0) left += Block;
            if (rc == 0) right -= Block;
        }

        // Any partially consumed block remains inside this scalar tail.
        while (left <= right)
        {
            while (left <= right && pivot.CompareTo(Unsafe.Add(ref data, left)) > 0)
                left++;
            while (left <= right && pivot.CompareTo(Unsafe.Add(ref data, right)) < 0)
                right--;
            if (left > right) break;
            ref T a = ref Unsafe.Add(ref data, left++);
            ref T b = ref Unsafe.Add(ref data, right--);
            (a, b) = (b, a);
        }
        return left;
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
