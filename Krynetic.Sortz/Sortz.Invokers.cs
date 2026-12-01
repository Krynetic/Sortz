using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    /// <summary>
    /// Sorts the elements of the specified span from <paramref name="start"/> to the end of the span.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="values">The span containing the elements to sort.</param>
    /// <param name="start">The zero-based index of the first element to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="start"/> is outside the bounds of the span.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(Span<T> values, int start, IComparer<T>? comparer = null) =>
        Sort(values.Slice(start), comparer);

    /// <summary>
    /// Sorts the specified range of a span in place, leaving elements outside the
    /// range unchanged.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="values">The span containing the elements to sort.</param>
    /// <param name="index">The zero-based index of the first element to sort.</param>
    /// <param name="count">The number of elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> or <paramref name="count"/> is negative.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The specified range extends beyond the end of <paramref name="values"/>.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(Span<T> values, int index, int count, IComparer<T>? comparer = null) =>
        Sort(values.Slice(index, count), comparer);

    // ----

    /// <summary>
    /// Sorts the elements of the specified array in place.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="array">The array containing the elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="array"/> is <see langword="null"/>.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(T[] array, IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(array);
        Sort(array.AsSpan(), comparer);
    }

    /// <summary>
    /// Sorts the specified range of an array in place.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="array">The array containing the elements to sort.</param>
    /// <param name="index">The zero-based index of the first element to sort.</param>
    /// <param name="count">The number of elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="array"/> is <see langword="null"/>.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(T[] array, int index, int count, IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(array);
        Sort(array.AsSpan(index, count), comparer);
    }

    /// <summary>
    /// Sorts the elements of the specified array from <paramref name="start"/> to the end of the array.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="array">The array containing the elements to sort.</param>
    /// <param name="start">The zero-based index of the first element to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="array"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="start"/> is outside the bounds of the array.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(T[] array, int start, IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(array);
        Sort(array.AsSpan(start), comparer);
    }

    // ----

    /// <summary>
    /// Sorts the elements of the specified list in place using highly optimized
    /// sorting algorithms specialized for the element type.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="list">The list containing the elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(List<T> list, IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        Sort(CollectionsMarshal.AsSpan(list), comparer);
    }

    /// <summary>
    /// Sorts the specified range of a list in place.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="list">The list containing the elements to sort.</param>
    /// <param name="index">The zero-based index of the first element to sort.</param>
    /// <param name="count">The number of elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="list"/> is <see langword="null"/>.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(List<T> list, int index, int count, IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        Sort(CollectionsMarshal.AsSpan(list).Slice(index, count), comparer);
    }

    /// <summary>
    /// Sorts the elements of the specified list from <paramref name="start"/> to the end of the list.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="list">The list containing the elements to sort.</param>
    /// <param name="start">The zero-based index of the first element to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="list"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="start"/> is outside the bounds of the list.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(List<T> list, int start, IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        Sort(CollectionsMarshal.AsSpan(list).Slice(start), comparer);
    }

    // ----

    /// <summary>
    /// Sorts the elements of the specified memory region in place.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="memory">The memory containing the elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(Memory<T> memory, IComparer<T>? comparer = null) =>
        Sort(memory.Span, comparer);

    /// <summary>
    /// Sorts the specified range of memory in place.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="memory">The memory containing the elements to sort.</param>
    /// <param name="index">The zero-based index of the first element to sort.</param>
    /// <param name="count">The number of elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> or <paramref name="count"/> is negative.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The range specified by <paramref name="index"/> and <paramref name="count"/>
    /// extends beyond the end of <paramref name="memory"/>.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(Memory<T> memory, int index, int count, IComparer<T>? comparer = null) =>
        Sort(memory.Slice(index, count), comparer);

    /// <summary>
    /// Sorts the elements of the specified memory region from <paramref name="start"/> to the end of the memory.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="memory">The memory containing the elements to sort.</param>
    /// <param name="start">The zero-based index of the first element to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="start"/> is outside the bounds of the memory.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(Memory<T> memory, int start, IComparer<T>? comparer = null) =>
        Sort(memory.Slice(start), comparer);

    // ----

    /// <summary>
    /// Sorts the elements of the specified array segment in place,
    /// leaving elements outside the segment unchanged.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="segment">The array segment containing the elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(ArraySegment<T> segment, IComparer<T>? comparer = null) =>
        Sort(segment.AsSpan(), comparer);

    /// <summary>
    /// Sorts the specified range of an array segment in place, leaving elements
    /// outside the range unchanged.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="segment">The array segment containing the elements to sort.</param>
    /// <param name="index">The zero-based index within the segment of the first element to sort.</param>
    /// <param name="count">The number of elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> or <paramref name="count"/> is negative.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The range specified by <paramref name="index"/> and <paramref name="count"/>
    /// extends beyond the end of <paramref name="segment"/>.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(ArraySegment<T> segment, int index, int count, IComparer<T>? comparer = null) =>
        Sort(segment.AsSpan().Slice(index, count), comparer);

    /// <summary>
    /// Sorts the elements of the specified array segment from <paramref name="start"/> to the end of the segment.
    /// Elements outside the segment remain unchanged.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="segment">The array segment containing the elements to sort.</param>
    /// <param name="start">The zero-based index within the segment of the first element to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="start"/> is outside the bounds of the segment.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(ArraySegment<T> segment, int start, IComparer<T>? comparer = null) =>
        Sort(segment.AsSpan().Slice(start), comparer);

    // ----

    /// <summary>
    /// Sorts the elements of the memory region exposed by the specified
    /// memory owner in place.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="owner">The owner of the memory containing the elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="owner"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>
    /// Sorts the entire exposed memory region without transferring ownership
    /// or disposing the memory owner.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(IMemoryOwner<T> owner, IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        Sort(owner.Memory.Span, comparer);
    }

    /// <summary>
    /// Sorts the specified range of memory exposed by a memory owner in place.
    /// The owner remains responsible for the memory and is not disposed.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="owner">The owner of the memory containing the elements to sort.</param>
    /// <param name="index">The zero-based index within the owner's memory of the first element to sort.</param>
    /// <param name="count">The number of elements to sort.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="owner"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> or <paramref name="count"/> is negative.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The range specified by <paramref name="index"/> and <paramref name="count"/>
    /// extends beyond the end of the memory exposed by <paramref name="owner"/>.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(IMemoryOwner<T> owner, int index, int count, IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        Sort(owner.Memory.Slice(index, count), comparer);
    }

    /// <summary>
    /// Sorts the elements exposed by the specified memory owner from <paramref name="start"/> to the end of its memory.
    /// </summary>
    /// <typeparam name="T">The type of elements to sort.</typeparam>
    /// <param name="owner">The owner of the memory containing the elements to sort.</param>
    /// <param name="start">The zero-based index of the first element to sort within the owner's memory.</param>
    /// <param name="comparer">
    /// The comparer used to determine the order of elements.
    /// If <see langword="null"/>, <see cref="Comparer{T}.Default"/> is used.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="owner"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="start"/> is outside the bounds of the owner's memory.
    /// </exception>
    /// <remarks>
    /// The memory owner is neither disposed nor transferred by this method.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sort<T>(IMemoryOwner<T> owner, int start, IComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        Sort(owner.Memory.Slice(start), comparer);
    }
}
