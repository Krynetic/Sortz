using Xunit;

namespace Krynetic.Sortz.Tests;

public sealed class CompetitivePathTests
{
    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(513)]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    public void DoubleProjectionPreservesOrderingAndEveryBit(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 8; pattern++)
        {
            double[] values = new double[length + 2];
            values[0] = 123456789;
            values[^1] = -123456789;
            Span<double> slice = values.AsSpan(1, length);
            for (int i = 0; i < length; i++)
            {
                long raw = random.NextInt64(long.MinValue, long.MaxValue);
                slice[i] = pattern switch
                {
                    0 => BitConverter.Int64BitsToDouble(raw),
                    1 => BitConverter.Int64BitsToDouble(0x3ff0000000000000L | (raw & 0xfffff)),
                    2 => BitConverter.Int64BitsToDouble(unchecked((long)0xbff0000000000000UL) | (raw & 0xfffff)),
                    3 => (random.NextDouble() - .5) * 2_000_000,
                    4 => i % 4 == 0 ? BitConverter.Int64BitsToDouble(long.MinValue) :
                         i % 4 == 1 ? 0d : i % 4 == 2 ? double.PositiveInfinity : double.NegativeInfinity,
                    5 => i % 5 == 0 ? BitConverter.Int64BitsToDouble(0x7ff0000000000001L + i) :
                         (random.NextDouble() - .5) * 100,
                    6 => BitConverter.Int64BitsToDouble((raw & long.MinValue) | (raw & 0xfffff)),
                    _ => i % 7 == 0 ? 1d : random.NextDouble()
                };
            }

            if (pattern == 3 || pattern == 5)
            {
                slice.Sort();
                for (int i = 0; i < length; i += 31)
                {
                    int j = random.Next(length);
                    (slice[i], slice[j]) = (slice[j], slice[i]);
                }
            }

            double[] expected = slice.ToArray();
            long[] originalBits = expected.Select(BitConverter.DoubleToInt64Bits).OrderBy(x => x).ToArray();
            Array.Sort(expected);
            Sortz.Sort(slice);
            Assert.Equal(expected, slice.ToArray());
            Assert.Equal(originalBits, slice.ToArray().Select(BitConverter.DoubleToInt64Bits).OrderBy(x => x).ToArray());
            Assert.Equal(123456789d, values[0]);
            Assert.Equal(-123456789d, values[^1]);
        }
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(1024)]
    [InlineData(10000)]
    public void OrdinalPrefixChecksEveryAdjacentPair(int length)
    {
        var random = new Random(length);
        string?[] special = [null, "", "\0", "\0\0\0", "\0\0\0\0", "abc", "abc\0", "abc\0x",
            "abcd", "abcdx", "abcdy", "\u00ffabc", "\u0100abc", "a\u0100bc", "a\u00ffbc",
            "\ud800abc", "\udfffabc", "😀abc", "\uffffabc"];
        for (int pattern = 0; pattern < 5; pattern++)
        {
            string?[] expected = Enumerable.Range(0, length).Select(i => pattern == 0 || pattern == 1
                ? special[random.Next(special.Length)]
                : pattern == 2
                    ? new string('a', 4) + (char)random.Next(65536)
                    : string.Create(8, random, static (s, r) =>
                    {
                        for (int j = 0; j < s.Length; j++) s[j] = (char)('a' + r.Next(26));
                    })).ToArray();
            Array.Sort(expected, StringComparer.Ordinal);
            string?[] actual = new string?[length + 2];
            actual[0] = "left sentinel";
            actual[^1] = "right sentinel";
            expected.CopyTo(actual, 1);
            Span<string?> slice = actual.AsSpan(1, length);

            // Ordered, late inversion, full-prefix collisions, alphabet
            // compression and reverse-ordered paths.
            if (pattern == 1 || pattern == 3)
                (slice[length - 2], slice[length - 1]) = (slice[length - 1], slice[length - 2]);
            if (pattern == 4) slice.Reverse();

            Sortz.Sort(slice, StringComparer.Ordinal);
            Assert.Equal(expected, slice.ToArray());
            Assert.Equal("left sentinel", actual[0]);
            Assert.Equal("right sentinel", actual[^1]);
        }
    }

    [Fact]
    public void LongOrdinalScanHandlesLateNonLatin1AndEqualPrefixes()
    {
        string[] expected = Enumerable.Range(0, 10000).Select(i => $"prefix-{i / 10:D4}{i % 10:D2}").ToArray();
        expected[^1] = "\u0100long-enough";
        Array.Sort(expected, StringComparer.Ordinal);
        string[] actual = (string[])expected.Clone();
        (actual[^1], actual[^2]) = (actual[^2], actual[^1]);

        Sortz.Sort(actual.AsSpan(), StringComparer.Ordinal);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(79)]
    [InlineData(80)]
    [InlineData(95)]
    [InlineData(127)]
    [InlineData(128)]
    public void SparseProjectedRepairHandlesAllMaskBoundaries(int length)
    {
        var random = new Random(length * 19);
        for (int trial = 0; trial < 80; trial++)
        {
            double[] expected = Enumerable.Range(0, length).Select(i => (double)(i - length / 2)).ToArray();
            double[] doubles = (double[])expected.Clone();
            string[] strings = Enumerable.Range(0, length).Select(i => string.Create(8, i, static (s, n) =>
            {
                s.Fill('a');
                for (int j = 3; j >= 0; j--) { s[j] = (char)('a' + n % 26); n /= 26; }
            })).ToArray();
            string[] expectedStrings = (string[])strings.Clone();
            for (int swap = 0; swap < trial % 18 + 1; swap++)
            {
                int a = random.Next(length), b = random.Next(length);
                (doubles[a], doubles[b]) = (doubles[b], doubles[a]);
                (strings[a], strings[b]) = (strings[b], strings[a]);
            }
            if (trial % 4 == 0)
            {
                (doubles[0], doubles[^1]) = (doubles[^1], doubles[0]);
                (strings[0], strings[^1]) = (strings[^1], strings[0]);
            }
            Sortz.Sort(doubles.AsSpan());
            Sortz.Sort(strings.AsSpan(), StringComparer.Ordinal);
            Assert.Equal(expected, doubles);
            Assert.Equal(expectedStrings, strings);
        }
    }

    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(255)]
    [InlineData(512)]
    [InlineData(1024)]
    [InlineData(1025)]
    public void AlignedOrdinalProjectionAndLateFallbackPreserveExactReferences(int length)
    {
        var random = new Random(length * 37);
        foreach (int start in new[] { 0, 64, 96, 0x400, 0xd800, 0xffc0 })
        {
            foreach (bool lateFallback in new[] { false, true })
            {
                string[] actual = Enumerable.Range(0, length).Select(i =>
                    string.Create(8, (start, random), static (span, state) =>
                    {
                        for (int j = 0; j < span.Length; j++)
                            span[j] = (char)(state.start + state.random.Next(32));
                    })).ToArray();
                if (lateFallback) actual[^1] = "\uffff\0\u0100\udfff";
                string[] expected = (string[])actual.Clone();
                Array.Sort(expected, StringComparer.Ordinal);
                Sortz.Sort(actual.AsSpan(), StringComparer.Ordinal);
                Assert.Equal(expected, actual);
                // Even identical strings are distinct reference objects.
                foreach (string value in expected)
                    Assert.True(actual.Any(x => ReferenceEquals(x, value)));
            }
        }
    }

    [Fact]
    public void Sparse128ChecksEveryAdjacentBoundary()
    {
        double[] expected = Enumerable.Range(0, 128).Select(i => (double)(i - 64)).ToArray();
        string[] expectedStrings = Enumerable.Range(0, 128)
            .Select(i => string.Create(8, i, static (s, n) =>
            {
                s.Fill('a');
                for (int j = 3; j >= 0; j--) { s[j] = (char)('a' + n % 26); n /= 26; }
            })).ToArray();

        for (int i = 0; i < 127; i++)
        {
            double[] doubles = (double[])expected.Clone();
            string[] strings = (string[])expectedStrings.Clone();
            (doubles[i], doubles[i + 1]) = (doubles[i + 1], doubles[i]);
            (strings[i], strings[i + 1]) = (strings[i + 1], strings[i]);
            Sortz.Sort(doubles.AsSpan());
            Sortz.Sort(strings.AsSpan(), StringComparer.Ordinal);
            Assert.Equal(expected, doubles);
            Assert.Equal(expectedStrings, strings);
        }
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(1024)]
    public void DescendingOrdinalChecksCollisionsAndLateInversions(int length)
    {
        var random = new Random(length * 53);
        foreach (bool lateInversion in new[] { false, true })
        {
            string?[] values = Enumerable.Range(0, length).Select(i => (i % 17) switch
            {
                0 => null,
                1 => "",
                2 => "abcd",
                3 => "abcd\0",
                _ => "abcd" + (char)random.Next(65536)
            }).ToArray();
            Array.Sort(values, StringComparer.Ordinal);
            string?[] expected = (string?[])values.Clone();
            Array.Reverse(values);
            if (lateInversion) (values[^4], values[^5]) = (values[^5], values[^4]);
            Sortz.Sort(values.AsSpan(), StringComparer.Ordinal);
            Assert.Equal(expected, values);
        }
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("sv-SE")]
    [InlineData("tr-TR")]
    [InlineData("de-DE")]
    public void CultureOrderedFastPathPreservesDefaultComparerSemantics(string culture)
    {
        var originalCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture =
                System.Globalization.CultureInfo.GetCultureInfo(culture);
            string?[] alphabet = [null, "", "a", "A", "å", "ä", "ö", "z", "İ", "ı", "I",
                "i", "ß", "ss", "é", "e\u0301", "a\0", "a-", "a!", "😀", "œ"];
            var random = new Random(733);
            foreach (int length in new[] { 63, 64, 128, 1024, 2048 })
            {
                string?[] expected = Enumerable.Range(0, length)
                    .Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray();
                Array.Sort(expected, Comparer<string?>.Default);
                for (int pattern = 0; pattern < 3; pattern++)
                {
                    string?[] values = (string?[])expected.Clone();
                    if (pattern == 1) Array.Reverse(values);
                    if (pattern == 2)
                        for (int i = 0; i < length; i += 31)
                        {
                            int j = random.Next(length);
                            (values[i], values[j]) = (values[j], values[i]);
                        }
                    Sortz.Sort(values.AsSpan());
                    for (int i = 0; i < length; i++)
                        Assert.Equal(0, Comparer<string?>.Default.Compare(expected[i], values[i]));
                    // Collation can consider distinct strings equal; also verify the
                    // full ordinal multiset independently of the output order.
                    Array.Sort(values, StringComparer.Ordinal);
                    var ordinal = (string?[])expected.Clone();
                    Array.Sort(ordinal, StringComparer.Ordinal);
                    Assert.Equal(ordinal, values);
                }
            }
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = originalCulture; }
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(95)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    public void SparsePrimitiveRepairsPreserveExactOrdering(int length)
    {
        var random = new Random(length * 47);
        int[] ints = Enumerable.Range(0, length).Select(_ => random.Next(int.MinValue, int.MaxValue)).ToArray();
        long[] longs = Enumerable.Range(0, length).Select(_ => random.NextInt64(long.MinValue, long.MaxValue)).ToArray();
        UInt128[] wide = Enumerable.Range(0, length)
            .Select(_ => ((UInt128)(ulong)random.NextInt64(long.MinValue, long.MaxValue) << 64)
                | (ulong)random.NextInt64(long.MinValue, long.MaxValue)).ToArray();
        CheckSparsePrimitive(ints, random);
        CheckSparsePrimitive(ints.Select(x => unchecked((uint)x)).ToArray(), random);
        CheckSparsePrimitive(longs, random);
        CheckSparsePrimitive(longs.Select(x => unchecked((ulong)x)).ToArray(), random);
        CheckSparsePrimitive(wide, random);
        CheckSparsePrimitive(wide.Select(x => unchecked((Int128)x)).ToArray(), random);
        CheckSparsePrimitive(ints.Select(x => (decimal)x / 1000m).ToArray(), random);
        CheckSparsePrimitive(ints.Select(x => BitConverter.Int32BitsToSingle(x)).ToArray(), random);
        CheckSparsePrimitive(Enumerable.Range(0, length).Select(i => (UInt128)(i % 7)).ToArray(), random);
    }

    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    public void MediumIntegerRepairHandlesSparseDenseAndDuplicateInputs(int length)
    {
        var random = new Random(length * 79);
        int[] ints = Enumerable.Range(0, length).Select(_ => random.Next()).ToArray();
        long[] longs = Enumerable.Range(0, length).Select(_ => random.NextInt64(long.MinValue, long.MaxValue)).ToArray();
        CheckSparsePrimitive(ints, random);
        CheckSparsePrimitive(ints.Select(x => unchecked((uint)(x * 3))).ToArray(), random);
        CheckSparsePrimitive(longs, random);
        CheckSparsePrimitive(longs.Select(x => unchecked((ulong)x)).ToArray(), random);
        CheckSparsePrimitive(ints.Select(x => x % 13).ToArray(), random);
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(10001)]
    public void CompactedFloatingDisorderPreservesNaNPayloadsAndAdjacentOutliers(int length)
    {
        double[] input = Enumerable.Range(0, length).Select(i => (double)(i - length / 2)).ToArray();
        input[0] = BitConverter.UInt64BitsToDouble(0x7ff8_0000_0000_0042);
        input[1] = BitConverter.UInt64BitsToDouble(0xfff8_0000_0000_0095);
        input[2] = double.NegativeInfinity;
        input[length / 2] = -0.0;
        input[length / 2 + 1] = +0.0;
        (input[0], input[65]) = (input[65], input[0]);
        (input[1], input[66]) = (input[66], input[1]);
        (input[131], input[^2]) = (input[^2], input[131]);
        (input[132], input[^3]) = (input[^3], input[132]);
        double[] expected = (double[])input.Clone();
        Array.Sort(expected);

        Sortz.Sort(input.AsSpan());

        Assert.Equal(expected, input);
        Assert.Equal(expected.Select(BitConverter.DoubleToUInt64Bits).Order(),
            input.Select(BitConverter.DoubleToUInt64Bits).Order());
    }

    private static void CheckSparsePrimitive<T>(T[] expected, Random random)
    {
        Array.Sort(expected);
        for (int trial = 0; trial < 32; trial++)
        {
            var values = (T[])expected.Clone();
            int swaps = trial % 16 + 1;
            for (int i = 0; i < swaps; i++)
            {
                int a = random.Next(values.Length), b = random.Next(values.Length);
                (values[a], values[b]) = (values[b], values[a]);
            }
            if (trial % 4 == 0)
                (values[0], values[^1]) = (values[^1], values[0]);
            Sortz.Sort(values.AsSpan());
            Assert.Equal(expected, values);
        }
    }

    private sealed record ComparableItem(int Key, int Id) : IComparable<ComparableItem>
    {
        public int CompareTo(ComparableItem? other) => other is null ? 1 : Key.CompareTo(other.Key);
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(1024)]
    [InlineData(10000)]
    public void SparseReferenceRepairPreservesReferencesAndOrdering(int length)
    {
        var random = new Random(length * 73);
        for (int trial = 0; trial < 48; trial++)
        {
            ComparableItem?[] expected = Enumerable.Range(0, length)
                .Select(i => i % 23 == 0 ? null : new ComparableItem(i / 3, i)).ToArray();
            Array.Sort(expected);
            var actual = (ComparableItem?[])expected.Clone();
            for (int i = 0; i < trial % 24 + 1; i++)
            {
                int a = random.Next(length), b = random.Next(length);
                (actual[a], actual[b]) = (actual[b], actual[a]);
            }
            Sortz.Sort(actual.AsSpan());
            for (int i = 0; i < length; i++)
                Assert.Equal(0, Comparer<ComparableItem?>.Default.Compare(expected[i], actual[i]));
            Assert.Equal(expected.Select(x => x?.Id).OrderBy(x => x),
                actual.Select(x => x?.Id).OrderBy(x => x));
        }
    }

    [Theory]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(256)]
    public void DoubleCustomComparerStillBypassesProjection(int length)
    {
        double[] actual = Enumerable.Range(0, length).Select(i => (double)(i % 11 - i)).ToArray();
        double[] expected = (double[])actual.Clone();
        var comparer = Comparer<double>.Create(static (a, b) => b.CompareTo(a));
        Array.Sort(expected, comparer);
        Sortz.Sort(actual.AsSpan(), comparer);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(128)]
    [InlineData(256)]
    [InlineData(1024)]
    [InlineData(2048)]
    [InlineData(10000)]
    public void ComparablePartitionPreservesDuplicateKeysNullsAndIdentity(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 5; pattern++)
        {
            ComparableItem?[] actual = Enumerable.Range(0, length).Select(i =>
                pattern == 4 && i % 17 == 0 ? null : new ComparableItem(pattern switch
                {
                    0 => random.Next(),
                    1 => random.Next(4),
                    2 => i <= length / 2 ? i : length - i,
                    3 => i,
                    _ => random.Next(32)
                }, i)).ToArray();
            if (pattern == 3)
                for (int i = 0; i < length / 31; i++)
                {
                    int a = random.Next(length), b = random.Next(length);
                    (actual[a], actual[b]) = (actual[b], actual[a]);
                }
            var expected = (ComparableItem?[])actual.Clone();
            Array.Sort(expected);
            Sortz.Sort(actual.AsSpan());
            for (int i = 0; i < length; i++)
                Assert.Equal(0, Comparer<ComparableItem?>.Default.Compare(expected[i], actual[i]));
            Assert.Equal(expected.Select(x => x?.Id).OrderBy(x => x),
                actual.Select(x => x?.Id).OrderBy(x => x));
        }
    }

    [Theory]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(1024)]
    [InlineData(2048)]
    [InlineData(2049)]
    public void MediumUnsignedBucketsHandleSkewAndFullWidthKeys(int length)
    {
        var random = new Random(length);
        for (int pattern = 0; pattern < 4; pattern++)
        {
            ulong[] actual = new ulong[length];
            random.NextBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(actual.AsSpan()));
            for (int i = 0; i < length; i++)
                actual[i] = pattern switch
                {
                    1 => actual[i] & 1023,
                    2 => (actual[i] & 0x0000FFFFFFFFFFFFUL) | 0xFE00000000000000UL,
                    3 => i % 2 == 0 ? ulong.MaxValue : actual[i],
                    _ => actual[i]
                };
            var expected = (ulong[])actual.Clone();
            Array.Sort(expected);
            Sortz.Sort(actual.AsSpan());
            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(1024)]
    public void SparseDecimalsPreserveOriginalEncodings(int length)
    {
        var random = new Random(length);
        decimal[] actual = Enumerable.Range(0, length)
            .Select(i => new decimal(random.Next(), random.Next(), random.Next(),
                (i & 1) != 0, (byte)random.Next(29))).ToArray();
        Array.Sort(actual);
        for (int i = 0; i < length / 31; i++)
        {
            int a = random.Next(length), b = random.Next(length);
            (actual[a], actual[b]) = (actual[b], actual[a]);
        }
        var expected = (decimal[])actual.Clone();
        Array.Sort(expected);
        string[] encodings = actual.Select(x => string.Join(",", decimal.GetBits(x))).OrderBy(x => x).ToArray();
        Sortz.Sort(actual.AsSpan());
        Assert.Equal(expected, actual);
        Assert.Equal(encodings, actual.Select(x => string.Join(",", decimal.GetBits(x))).OrderBy(x => x).ToArray());
    }

    [Fact]
    public void ByteEndpointRepairPreservesAllValuesAndSliceBoundaries()
    {
        var random = new Random(2811);
        for (int trial = 0; trial < 256; trial++)
        {
            byte[] actual = new byte[130];
            random.NextBytes(actual);
            actual[0] = 241;
            actual[^1] = 19;
            Span<byte> slice = actual.AsSpan(1, 128);
            if (trial % 3 != 0)
            {
                slice.Sort();
                (slice[63], slice[64]) = (slice[64], slice[63]);
                for (int j = 0; j < trial % 24; j++)
                {
                    int a = random.Next(128), b = random.Next(128);
                    (slice[a], slice[b]) = (slice[b], slice[a]);
                }
            }
            byte[] expected = slice.ToArray();
            Array.Sort(expected);
            Sortz.Sort(slice);
            Assert.Equal(expected, slice.ToArray());
            Assert.Equal((byte)241, actual[0]);
            Assert.Equal((byte)19, actual[^1]);
        }
    }

    [Theory]
    [InlineData(4095)]
    [InlineData(4096)]
    [InlineData(4097)]
    [InlineData(10000)]
    [InlineData(32768)]
    public void SingleEndpointRepairPreservesEveryBitPattern(int count)
    {
        var random = new Random(count);
        float[] actual = new float[count];
        for (int trial = 0; trial < 5; trial++)
        {
            for (int i = 0; i < count; i++)
                actual[i] = BitConverter.Int32BitsToSingle((int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1));
            actual[0] = BitConverter.Int32BitsToSingle(unchecked((int)0xFFC00001));
            actual[1] = BitConverter.Int32BitsToSingle(0x7FC00001);
            actual[2] = 0f;
            actual[3] = -0f;
            if (trial != 0)
            {
                Array.Sort(actual);
                for (int i = 0; i < count / (trial == 4 ? 8 : 31); i++)
                {
                    int a = random.Next(count), b = random.Next(count);
                    (actual[a], actual[b]) = (actual[b], actual[a]);
                }
            }
            var expectedBits = actual.Select(BitConverter.SingleToInt32Bits).Order().ToArray();
            Sortz.Sort(actual.AsSpan());
            for (int i = 1; i < count; i++)
                Assert.True(actual[i - 1].CompareTo(actual[i]) <= 0);
            Assert.Equal(expectedBits, actual.Select(BitConverter.SingleToInt32Bits).Order().ToArray());
        }
    }

    [Theory]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(1024)]
    [InlineData(2048)]
    [InlineData(2049)]
    public void WideBucketsPreserveFullWidthKeysAndSignedOrder(int count)
    {
        var random = new Random(count);
        var unsigned = new UInt128[count];
        for (int trial = 0; trial < 4; trial++)
        {
            random.NextBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(unsigned.AsSpan()));
            if (trial == 1)
                for (int i = 0; i < count; i++)
                    unsigned[i] = (unsigned[i] & ulong.MaxValue) | ((UInt128)0xABCDEFUL << 64);
            if (trial == 2)
                for (int i = 0; i < count; i++)
                    unsigned[i] = i % 3 == 0 ? UInt128.MaxValue : UInt128.Zero;
            unsigned[0] = UInt128.Zero;
            unsigned[1] = UInt128.MaxValue;
            unsigned[2] = UInt128.One << 127;
            var signed = unsigned.Select(x => unchecked((Int128)x)).ToArray();
            if (trial == 3)
            {
                Array.Sort(unsigned);
                Array.Sort(signed);
                for (int i = 0; i < count / 31; i++)
                {
                    int x = random.Next(count), y = random.Next(count);
                    (unsigned[x], unsigned[y]) = (unsigned[y], unsigned[x]);
                    (signed[x], signed[y]) = (signed[y], signed[x]);
                }
            }
            var expectedUnsigned = unsigned.ToArray();
            var expectedSigned = signed.ToArray();
            Array.Sort(expectedUnsigned);
            Array.Sort(expectedSigned);
            Sortz.Sort(unsigned.AsSpan());
            Sortz.Sort(signed.AsSpan());
            Assert.Equal(expectedUnsigned, unsigned);
            Assert.Equal(expectedSigned, signed);
        }
    }

    [Fact]
    public void DenseDoubleNetworkPreservesFullPrecisionAndPayloads()
    {
        var random = new Random(743);
        var values = new double[128];
        for (int trial = 0; trial < 64; trial++)
        {
            for (int i = 0; i < values.Length; i++)
            {
                long bits = random.NextInt64();
                if ((i & 1) != 0) bits |= long.MinValue;
                if (trial % 4 == 1) bits = (bits & 0xFFFFFL) | 0x3FF0000000000000L;
                values[i] = BitConverter.Int64BitsToDouble(bits);
                if (trial % 4 != 2 && double.IsNaN(values[i]))
                    values[i] = i;
            }
            values[0] = double.NegativeInfinity;
            values[1] = double.PositiveInfinity;
            values[2] = -0d;
            values[3] = 0d;
            if (trial % 4 == 2)
            {
                values[126] = BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000123UL));
                values[127] = BitConverter.Int64BitsToDouble(0x7FF8000000000456L);
            }
            if (trial % 4 == 3)
            {
                Array.Sort(values);
                (values[17], values[110]) = (values[110], values[17]);
            }
            var expectedBits = values.Select(BitConverter.DoubleToInt64Bits).Order().ToArray();
            Sortz.Sort(values.AsSpan());
            for (int i = 1; i < values.Length; i++)
                Assert.True(values[i - 1].CompareTo(values[i]) <= 0);
            Assert.Equal(expectedBits, values.Select(BitConverter.DoubleToInt64Bits).Order().ToArray());
        }
    }
}
