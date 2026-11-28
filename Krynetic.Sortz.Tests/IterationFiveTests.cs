using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class IterationFiveTests
{
    [Theory]
    [InlineData(1024)]
    [InlineData(1025)]
    [InlineData(10000)]
    [InlineData(10001)]
    public void SparseVectorRepairPreservesEveryValue(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 5; pattern++)
        {
            int[] ints = Enumerable.Range(0, length).Select(i => random.Next()).ToArray();
            ulong[] ulongs = Enumerable.Range(0, length).Select(i =>
                unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue))).ToArray();
            float[] floats = Enumerable.Range(0, length).Select(i => i % 101 == 0
                ? BitConverter.Int32BitsToSingle(unchecked((int)(0x7f800001u + (uint)i)))
                : i % 127 == 0 ? -0f : (float)random.NextDouble()).ToArray();
            Array.Sort(ints); Array.Sort(ulongs); Array.Sort(floats);
            if (pattern == 1) { Array.Reverse(ints); Array.Reverse(ulongs); Array.Reverse(floats); }
            else if (pattern != 0)
                for (int i = 0; i < length / (pattern == 2 ? 31 : pattern == 3 ? 5 : 2); i++)
                {
                    int x = random.Next(length), y = random.Next(length);
                    (ints[x], ints[y]) = (ints[y], ints[x]);
                    (ulongs[x], ulongs[y]) = (ulongs[y], ulongs[x]);
                    (floats[x], floats[y]) = (floats[y], floats[x]);
                }
            var expectedInt = ints.OrderBy(x => x).ToArray();
            var expectedUlong = ulongs.OrderBy(x => x).ToArray();
            var floatBits = floats.Select(BitConverter.SingleToInt32Bits).OrderBy(x => x).ToArray();
            Sortz.Sort(ints.AsSpan()); Sortz.Sort(ulongs.AsSpan()); Sortz.Sort(floats.AsSpan());
            Assert.Equal(expectedInt, ints);
            Assert.Equal(expectedUlong, ulongs);
            Assert.Equal(floatBits, floats.Select(BitConverter.SingleToInt32Bits).OrderBy(x => x).ToArray());
            for (int i = 1; i < length; i++) Assert.True(floats[i - 1].CompareTo(floats[i]) <= 0);
        }
    }
}
