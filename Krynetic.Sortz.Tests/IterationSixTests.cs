using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class IterationSixTests
{
    [Theory]
    [InlineData(8191)]
    [InlineData(8192)]
    [InlineData(8193)]
    [InlineData(10000)]
    public void ParallelDecimalProjectionPreservesScaleAndPermutation(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 4; pattern++)
        {
            decimal[] values = Enumerable.Range(0, length).Select(i =>
                i % 19 == 0 ? new decimal(0, 0, 0, i % 2 == 0, (byte)(i % 29)) :
                i % 13 == 0 ? new decimal(100, 0, 0, i % 2 == 0, 2) :
                new decimal(random.Next(), random.Next(), random.Next(), i % 2 == 0, (byte)(i % 29))).ToArray();
            if (pattern != 0)
            {
                Array.Sort(values);
                for (int j = 0; j < length / (pattern == 1 ? 31 : pattern == 2 ? 80 : 3); j++)
                {
                    int x = random.Next(length), y = random.Next(length);
                    (values[x], values[y]) = (values[y], values[x]);
                }
            }
            var expected = (decimal[])values.Clone();
            Array.Sort(expected);
            var encodings = values.Select(x => string.Join(",", decimal.GetBits(x))).OrderBy(x => x).ToArray();
            Sortz.Sort(values.AsSpan());
            Assert.Equal(expected, values);
            Assert.Equal(encodings, values.Select(x => string.Join(",", decimal.GetBits(x))).OrderBy(x => x).ToArray());
        }
    }
}
