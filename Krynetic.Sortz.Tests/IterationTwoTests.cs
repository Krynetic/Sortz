using System.Globalization;
using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class IterationTwoTests
{
    [Theory]
    [InlineData(256)]
    [InlineData(1024)]
    [InlineData(10000)]
    public void DecimalAndReferenceEndpointRepair(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 5; pattern++)
        {
            decimal[] decimals = Enumerable.Range(0, length).Select(i =>
                new decimal(random.Next(), random.Next(), random.Next(), i % 2 == 0, (byte)(i % 29))).ToArray();
            Item[] items = Enumerable.Range(0, length).Select(i => new Item(random.Next(length / 3), i)).ToArray();
            Array.Sort(decimals);
            Array.Sort(items);
            for (int i = 0; i < Math.Max(1, length / (pattern == 0 ? 31 : pattern == 1 ? 80 : 3)); i++)
            {
                int x = random.Next(length), y = random.Next(length);
                (decimals[x], decimals[y]) = (decimals[y], decimals[x]);
                (items[x], items[y]) = (items[y], items[x]);
            }
            if (pattern == 4) { Array.Reverse(decimals, length / 4, length / 2); Array.Reverse(items, length / 4, length / 2); }
            var expected = decimals.OrderBy(x => x).ToArray();
            var encodings = decimals.Select(x => string.Join(",", decimal.GetBits(x))).OrderBy(x => x).ToArray();
            Sortz.Sort(decimals.AsSpan());
            Sortz.Sort(items.AsSpan());
            Assert.Equal(expected, decimals);
            Assert.Equal(encodings, decimals.Select(x => string.Join(",", decimal.GetBits(x))).OrderBy(x => x).ToArray());
            Assert.Equal(items.Select(x => x.Key).OrderBy(x => x), items.Select(x => x.Key));
            Assert.Equal(Enumerable.Range(0, length), items.Select(x => x.Id).OrderBy(x => x));
        }
    }

    private sealed record Item(int Key, int Id) : IComparable<Item>
    {
        public int CompareTo(Item? other) => other is null ? 1 : Key.CompareTo(other.Key);
    }

    [Theory]
    [InlineData(4096)]
    [InlineData(4097)]
    [InlineData(10000)]
    public void CultureVerificationChecksChunkBoundaries(int length)
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            string?[] sorted = Enumerable.Range(0, length).Select(i => i % 17 == 0 ? null : i % 11 == 0 ? "ä" + i : i.ToString("D8")).ToArray();
            Array.Sort(sorted);
            for (int pattern = 0; pattern < 4; pattern++)
            {
                var values = (string?[])sorted.Clone();
                if (pattern == 1) Array.Reverse(values);
                if (pattern == 2) (values[length / 2 - 1], values[length / 2 + 1]) = (values[length / 2 + 1], values[length / 2 - 1]);
                if (pattern == 3) (values[17], values[^2]) = (values[^2], values[17]);
                Sortz.Sort(values.AsSpan());
                for (int i = 1; i < length; i++) Assert.True(Comparer<string?>.Default.Compare(values[i - 1], values[i]) <= 0);
                Assert.Equal(sorted.OrderBy(x => x, StringComparer.Ordinal), values.OrderBy(x => x, StringComparer.Ordinal));
            }
        }
        finally { CultureInfo.CurrentCulture = old; }
    }
}
