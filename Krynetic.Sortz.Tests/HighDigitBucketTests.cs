using System.Numerics;
using System.Runtime.InteropServices;
using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class HighDigitBucketTests
{
    [Theory]
    [InlineData(4096, false)]
    [InlineData(10001, false)]
    [InlineData(10001, true)]
    public void SortsSignedAndUnsignedSlices(int length, bool denseHighDigit)
    {
        Verify<int>(length, denseHighDigit);
        Verify<uint>(length, denseHighDigit);
        Verify<long>(length, denseHighDigit);
        Verify<ulong>(length, denseHighDigit);
        Verify<Int128>(length, denseHighDigit);
        Verify<UInt128>(length, denseHighDigit);
    }

    private static void Verify<T>(int length, bool denseHighDigit)
        where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        T sentinel = T.CreateTruncating(37);
        T[] values = new T[length + 2];
        values[0] = values[^1] = sentinel;
        Span<T> input = values.AsSpan(1, length);
        new Random(42).NextBytes(MemoryMarshal.AsBytes(input));
        if (denseHighDigit)
        {
            for (int i = 0; i < length; i++)
                input[i] &= T.CreateTruncating(0xffff);
        }
        input[0] = T.MaxValue;
        input[^1] = T.MinValue;

        T[] expected = input.ToArray();
        Array.Sort(expected);
        Sortz.Sort(input);
        Assert.True(input.SequenceEqual(expected));
        Assert.Equal(sentinel, values[0]);
        Assert.Equal(sentinel, values[^1]);
    }
}
