using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class ProjectedSparseIterationTests
{
    [Theory]
    [InlineData(257)]
    [InlineData(1024)]
    [InlineData(4096)]
    [InlineData(4097)]
    [InlineData(10000)]
    public void SparseOrdinalProjectedKeysAreExact(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 5; pattern++)
        {
            string[] values = Enumerable.Range(0, length).Select(i => pattern == 0
                ? random.NextInt64().ToString("X16")
                : pattern == 1 ? "ABCD" + random.NextInt64().ToString("X16")
                : pattern == 2 ? "ABCDEF" + random.NextInt64().ToString("X16")
                : pattern == 3 ? random.Next(256).ToString("X8") : random.NextInt64().ToString("X16")).ToArray();
            Array.Sort(values, StringComparer.Ordinal);
            for (int i = 0; i < Math.Max(1, length / (pattern == 4 ? 3 : 31)); i++)
            {
                int a = random.Next(length), b = random.Next(length);
                (values[a], values[b]) = (values[b], values[a]);
            }
            var expected = (string[])values.Clone();
            Array.Sort(expected, StringComparer.Ordinal);
            Sortz.Sort(values.AsSpan(), StringComparer.Ordinal);
            Assert.Equal(expected, values);
        }
    }
}
