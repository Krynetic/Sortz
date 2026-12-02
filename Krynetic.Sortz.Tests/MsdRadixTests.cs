using System.Numerics;
using System.Runtime.InteropServices;
using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class MsdRadixTests
{
    [Theory]
    [InlineData(524287, false, false)]
    [InlineData(524293, false, false)]
    [InlineData(524289, true, false)]
    [InlineData(524291, false, true)]
    public void SortsLargeIntegerSlices(int length, bool fixedLowByte, bool skewedBetweenSamples)
    {
        Verify<int>(length, fixedLowByte, skewedBetweenSamples);
        Verify<uint>(length, fixedLowByte, skewedBetweenSamples);
        Verify<long>(length, fixedLowByte, skewedBetweenSamples);
        Verify<ulong>(length, fixedLowByte, skewedBetweenSamples);
    }

    [Fact]
    public void SortsWideRadixBucketsWithAnOddTail() =>
        Verify<long>(8_388_613, fixedLowByte: false, skewedBetweenSamples: false);

    private static void Verify<T>(int length, bool fixedLowByte, bool skewedBetweenSamples)
        where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        T sentinel = T.CreateTruncating(37);
        T[] values = new T[length + 2];
        values[0] = values[^1] = sentinel;
        Span<T> input = values.AsSpan(1, length);
        new Random(42).NextBytes(MemoryMarshal.AsBytes(input));
        if (fixedLowByte)
        {
            T mask = ~T.CreateTruncating(255);
            for (int i = 0; i < length; i++)
                input[i] &= mask;
        }
        if (skewedBetweenSamples)
        {
            // Keep the sampled high bytes dispersed while concentrating the full histogram.
            int stride = length >> 4;
            T mask = T.CreateTruncating(65535);
            for (int i = 0; i < length; i++)
                if (i % stride >= 16)
                    input[i] &= mask;
        }

        if (!fixedLowByte)
        {
            input[0] = T.MaxValue;
            input[^1] = T.MinValue;
        }
        T[] expected = input.ToArray();
        Array.Sort(expected);
        Sortz.Sort(input);
        Assert.True(input.SequenceEqual(expected));
        Assert.Equal(sentinel, values[0]);
        Assert.Equal(sentinel, values[^1]);
    }
}
