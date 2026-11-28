using System.Numerics;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // CompareTo places every NaN before numeric values. Strip boundary runs
    // without transforming or reordering individual NaN bit patterns.
    private static bool TryOrderedFloating<T>(Span<T> values)
        where T : unmanaged, IFloatingPointIeee754<T>, IComparable<T>
    {
        if (values.Length < 2) return true;
        if (T.IsNaN(values[0]))
        {
            int first = 1;
            while (first < values.Length && T.IsNaN(values[first])) first++;
            return TryOrderedNumeric(values[first..]);
        }

        if (!T.IsNaN(values[^1])) return TryOrderedNumeric(values);

        int end = values.Length - 1;
        while (end > 0 && T.IsNaN(values[end - 1])) end--;
        Span<T> numbers = values[..end];
        bool descending = numbers[0].CompareTo(numbers[^1]) >= 0;
        if (!TryOrderedNumeric(numbers, reverseDescending: false)) return false;

        // A descending numeric run plus trailing NaNs needs just one reversal.
        // An ascending run plus trailing NaNs needs a rotation instead.
        if (!descending) numbers.Reverse();
        values.Reverse();
        return true;
    }

}
