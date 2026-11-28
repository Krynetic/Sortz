using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class IterationFourTests
{
    [Fact]
    public void Boolean128EveryCountAndUnalignedSlice()
    {
        var random = new Random(42);
        for (int zero = 0; zero <= 128; zero++)
        {
            bool[] data = new bool[130];
            data[0] = true;
            data[^1] = false;
            var slice = data.AsSpan(1, 128);
            slice[zero..].Fill(true);
            for (int i = 127; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (slice[i], slice[j]) = (slice[j], slice[i]);
            }
            Sortz.Sort(slice);
            for (int i = 0; i < 128; i++) Assert.Equal(i >= zero, slice[i]);
            Assert.True(data[0]);
            Assert.False(data[^1]);
        }
    }

    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(1024)]
    public void WideKeysEqualHighWordsAndSparseDisorder(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 5; pattern++)
        {
            UInt128[] values = Enumerable.Range(0, length).Select(i =>
                ((UInt128)(pattern == 0 ? 5UL : (ulong)random.NextInt64()) << 64) |
                (ulong)random.NextInt64()).ToArray();
            Array.Sort(values);
            if (pattern == 1) Array.Reverse(values);
            else if (pattern != 0)
                for (int i = 0; i < Math.Max(1, length / (pattern == 4 ? 3 : 31)); i++)
                {
                    int a = random.Next(length), b = random.Next(length);
                    (values[a], values[b]) = (values[b], values[a]);
                }
            var expected = (UInt128[])values.Clone();
            Array.Sort(expected);
            var signed = values.Select(x => unchecked((Int128)(x ^ (UInt128.One << 127)))).ToArray();
            var expectedSigned = (Int128[])signed.Clone();
            Array.Sort(expectedSigned);
            Sortz.Sort(values.AsSpan());
            Sortz.Sort(signed.AsSpan());
            Assert.Equal(expected, values);
            Assert.Equal(expectedSigned, signed);
        }
    }
}
