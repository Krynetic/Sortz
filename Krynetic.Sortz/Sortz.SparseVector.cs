using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    // Called only for signed/unsigned 64-bit integers on AVX-512.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool CheckOrdered64<T>(ref T data, int length, int i, bool descending)
        where T : unmanaged, IComparable<T>
    {
        for (; i <= length - 32; i += 32)
        {
            var a = AdjacentDisorder64(ref data, i, descending);
            var b = AdjacentDisorder64(ref data, i + 8, descending);
            var c = AdjacentDisorder64(ref data, i + 16, descending);
            var d = AdjacentDisorder64(ref data, i + 24, descending);
            if (Vector512.ExtractMostSignificantBits(a | b | c | d) != 0) return false;
        }
        for (; i <= length - 8; i += 8)
            if (Vector512.ExtractMostSignificantBits(AdjacentDisorder64(ref data, i, descending)) != 0)
                return false;
        return i == length || Vector512.ExtractMostSignificantBits(
            AdjacentDisorder64(ref data, length - 8, descending)) == 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<T> AdjacentDisorder64<T>(ref T data, int i, bool descending)
        where T : unmanaged
    {
        var a = Vector512.LoadUnsafe(ref data, (nuint)(i - 1));
        var b = Vector512.LoadUnsafe(ref data, (nuint)i);
        return descending ? Vector512.LessThan(a, b) : Vector512.GreaterThan(a, b);
    }

}
