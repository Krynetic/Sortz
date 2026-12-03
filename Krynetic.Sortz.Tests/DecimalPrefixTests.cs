using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class DecimalPrefixTests
{
    [Theory]
    [InlineData(128)]
    [InlineData(1024)]
    [InlineData(10000)]
    public void DecimalPowersAndScaleBoundaries(int count)
    {
        var random = new Random(count);
        var values = new decimal[count];
        for (int i = 0; i < count; i++)
        {
            int scale = random.Next(29);
            int power = random.Next(29);
            decimal coefficient = 1m;
            for (int j = 0; j < power; j++) coefficient *= 10m;
            coefficient += random.Next(-1, 2);
            var bits = decimal.GetBits(coefficient);
            values[i] = new decimal(bits[0], bits[1], bits[2], random.Next(2) == 0, (byte)scale);
        }
        var expected = (decimal[])values.Clone();
        Array.Sort(expected);
        Sortz.Sort(values.AsSpan());
        Assert.Equal(expected, values);
    }

    [Fact]
    public void CompactPrefixPreservesCoefficientsNearHighWordBoundaries()
    {
        var random = new Random(11);
        decimal[] values = Enumerable.Range(0, 2048).Select(i =>
        {
            int boundary = i % 2 == 0 ? 54_210_108 : 542_101_086;
            int high = boundary + random.Next(-2, 3);
            int low = (int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1);
            int middle = (int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1);
            return new decimal(low, middle, high, random.Next(2) == 0, (byte)random.Next(29));
        }).ToArray();
        decimal[] expected = (decimal[])values.Clone();
        Array.Sort(expected);

        Sortz.Sort(values.AsSpan());

        Assert.Equal(expected, values);
        Assert.Equal(expected.Select(value => string.Join(",", decimal.GetBits(value))).Order(),
            values.Select(value => string.Join(",", decimal.GetBits(value))).Order());
    }

    [Theory]
    [InlineData(128)]
    [InlineData(1024)]
    [InlineData(10000)]
    public void Int128PrefixCollisions(int count)
    {
        var random = new Random(count);
        Int128[] values = Enumerable.Range(0, count).Select(i =>
            ((Int128)(i % 5 - 2) << 64) | (ulong)random.NextInt64()).ToArray();
        var expected = (Int128[])values.Clone();
        Array.Sort(expected);
        Sortz.Sort(values.AsSpan());
        Assert.Equal(expected, values);
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(10001)]
    public void SparseWideProjectionResolvesEqualHighPrefixes(int length)
    {
        var random = new Random(length);
        Int128[] signed = Enumerable.Range(0, length)
            .Select(i => ((Int128)((i / 9 - length / 18L) << 50) << 64)
                | (ulong)random.NextInt64(long.MinValue, long.MaxValue)).ToArray();
        UInt128[] unsigned = signed.Select(value => unchecked((UInt128)value)).ToArray();

        Check(signed, random);
        Check(unsigned, random);

        static void Check<T>(T[] expected, Random random)
        {
            Array.Sort(expected);
            T[] values = (T[])expected.Clone();
            for (int i = 0; i < values.Length / 40; i++)
            {
                int left = random.Next(values.Length), right = random.Next(values.Length);
                (values[left], values[right]) = (values[right], values[left]);
            }

            Sortz.Sort(values.AsSpan());

            Assert.Equal(expected, values);
        }
    }
}
