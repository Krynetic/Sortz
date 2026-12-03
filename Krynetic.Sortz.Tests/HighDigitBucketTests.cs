using System.Numerics;
using System.Runtime.InteropServices;
using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class HighDigitBucketTests
{
    [Theory]
    [InlineData(129, false)]
    [InlineData(1025, false)]
    [InlineData(1025, true)]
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

    [Fact]
    public void PairedSlotsMergeOverflowBetweenBothKeysAndAcrossAdjacentSlots()
    {
        const int length = 10000;
        var random = new Random(560);
        int[] values = Enumerable.Range(0, length).Select(i =>
        {
            int digit = ((i / 5) * 29) & 0xffff;
            return (digit << 16) | random.Next(65536);
        }).ToArray();
        // Keep the overflow sparse enough to exercise both the paired slots
        // and the sorted spill in the same pass.
        for (int i = 0; i < 9500; i++)
            values[i] = unchecked((int)((uint)(i * 3) << 16)) | random.Next(65536);
        random.Shuffle(values);
        int[] expected = (int[])values.Clone();
        Array.Sort(expected);

        Sortz.Sort(values.AsSpan());

        Assert.Equal(expected, values);
    }

    [Fact]
    public void SortsDescendingWideKeysWithAnInversionAfterTheFirstBlocks()
    {
        CheckDescendingWide<Int128>();
        CheckDescendingWide<UInt128>();
    }

    [Fact]
    public void DescendingVectorScanRestoresReversedEndsOnLateDisorder()
    {
        VerifyLateDisorder<ushort>();
        VerifyLateDisorder<int>();
        VerifyLateDisorder<long>();
        VerifyLateDisorder<float>();
        VerifyLateDisorder<double>();

        static void VerifyLateDisorder<T>() where T : INumber<T>
        {
            foreach (int length in new[] { 1024, 1025 })
            {
                T[] values = Enumerable.Range(0, length).Select(i => T.CreateChecked(length - i)).ToArray();
                (values[401], values[590]) = (values[590], values[401]);
                T[] expected = (T[])values.Clone();
                Array.Sort(expected);

                Sortz.Sort(values.AsSpan());

                Assert.Equal(expected, values);
            }
        }
    }

    private static void CheckDescendingWide<T>() where T : unmanaged, IBinaryInteger<T>
    {
        var values = new T[131];
        values[0] = values[^1] = T.One;
        Span<T> input = values.AsSpan(1, 129);
        for (int i = 0; i < input.Length; i++)
            input[i] = T.CreateTruncating(input.Length - i);

        (input[37], input[89]) = (input[89], input[37]);
        Sortz.Sort(input);
        for (int i = 0; i < input.Length; i++)
            Assert.Equal(T.CreateTruncating(i + 1), input[i]);
        Assert.Equal(T.One, values[0]);
        Assert.Equal(T.One, values[^1]);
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
