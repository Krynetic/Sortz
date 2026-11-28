using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class IterationSevenTests
{
    private sealed record Item(int Key, int Id) : IComparable<Item>
    {
        public int CompareTo(Item? other) => other is null ? 1 : Key.CompareTo(other.Key);
    }

    [Theory]
    [InlineData(2047)]
    [InlineData(2048)]
    [InlineData(10000)]
    public void ComparableOrderedScanPreservesNullsAndIdentity(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 5; pattern++)
        {
            Item?[] values = Enumerable.Range(0, length)
                .Select(i => i % 23 == 0 ? null : new Item(random.Next(64), i)).ToArray();
            if (pattern != 0)
            {
                Array.Sort(values);
                if (pattern == 2) Array.Reverse(values);
                if (pattern == 3)
                    (values[0], values[^1]) = (values[^1], values[0]);
                if (pattern == 4) Array.Fill(values, values[^1]);
            }
            var expected = values.ToArray();
            Array.Sort(expected);
            var ids = values.Where(x => x is not null).Select(x => x!.Id).Order().ToArray();
            Sortz.Sort(values.AsSpan());
            Assert.Equal(expected.Select(x => x?.Key), values.Select(x => x?.Key));
            Assert.Equal(ids, values.Where(x => x is not null).Select(x => x!.Id).Order().ToArray());
        }
    }

    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(1024)]
    [InlineData(10000)]
    public void NarrowSparseProbePreservesFullRange(int length)
    {
        var random = new Random(length);
        for (int trial = 0; trial < 5; trial++)
        {
            var signed = new short[length];
            random.NextBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(signed.AsSpan()));
            signed[0] = short.MinValue;
            signed[^1] = short.MaxValue;
            var unsigned = signed.Select(x => unchecked((ushort)x)).ToArray();
            if (trial != 0)
            {
                Array.Sort(signed);
                Array.Sort(unsigned);
                for (int i = 0; i < length / (trial == 4 ? 4 : 31); i++)
                {
                    int x = random.Next(length), y = random.Next(length);
                    (signed[x], signed[y]) = (signed[y], signed[x]);
                    (unsigned[x], unsigned[y]) = (unsigned[y], unsigned[x]);
                }
            }
            var expectedSigned = signed.ToArray();
            var expectedUnsigned = unsigned.ToArray();
            Array.Sort(expectedSigned);
            Array.Sort(expectedUnsigned);
            Sortz.Sort(signed.AsSpan());
            Sortz.Sort(unsigned.AsSpan());
            Assert.Equal(expectedSigned, signed);
            Assert.Equal(expectedUnsigned, unsigned);
        }
    }
}
