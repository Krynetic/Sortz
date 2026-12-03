using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Span<TTo> Reinterpret<TFrom, TTo>(Span<TFrom> values) =>
        MemoryMarshal.CreateSpan(ref Unsafe.As<TFrom, TTo>(ref MemoryMarshal.GetReference(values)), values.Length);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TrySortPrimitive<T>(Span<T> values)
    {
        if (typeof(T) == typeof(bool)) { SortBoolean(Reinterpret<T, bool>(values)); return true; }
        if (typeof(T) == typeof(byte)) { SortByte(Reinterpret<T, byte>(values)); return true; }
        if (typeof(T) == typeof(sbyte)) { SortSByte(Reinterpret<T, sbyte>(values)); return true; }
        if (typeof(T) == typeof(char)) { SortChar(Reinterpret<T, char>(values)); return true; }
        if (typeof(T) == typeof(ushort)) { SortUInt16(Reinterpret<T, ushort>(values)); return true; }
        if (typeof(T) == typeof(short)) { SortInt16(Reinterpret<T, short>(values)); return true; }
        if (typeof(T) == typeof(uint)) { SortUInt32(Reinterpret<T, uint>(values)); return true; }
        if (typeof(T) == typeof(long)) { SortInt64(Reinterpret<T, long>(values)); return true; }
        if (typeof(T) == typeof(ulong)) { SortUnsigned64(Reinterpret<T, ulong>(values)); return true; }
        if (typeof(T) == typeof(nint)) { SortNativeInt(Reinterpret<T, nint>(values)); return true; }
        if (typeof(T) == typeof(nuint)) { SortNativeUInt(Reinterpret<T, nuint>(values)); return true; }
        if (typeof(T) == typeof(float)) { SortSingle(Reinterpret<T, float>(values)); return true; }
        if (typeof(T) == typeof(Half)) { SortHalf(Reinterpret<T, Half>(values)); return true; }
        if (typeof(T) == typeof(Int128)) { SortInt128(Reinterpret<T, Int128>(values)); return true; }
        if (typeof(T) == typeof(UInt128)) { SortUnsigned128(Reinterpret<T, UInt128>(values)); return true; }
        if (typeof(T) == typeof(decimal)) { SortDecimal(Reinterpret<T, decimal>(values)); return true; }
        return false;
    }

    private static void SortBoolean(Span<bool> values)
    {
        Span<byte> bytes = MemoryMarshal.AsBytes(values);
        int count = 0, i = 0;
        ref byte data = ref MemoryMarshal.GetReference(bytes);
        if (bytes.Length == 128 && Vector512.IsHardwareAccelerated)
        {
            SortBoolean128(ref data);
            return;
        }
        if (Vector512.IsHardwareAccelerated)
        {
            // Four independent masks hide compare/popcount latency.
            int c1 = 0, c2 = 0, c3 = 0;
            for (; i <= bytes.Length - 256; i += 256)
            {
                count += BitOperations.PopCount(Vector512.ExtractMostSignificantBits(
                    Vector512.Equals(Vector512.LoadUnsafe(ref data, (nuint)i), Vector512<byte>.Zero)));
                c1 += BitOperations.PopCount(Vector512.ExtractMostSignificantBits(
                    Vector512.Equals(Vector512.LoadUnsafe(ref data, (nuint)(i + 64)), Vector512<byte>.Zero)));
                c2 += BitOperations.PopCount(Vector512.ExtractMostSignificantBits(
                    Vector512.Equals(Vector512.LoadUnsafe(ref data, (nuint)(i + 128)), Vector512<byte>.Zero)));
                c3 += BitOperations.PopCount(Vector512.ExtractMostSignificantBits(
                    Vector512.Equals(Vector512.LoadUnsafe(ref data, (nuint)(i + 192)), Vector512<byte>.Zero)));
            }
            count += c1 + c2 + c3;
            for (; i <= bytes.Length - 64; i += 64)
                count += BitOperations.PopCount(Vector512.ExtractMostSignificantBits(
                    Vector512.Equals(Vector512.LoadUnsafe(ref data, (nuint)i), Vector512<byte>.Zero)));
        }
        else if (Vector256.IsHardwareAccelerated)
        {
            for (; i <= bytes.Length - 32; i += 32)
                count += BitOperations.PopCount(Vector256.ExtractMostSignificantBits(
                    Vector256.Equals(Vector256.LoadUnsafe(ref data, (nuint)i), Vector256<byte>.Zero)));
        }
        else if (Vector128.IsHardwareAccelerated)
        {
            for (; i <= bytes.Length - 16; i += 16)
                count += BitOperations.PopCount(Vector128.ExtractMostSignificantBits(
                    Vector128.Equals(Vector128.LoadUnsafe(ref data, (nuint)i), Vector128<byte>.Zero)));
        }
        for (; i < bytes.Length; i++)
            count += Unsafe.Add(ref data, i) == 0 ? 1 : 0;
        values[..count].Clear();
        values[count..].Fill(true);
    }

    private static void SortByte(Span<byte> values)
    {
        if (TryOrderedNumeric(values)) return;
        if (values.Length == 128 && Avx512BW.IsSupported && TryRepairByte128(values)) return;
        SortByteCore(values, 0);
    }
    private static void SortSByte(Span<sbyte> values)
    {
        if (!TryOrderedNumeric(values)) SortByteCore(MemoryMarshal.Cast<sbyte, byte>(values), 128);
    }

    private static void SortByteCore(Span<byte> values, int sign)
    {
        if (values.Length <= 16)
        {
            for (int i = 1; i < values.Length; i++)
            {
                byte key = values[i];
                int j = i;
                while (j > 0 && (values[j - 1] ^ sign) > (key ^ sign))
                {
                    values[j] = values[j - 1];
                    j--;
                }
                values[j] = key;
            }
            return;
        }

        if (Avx512BW.IsSupported && sign == 0)
        {
            switch (values.Length)
            {
                case 32: PrimitiveSimdSort.SortByte32(values, (byte)sign); return;
                case 64: PrimitiveSimdSort.SortByte64(values, (byte)sign); return;
                case 128: PrimitiveSimdSort.SortByte128(values, (byte)sign); return;
            }
        }

        if (Avx512BW.IsSupported && values.Length <= 256)
        {
            Span<ushort> keys = stackalloc ushort[values.Length];
            int i = 0;
            ref byte source = ref MemoryMarshal.GetReference(values);
            ref ushort target = ref MemoryMarshal.GetReference(keys);
            var mask = Vector512.Create((byte)sign);
            for (; i <= values.Length - 64; i += 64)
            {
                var (lower, upper) = Vector512.Widen(Vector512.LoadUnsafe(ref source, (nuint)i) ^ mask);
                lower.StoreUnsafe(ref target, (nuint)i);
                upper.StoreUnsafe(ref target, (nuint)(i + 32));
            }
            for (; i < values.Length; i++) keys[i] = (ushort)(values[i] ^ sign);
            PrimitiveSimdSort.SortUInt16(keys);
            i = 0;
            for (; i <= values.Length - 64; i += 64)
            {
                var lower = Vector512.LoadUnsafe(ref target, (nuint)i);
                var upper = Vector512.LoadUnsafe(ref target, (nuint)(i + 32));
                (Vector512.Narrow(lower, upper) ^ mask).StoreUnsafe(ref source, (nuint)i);
            }
            for (; i < values.Length; i++) values[i] = (byte)(keys[i] ^ sign);
            return;
        }

        bool striped = values.Length >= 2048;
        Span<int> counts = stackalloc int[striped ? 1024 : 256];
        counts.Clear();
        ref int h = ref MemoryMarshal.GetReference(counts);
        ref byte data = ref MemoryMarshal.GetReference(values);
        int index = 0;
        if (striped)
        {
            for (; index <= values.Length - 8; index += 8)
            {
                ulong word = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref data, index));
                word ^= 0x0101010101010101UL * (uint)sign;
                Unsafe.Add(ref h, (byte)word)++;
                Unsafe.Add(ref h, 256 + (byte)(word >> 8))++;
                Unsafe.Add(ref h, 512 + (byte)(word >> 16))++;
                Unsafe.Add(ref h, 768 + (byte)(word >> 24))++;
                Unsafe.Add(ref h, (byte)(word >> 32))++;
                Unsafe.Add(ref h, 256 + (byte)(word >> 40))++;
                Unsafe.Add(ref h, 512 + (byte)(word >> 48))++;
                Unsafe.Add(ref h, 768 + (byte)(word >> 56))++;
            }
        }
        for (; index < values.Length; index++)
            Unsafe.Add(ref h, Unsafe.Add(ref data, index) ^ sign)++;

        int offset = 0;
        int bucket = 0;
        if (striped && PreferDirectBuckets)
        {
            for (; bucket < 256 && offset <= values.Length - 64; bucket++)
            {
                int frequency = Unsafe.Add(ref h, bucket) + Unsafe.Add(ref h, bucket + 256)
                    + Unsafe.Add(ref h, bucket + 512) + Unsafe.Add(ref h, bucket + 768);
                // Later buckets overwrite any excess bytes in the last cache line.
                byte value = (byte)(bucket ^ sign);
                if (frequency <= 64)
                    Vector512.Create(value).StoreUnsafe(ref data, (nuint)offset);
                else
                    values.Slice(offset, frequency).Fill(value);
                offset += frequency;
            }
        }

        for (int i = bucket; i < 256; i++)
        {
            int frequency = Unsafe.Add(ref h, i);
            if (striped)
                frequency += Unsafe.Add(ref h, i + 256) + Unsafe.Add(ref h, i + 512) + Unsafe.Add(ref h, i + 768);
            if (frequency == 0) continue;
            byte value = (byte)(i ^ sign);
            if (frequency <= 8 && offset <= values.Length - 8)
                // The following buckets overwrite any excess bytes; never write outside the span.
                Unsafe.WriteUnaligned(ref Unsafe.Add(ref data, offset), 0x0101010101010101UL * value);
            else
                values.Slice(offset, frequency).Fill(value);
            offset += frequency;
        }
    }

    private static void SortChar(Span<char> values) => SortUInt16(MemoryMarshal.Cast<char, ushort>(values));

    private static void SortInt16(Span<short> values)
    {
        if (TryOrderedInteger(values)) return;
        if (values.Length >= 256 && TrySparseRepair(values)) return;
        if (values.Length <= 32) { InsertionInteger(values); return; }
        var bits = MemoryMarshal.Cast<short, ushort>(values);
        if (Avx512BW.IsSupported && values.Length == 128)
        {
            PrimitiveSimdSort.SortInt16_128(bits);
            return;
        }
        XorKeys(bits, (ushort)0x8000);
        try { SortUInt16Unordered(bits); }
        finally { XorKeys(bits, (ushort)0x8000); }
    }

    private static void SortUInt16(Span<ushort> values)
    {
        if (TryOrderedInteger(values)) return;
        if (values.Length >= 256 && TrySparseRepair(values)) return;
        SortUInt16Unordered(values);
    }

    private static void SortUInt16Unordered(Span<ushort> values)
    {
        int length = values.Length;
        if (length <= 32) { InsertionInteger(values); return; }
        if (Avx512BW.IsSupported && length <= 1024)
        {
            PrimitiveSimdSort.SortUInt16(values);
            return;
        }
        if (Vector512.IsHardwareAccelerated && length <= 1024)
        {
            Span<int> widened = stackalloc int[length];
            for (int i = 0; i < length; i++) widened[i] = values[i];
            SimdSort.SortInt32(widened);
            for (int i = 0; i < length; i++) values[i] = (ushort)widened[i];
            return;
        }

        if (Avx512BW.IsSupported && length is >= 8192 and <= 16384)
        {
            // Uniform low bytes can be emitted directly by the two-digit sorter.
            var lowBytes = Vector512.LoadUnsafe(ref MemoryMarshal.GetReference(values))
                & Vector512.Create((ushort)0xff);
            if (!Vector512.EqualsAll(lowBytes, Vector512.Create((ushort)(values[0] & 0xff))))
            {
                SortUInt16Histogram(values);
                return;
            }
        }

        Span<int> counts = stackalloc int[512];
        counts.Clear();
        ref int h = ref MemoryMarshal.GetReference(counts);
        foreach (ushort value in values)
        {
            Unsafe.Add(ref h, (byte)value)++;
            Unsafe.Add(ref h, 256 + (value >> 8))++;
        }
        ushort first = values[0];
        bool lowUniform = counts[(byte)first] == length;
        bool highUniform = counts[256 + (first >> 8)] == length;
        if (lowUniform || highUniform)
        {
            if (lowUniform && highUniform) return;
            int offset = 0;
            for (int b = 0; b < 256; b++)
            {
                int frequency = counts[(lowUniform ? 256 : 0) + b];
                if (frequency == 0) continue;
                ushort value = lowUniform ? (ushort)((b << 8) | (byte)first) : (ushort)((first & 0xff00) | b);
                values.Slice(offset, frequency).Fill(value);
                offset += frequency;
            }
            return;
        }

        PrefixPrimitive(counts[..256]);
        PrefixPrimitive(counts[256..]);
        ushort[]? rented = null;
        Span<ushort> scratch = length <= 16384 ? stackalloc ushort[length] :
            (rented = ArrayPool<ushort>.Shared.Rent(length)).AsSpan(0, length);
        try
        {
            ref ushort source = ref MemoryMarshal.GetReference(values);
            ref ushort target = ref MemoryMarshal.GetReference(scratch);
            for (int i = 0; i < length; i++)
            {
                ushort value = Unsafe.Add(ref source, i);
                Unsafe.Add(ref target, Unsafe.Add(ref h, (byte)value)++) = value;
            }
            for (int i = 0; i < length; i++)
            {
                ushort value = Unsafe.Add(ref target, i);
                Unsafe.Add(ref source, Unsafe.Add(ref h, 256 + (value >> 8))++) = value;
            }
        }
        finally { if (rented is not null) ArrayPool<ushort>.Shared.Return(rented); }
    }

    private static void SortUInt16Histogram(Span<ushort> values)
    {
        const int Size = 1 << 16;
        ushort[] rented = ArrayPool<ushort>.Shared.Rent(Size);
        try
        {
            Span<ushort> counts = rented.AsSpan(0, Size);
            counts.Clear();
            ref ushort histogram = ref MemoryMarshal.GetReference(counts);
            foreach (ushort value in values)
                Unsafe.Add(ref histogram, value)++;

            int offset = 0;
            ref ushort output = ref MemoryMarshal.GetReference(values);
#if NET10_0_OR_GREATER
            var laneKeys = Vector512.Create((ushort)0, 1, 2, 3, 4, 5, 6, 7,
                8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23,
                24, 25, 26, 27, 28, 29, 30, 31);
            var duplicateLower = Vector512.Create((ushort)0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7,
                8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13, 14, 14, 15, 15);
            var duplicateUpper = duplicateLower + Vector512.Create((ushort)16);
            var occurrence = Vector512.Create(0x0001_0000u).AsUInt16();
#endif
            for (int bucket = 0; bucket < Size; bucket += Vector512<ushort>.Count)
            {
                var frequencies = Vector512.LoadUnsafe(ref histogram, (nuint)bucket);
                uint occupied = ~(uint)Vector512.ExtractMostSignificantBits(
                    Vector512.Equals(frequencies, Vector512<ushort>.Zero));
#if NET10_0_OR_GREATER
                if (occupied == 0) continue;
                if (Avx512Vbmi2.IsSupported && offset <= values.Length - Vector512<ushort>.Count &&
                    !Vector512.GreaterThanAny(frequencies, Vector512.Create((ushort)1)))
                {
                    // Subsequent buckets replace the unused lanes of this store.
                    var keys = laneKeys + Vector512.Create((ushort)bucket);
                    var mask = ~Vector512.Equals(frequencies, Vector512<ushort>.Zero);
                    Avx512Vbmi2.Compress(Vector512<ushort>.Zero, mask, keys).StoreUnsafe(ref output, (nuint)offset);
                    offset += BitOperations.PopCount(occupied);
                    continue;
                }
                if (Avx512Vbmi2.IsSupported && offset <= values.Length - 64 &&
                    !Vector512.GreaterThanAny(frequencies, Vector512.Create((ushort)2)))
                {
                    var lo = Vector512.GreaterThan(Vector512.Shuffle(frequencies, duplicateLower), occurrence);
                    var hi = Vector512.GreaterThan(Vector512.Shuffle(frequencies, duplicateUpper), occurrence);
                    var start = Vector512.Create((ushort)bucket);
                    Avx512Vbmi2.Compress(Vector512<ushort>.Zero, lo, duplicateLower + start)
                        .StoreUnsafe(ref output, (nuint)offset);
                    offset += Vector512.CountWhereAllBitsSet(lo);
                    Avx512Vbmi2.Compress(Vector512<ushort>.Zero, hi, duplicateUpper + start)
                        .StoreUnsafe(ref output, (nuint)offset);
                    offset += Vector512.CountWhereAllBitsSet(hi);
                    continue;
                }
#endif
                while (occupied != 0)
                {
                    int key = bucket + BitOperations.TrailingZeroCount(occupied);
                    int frequency = Unsafe.Add(ref histogram, key);
                    if (frequency == 1) Unsafe.Add(ref output, offset) = (ushort)key;
                    else values.Slice(offset, frequency).Fill((ushort)key);
                    offset += frequency;
                    occupied &= occupied - 1;
                }
            }
        }
        finally { ArrayPool<ushort>.Shared.Return(rented); }
    }

    private static void SortUInt32(Span<uint> values)
    {
        if (TryOrderedInteger(values)) return;
        if (values.Length >= 128 && Vector512.IsHardwareAccelerated && TrySortFewIntegerKeys(values)) return;
        if (values.Length >= 1024 && Vector512.IsHardwareAccelerated && TryMergeBitonicIntegerRuns(values)) return;
        if (values.Length >= 256 && TrySparseRepair(values)) return;
        if (values.Length is >= 64 and <= 128 && Vector512.IsHardwareAccelerated &&
            TryRepairSmallInteger(values)) return;
        if (values.Length <= 32) { InsertionInteger(values); return; }
        if (Vector512.IsHardwareAccelerated && values.Length == 128)
        {
            SimdSort.SortUInt32_128(MemoryMarshal.Cast<uint, int>(values));
            return;
        }
        XorKeys(values, 0x80000000u);
        try { SortInt32Unordered(MemoryMarshal.Cast<uint, int>(values)); }
        finally { XorKeys(values, 0x80000000u); }
    }

    private static void SortInt64(Span<long> values)
    {
        if (TryOrderedNumeric(values)) return;
        if (values.Length >= 128 && Vector512.IsHardwareAccelerated && TrySortFewIntegerKeys(values)) return;
        if (values.Length >= 1024 && Vector512.IsHardwareAccelerated && TryMergeBitonicIntegerRuns(values)) return;
        if (values.Length >= 256 && TrySparseRepair(values)) return;
        if (values.Length is >= 64 and <= 128 && Vector512.IsHardwareAccelerated &&
            TryRepairSmallInteger(values)) return;
        if (values.Length <= 32) { InsertionInteger(values); return; }
        if (Vector512.IsHardwareAccelerated && values.Length == 128)
        {
            SimdSort.SortInt64_128(MemoryMarshal.Cast<long, ulong>(values));
            return;
        }
        if (values.Length is >= 768 and <= 2048 && PreferDirectBuckets && TrySortDirectBuckets(values))
            return;
        // High-digit distribution avoids the large register network when
        // the input is sufficiently dispersed. Skewed inputs fall back.
        if (values.Length is >= 512 and <= 2048)
        {
            var keys = MemoryMarshal.Cast<long, ulong>(values);
            XorKeys(keys, 0x8000000000000000UL);
            try
            {
                if (!TryBucketInteger(keys))
                    SortPrimitiveUInt64(keys);
            }
            finally { XorKeys(keys, 0x8000000000000000UL); }
            return;
        }
        var bits = MemoryMarshal.Cast<long, ulong>(values);
        XorKeys(bits, 0x8000000000000000UL);
        try { SortPrimitiveUInt64(bits); }
        finally { XorKeys(bits, 0x8000000000000000UL); }
    }

    private static void SortUnsigned64(Span<ulong> values)
    {
        if (TryOrderedInteger(values)) return;
        if (values.Length >= 128 && Vector512.IsHardwareAccelerated && TrySortFewIntegerKeys(values)) return;
        if (values.Length >= 1024 && Vector512.IsHardwareAccelerated && TryMergeBitonicIntegerRuns(values)) return;
        if (values.Length >= 256 && TrySparseRepair(values)) return;
        if (values.Length is >= 64 and <= 128 && Vector512.IsHardwareAccelerated &&
            TryRepairSmallInteger(values)) return;
        if (values.Length <= 32) { InsertionInteger(values); return; }
        if (values.Length is >= 768 and <= 2048 && PreferDirectBuckets && TrySortDirectBuckets(values))
            return;
        if (values.Length is >= 512 and <= 2048 && TryBucketInteger(values)) return;
        SortPrimitiveUInt64(values);
    }

    // The early scatter wins on AMD AVX-512. Xeon measurements favor the
    // existing packed projection and LSD radix paths at these sizes.
    private static readonly bool PreferHighDigitBuckets = DetectAmdAvx512();

    private static bool DetectAmdAvx512()
    {
        if (!Avx512F.IsSupported)
            return false;

        var vendor = X86Base.CpuId(0, 0);
        // CPUID returns "AuthenticAMD" in EBX, EDX, ECX order.
        return vendor.Ebx == 0x68747541 && vendor.Edx == 0x69746e65 && vendor.Ecx == 0x444d4163;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SortPrimitiveUInt64(Span<ulong> values)
    {
        if (values.Length is >= 8192 and <= 16384 && PreferDirectBuckets && TrySortDirectBuckets(values))
            return;

        if (values.Length is >= 4096 and <= 65536)
        {
            bool bucketFirst = values.Length <= 16384 && PreferHighDigitBuckets;
            if ((bucketFirst && TryBucketInteger(values)) ||
                TryProjectedCompact(values, Comparer<ulong>.Default, false) ||
                (!bucketFirst && TryBucketInteger(values)))
                return;
        }
        if (values.Length is > 65536 and <= 262144 && TryBucketInteger(values))
            return;
        SortUInt64(values);
    }

    // A single high-digit scatter, then exact local sorting into the original
    // destination. Reject dense/skewed distributions before touching the input.
    private static bool TryBucketInteger<T>(Span<T> values)
        where T : unmanaged, IBinaryInteger<T>
    {
        int length = values.Length;
        int width = Math.Clamp(BitOperations.Log2((uint)length) - 1, 9, length > 65536 ? 14 : 13);
        int buckets = 1 << width, shift = Unsafe.SizeOf<T>() * 8 - width;
        int sign = typeof(T) == typeof(int) || typeof(T) == typeof(Int128) ? buckets >> 1 : 0;
        Span<int> counts = stackalloc int[buckets];
        counts.Clear();
        ref int h = ref MemoryMarshal.GetReference(counts);
        ref T input = ref MemoryMarshal.GetReference(values);
        for (int i = 0; i < length; i++)
            if (++Unsafe.Add(ref h, (int.CreateTruncating(Unsafe.Add(ref input, i) >>> shift) ^ sign)) > 48)
                return false;

        PrefixPrimitive(counts);
        T[]? rented = null;
        Span<T> scratch = length <= 65536 / Unsafe.SizeOf<T>() ? stackalloc T[length] :
            (rented = ArrayPool<T>.Shared.Rent(length)).AsSpan(0, length);
        try
        {
            ref T output = ref MemoryMarshal.GetReference(scratch);
            for (int i = 0; i < length; i++)
            {
                T x = Unsafe.Add(ref input, i);
                Unsafe.Add(ref output, Unsafe.Add(ref h, (int.CreateTruncating(x >>> shift) ^ sign))++) = x;
            }

            int start = 0;
            for (int b = 0; b < buckets; b++)
            {
                int end = Unsafe.Add(ref h, b), size = end - start;
                if (size == 0) continue;
                ref T src = ref Unsafe.Add(ref output, start);
                ref T dst = ref Unsafe.Add(ref input, start);
                T a = src;
                if (size == 1) dst = a;
                else if (size == 2)
                {
                    T z = Unsafe.Add(ref src, 1);
                    dst = T.Min(a, z);
                    Unsafe.Add(ref dst, 1) = T.Max(a, z);
                }
                else if (size == 3)
                {
                    T z = Unsafe.Add(ref src, 1), d = Unsafe.Add(ref src, 2);
                    ExchangeInteger(ref a, ref z);
                    ExchangeInteger(ref z, ref d);
                    ExchangeInteger(ref a, ref z);
                    dst = a;
                    Unsafe.Add(ref dst, 1) = z;
                    Unsafe.Add(ref dst, 2) = d;
                }
                else if (size == 4)
                {
                    T z = Unsafe.Add(ref src, 1), d = Unsafe.Add(ref src, 2), e = Unsafe.Add(ref src, 3);
                    ExchangeInteger(ref a, ref z);
                    ExchangeInteger(ref d, ref e);
                    ExchangeInteger(ref a, ref d);
                    ExchangeInteger(ref z, ref e);
                    ExchangeInteger(ref z, ref d);
                    dst = a;
                    Unsafe.Add(ref dst, 1) = z;
                    Unsafe.Add(ref dst, 2) = d;
                    Unsafe.Add(ref dst, 3) = e;
                }
                else
                {
                    dst = a;
                    for (int i = 1; i < size; i++)
                    {
                        T x = Unsafe.Add(ref src, i);
                        int j = i;
                        while (j > 0 && Unsafe.Add(ref dst, j - 1) > x)
                        {
                            Unsafe.Add(ref dst, j) = Unsafe.Add(ref dst, j - 1);
                            j--;
                        }
                        Unsafe.Add(ref dst, j) = x;
                    }
                }
                start = end;
            }
            return true;
        }
        finally { if (rented is not null) ArrayPool<T>.Shared.Return(rented); }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ExchangeInteger<T>(ref T a, ref T b) where T : unmanaged, IBinaryInteger<T>
    {
        T x = a, y = b;
        a = T.Min(x, y);
        b = T.Max(x, y);
    }

    private static void SortNativeInt(Span<nint> values)
    {
        if (IntPtr.Size == 8) SortInt64(MemoryMarshal.Cast<nint, long>(values));
        else SortInt32(MemoryMarshal.Cast<nint, int>(values));
    }

    private static void SortNativeUInt(Span<nuint> values)
    {
        if (IntPtr.Size == 8) SortUnsigned64(MemoryMarshal.Cast<nuint, ulong>(values));
        else SortUInt32(MemoryMarshal.Cast<nuint, uint>(values));
    }

    private static void SortSingle(Span<float> values)
    {
        if (TryOrderedFloating(values)) return;
        if (values.Length >= 256 && TrySparseRepair(values)) return;
        if (values.Length <= 32) { InsertionSort(values, Comparer<float>.Default); return; }
        var bits = MemoryMarshal.Cast<float, uint>(values);
        TransformSingleKeys(bits, false);
        try { SortInt32(MemoryMarshal.Cast<uint, int>(bits)); }
        finally { TransformSingleKeys(bits, true); }
    }

    // Rotate positive NaN encodings ahead of numbers, alongside negative NaNs.
    // This is a bijection over all 2^32 bit patterns, preserving NaN payloads
    // and both signed zeros while agreeing with Single.CompareTo.
    private static void TransformSingleKeys(Span<uint> bits, bool inverse)
    {
        const uint Sign = 0x80000000u, Nan = 0x007fffffu, Rotate = 0xff000002u;
        ref uint data = ref MemoryMarshal.GetReference(bits);
        int i = 0;
        if (Vector512.IsHardwareAccelerated)
        {
            var sign = Vector512.Create(Sign);
            var nan = Vector512.Create(Nan);
            var rotate = Vector512.Create(Rotate);
            var limit = Vector512.Create(inverse ? 2 * Nan : 0xff800000u);
            for (; i <= bits.Length - 16; i += 16)
            {
                var v = Vector512.LoadUnsafe(ref data, (nuint)i);
                if (!inverse)
                {
                    v ^= ((v.AsInt32() >> 31).AsUInt32() | sign);
                    v = Vector512.ConditionalSelect(Vector512.LessThan(v, nan), v,
                        Vector512.ConditionalSelect(Vector512.GreaterThan(v, limit), v - rotate, v + nan));
                    v ^= sign;
                }
                else
                {
                    v ^= sign;
                    v = Vector512.ConditionalSelect(Vector512.LessThan(v, nan), v,
                        Vector512.ConditionalSelect(Vector512.LessThan(v, limit), v + rotate, v - nan));
                    v ^= (~(v.AsInt32() >> 31).AsUInt32() | sign);
                }
                v.StoreUnsafe(ref data, (nuint)i);
            }
        }

        for (; i < bits.Length; i++)
        {
            ref uint item = ref Unsafe.Add(ref data, i);
            uint v = item;
            if (!inverse)
            {
                v ^= (uint)((int)v >> 31) | Sign;
                v = v < Nan ? v : v > 0xff800000u ? v - Rotate : v + Nan;
                item = v ^ Sign;
            }
            else
            {
                v ^= Sign;
                v = v < Nan ? v : v < 2 * Nan ? v + Rotate : v - Nan;
                item = v ^ (~(uint)((int)v >> 31) | Sign);
            }
        }
    }

    private static bool TryOrderedHalf(Span<Half> values)
    {
        if (!Avx512BW.IsSupported || values.Length < 33)
            return TryOrdered(values, Comparer<Half>.Default);

        ref Half data = ref MemoryMarshal.GetReference(values);
        int length = values.Length;
        bool descending = data.CompareTo(Unsafe.Add(ref data, length - 1)) > 0;
        for (int i = 1; i < 5; i++)
        {
            int comparison = Unsafe.Add(ref data, i - 1).CompareTo(Unsafe.Add(ref data, i));
            if (descending ? comparison < 0 : comparison > 0) return false;
        }

        ref ushort bits = ref Unsafe.As<Half, ushort>(ref data);
        int start = 0, end = length;
        if (descending)
        {
            if (Half.IsNaN(Unsafe.Add(ref data, end - 1)))
            {
                while (end >= 32)
                {
                    uint numeric = (uint)Vector512.ExtractMostSignificantBits(
                        ~HalfNaNMask(Vector512.LoadUnsafe(ref bits, (nuint)(end - 32))));
                    if (numeric != 0)
                    {
                        end -= BitOperations.LeadingZeroCount(numeric);
                        break;
                    }
                    end -= 32;
                }
                while (end > 0 && Half.IsNaN(Unsafe.Add(ref data, end - 1))) end--;
            }
        }
        else if (Half.IsNaN(data))
        {
            while (start <= end - 32)
            {
                uint numeric = (uint)Vector512.ExtractMostSignificantBits(
                    ~HalfNaNMask(Vector512.LoadUnsafe(ref bits, (nuint)start)));
                if (numeric != 0)
                {
                    start += BitOperations.TrailingZeroCount(numeric);
                    break;
                }
                start += 32;
            }
            while (start < end && Half.IsNaN(Unsafe.Add(ref data, start))) start++;
        }

        if (start < end && (Half.IsNaN(Unsafe.Add(ref data, start)) || Half.IsNaN(Unsafe.Add(ref data, end - 1))))
            return false;

        int width = Vector512<ushort>.Count;
        int last = end - width - 1;
        if (last < start)
        {
            for (int i = start + 1; i < end; i++)
            {
                int comparison = Unsafe.Add(ref data, i - 1).CompareTo(Unsafe.Add(ref data, i));
                if (descending ? comparison < 0 : comparison > 0) return false;
            }
        }
        else
        {
            for (int offset = start; ; offset = Math.Min(offset + width, last))
            {
                var left = HalfNumericKeys(Vector512.LoadUnsafe(ref bits, (nuint)offset));
                var right = HalfNumericKeys(Vector512.LoadUnsafe(ref bits, (nuint)(offset + 1)));
                if (descending ? Vector512.LessThanAny(left, right) : Vector512.GreaterThanAny(left, right))
                    return false;
                if (offset == last) break;
            }
        }

        if (descending) values.Reverse();
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<ushort> HalfNaNMask(Vector512<ushort> bits) =>
        Vector512.GreaterThan(bits & Vector512.Create((ushort)0x7fff), Vector512.Create((ushort)0x7c00));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<ushort> HalfNumericKeys(Vector512<ushort> bits) =>
        bits ^ ((bits.AsInt16() >> 15).AsUInt16() | Vector512.Create((ushort)0x8000));

    private static void SortHalf(Span<Half> values)
    {
        if (TryOrderedHalf(values)) return;
        if (values.Length <= 32) { InsertionSort(values, Comparer<Half>.Default); return; }
        var bits = MemoryMarshal.Cast<Half, ushort>(values);
        TransformHalfKeys(bits, false);
        try { SortUInt16(bits); }
        finally { TransformHalfKeys(bits, true); }
    }

    // The same reversible rotation in the 16-bit IEEE-754 domain.
    private static void TransformHalfKeys(Span<ushort> bits, bool inverse)
    {
        const ushort Sign = 0x8000, Nan = 0x03ff, Rotate = 0xf802;
        ref ushort data = ref MemoryMarshal.GetReference(bits);
        int i = 0;
        if (Avx512BW.IsSupported)
        {
            var sign = Vector512.Create(Sign);
            var nan = Vector512.Create(Nan);
            var rotate = Vector512.Create(Rotate);
            var limit = Vector512.Create((ushort)(inverse ? 2 * Nan : 0xfc00));
            for (; i <= bits.Length - 32; i += 32)
            {
                var v = Vector512.LoadUnsafe(ref data, (nuint)i);
                if (!inverse)
                {
                    v ^= ((v.AsInt16() >> 15).AsUInt16() | sign);
                    v = Vector512.ConditionalSelect(Vector512.LessThan(v, nan), v,
                        Vector512.ConditionalSelect(Vector512.GreaterThan(v, limit), v - rotate, v + nan));
                }
                else
                {
                    v = Vector512.ConditionalSelect(Vector512.LessThan(v, nan), v,
                        Vector512.ConditionalSelect(Vector512.LessThan(v, limit), v + rotate, v - nan));
                    v ^= (~(v.AsInt16() >> 15).AsUInt16() | sign);
                }
                v.StoreUnsafe(ref data, (nuint)i);
            }
        }
        for (; i < bits.Length; i++)
        {
            ref ushort item = ref Unsafe.Add(ref data, i);
            uint v = item;
            if (!inverse)
            {
                v ^= (v & Sign) != 0 ? 0xffffu : Sign;
                v = v < Nan ? v : v > 0xfc00 ? v - Rotate : v + Nan;
            }
            else
            {
                v = v < Nan ? v : v < 2 * Nan ? v + Rotate : v - Nan;
                v ^= (v & Sign) == 0 ? 0xffffu : Sign;
            }
            item = (ushort)v;
        }
    }

    private static bool TryOrderedInteger<T>(Span<T> values) where T : unmanaged, IBinaryInteger<T>
    {
        if (values.Length < 2) return true;
        return TryOrderedNumeric(values);
    }

    private static void InsertionInteger<T>(Span<T> values) where T : unmanaged, IBinaryInteger<T>
    {
        for (int i = 1; i < values.Length; i++)
        {
            T value = values[i];
            int j = i;
            while (j > 0 && values[j - 1] > value)
            {
                values[j] = values[j - 1];
                j--;
            }
            values[j] = value;
        }
    }

    private static void XorKeys<T>(Span<T> values, T mask) where T : unmanaged, IBinaryInteger<T>
    {
        ref T data = ref MemoryMarshal.GetReference(values);
        int i = 0;
        if (Vector512.IsHardwareAccelerated && Vector512<T>.IsSupported)
        {
            var v = Vector512.Create(mask);
            int lanes = Vector512<T>.Count;
            for (; i <= values.Length - lanes; i += lanes)
                (Vector512.LoadUnsafe(ref data, (nuint)i) ^ v).StoreUnsafe(ref data, (nuint)i);
        }
        for (; i < values.Length; i++)
            Unsafe.Add(ref data, i) ^= mask;
    }

    private static void PrefixPrimitive(Span<int> histogram)
    {
        int sum = 0;
        for (int i = 0; i < histogram.Length; i++)
        {
            int count = histogram[i];
            histogram[i] = sum;
            sum += count;
        }
    }

    // Each 128-bit key occupies two 64-bit lanes: unsigned low, signed high.
    // The high comparison decides unless the high halves are equal.
    private static bool TryOrderedInt128(Span<Int128> values)
    {
        if (!Vector512.IsHardwareAccelerated || !BitConverter.IsLittleEndian || values.Length < 8)
            return TryOrderedInteger(values);

        ref Int128 data = ref MemoryMarshal.GetReference(values);
        int length = values.Length;
        bool descending = data > Unsafe.Add(ref data, length - 1);
        int i = 1;
        for (; i < 5; i++)
        {
            Int128 a = Unsafe.Add(ref data, i - 1), b = Unsafe.Add(ref data, i);
            if (descending ? a < b : a > b) return false;
        }

        if (descending)
            return TryReverseOrderedWide(values);

        ref ulong words = ref Unsafe.As<Int128, ulong>(ref data);
        if (!IsOrderedWideBlocks(ref words, ref i, length, signed: true, descending))
            return false;

        for (; i < length; i++)
        {
            Int128 a = Unsafe.Add(ref data, i - 1), b = Unsafe.Add(ref data, i);
            if (descending ? a < b : a > b) return false;
        }

        return true;
    }

    // Unsigned wide keys use unsigned comparison for both halves.
    private static bool TryOrderedUInt128(Span<UInt128> values)
    {
        if (!Vector512.IsHardwareAccelerated || !BitConverter.IsLittleEndian || values.Length < 8)
            return TryOrderedInteger(values);

        ref UInt128 data = ref MemoryMarshal.GetReference(values);
        int length = values.Length;
        bool descending = data > Unsafe.Add(ref data, length - 1);
        int i = 1;
        for (; i < 5; i++)
        {
            UInt128 a = Unsafe.Add(ref data, i - 1), b = Unsafe.Add(ref data, i);
            if (descending ? a < b : a > b) return false;
        }

        if (descending)
            return TryReverseOrderedWide(values);

        ref ulong words = ref Unsafe.As<UInt128, ulong>(ref data);
        if (!IsOrderedWideBlocks(ref words, ref i, length, signed: false, descending))
            return false;

        for (; i < length; i++)
        {
            UInt128 a = Unsafe.Add(ref data, i - 1), b = Unsafe.Add(ref data, i);
            if (descending ? a < b : a > b) return false;
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsOrderedWideBlocks(ref ulong words, ref int index, int length, bool signed, bool descending)
    {
        const ulong HighLanes = 0xaa;
        if (PreferDirectBuckets && !descending && length >= 256)
        {
            for (; index <= length - 32; index += 32)
            {
                nuint offset = (nuint)(index - 1) * 2;
                var order = StrictlyOrderedWide(ref words, offset, signed)
                    & StrictlyOrderedWide(ref words, offset + 8, signed)
                    & StrictlyOrderedWide(ref words, offset + 16, signed)
                    & StrictlyOrderedWide(ref words, offset + 24, signed)
                    & StrictlyOrderedWide(ref words, offset + 32, signed)
                    & StrictlyOrderedWide(ref words, offset + 40, signed)
                    & StrictlyOrderedWide(ref words, offset + 48, signed)
                    & StrictlyOrderedWide(ref words, offset + 56, signed);
                if ((Vector512.ExtractMostSignificantBits(order) & HighLanes) != HighLanes)
                    break;
            }
        }

        for (; index <= length - 8; index += 8)
        {
            nuint offset = (nuint)(index - 1) * 2;
            var a = Vector512.LoadUnsafe(ref words, offset);
            var b = Vector512.LoadUnsafe(ref words, offset + 2);
            var c = Vector512.LoadUnsafe(ref words, offset + 8);
            var d = Vector512.LoadUnsafe(ref words, offset + 10);
            if (descending) (a, b, c, d) = (b, a, d, c);

            var strictlyOrdered = signed
                ? (Vector512.LessThan(a.AsInt64(), b.AsInt64()) & Vector512.LessThan(c.AsInt64(), d.AsInt64())).AsUInt64()
                : Vector512.LessThan(a, b) & Vector512.LessThan(c, d);
            if ((Vector512.ExtractMostSignificantBits(strictlyOrdered) & HighLanes) == HighLanes)
                continue;

            // Equal high words need a comparison of the low words. Continue
            // with the exact check to avoid repeating the fast probe on ties.
            break;
        }
        for (; index <= length - 4; index += 4)
            if (WideInversionMask(ref words, index - 1, signed, descending) != 0)
                return false;

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector512<ulong> StrictlyOrderedWide(ref ulong words, nuint offset, bool signed)
    {
        var a = Vector512.LoadUnsafe(ref words, offset);
        var b = Vector512.LoadUnsafe(ref words, offset + 2);
        return signed ? Vector512.LessThan(a.AsInt64(), b.AsInt64()).AsUInt64()
            : Vector512.LessThan(a, b);
    }

    private static bool HasMixedWideOrder(ReadOnlySpan<Int128> values)
    {
        int down = 0;
        for (int i = 1; i <= 8; i++)
            down += values[i - 1] > values[i] ? 1 : 0;
        return down is >= 3 and <= 5;
    }

    private static void SortInt128(Span<Int128> values)
    {
        if (TryOrderedInt128(values)) return;
        if (values.Length >= 256 && TrySparseRepair(values)) return;
        if (values.Length <= 32) { InsertionInteger(values); return; }
        if (values.Length is >= 96 and <= 256 && PreferDirectBuckets &&
            HasMixedWideOrder(values) && TrySortDirectBuckets(values)) return;
        if (values.Length is >= 768 and <= 2048 && PreferDirectBuckets && TrySortDirectBuckets(values)) return;
        if (values.Length is >= 8192 and <= 16384 && PreferDirectBuckets && TrySortDirectBuckets(values)) return;
        if (values.Length is >= 4096 and <= 16384 && PreferHighDigitBuckets && TryBucketInteger(values)) return;
        if (values.Length <= 65536 && TryProjectedCompact(values, Comparer<Int128>.Default, true)) return;
        if (values.Length <= 1048576 && TryProjected128(values, Comparer<Int128>.Default, true)) return;
        var bits = MemoryMarshal.Cast<Int128, UInt128>(values);
        UInt128 sign = UInt128.One << 127;
        foreach (ref UInt128 value in bits) value ^= sign;
        try { SortRadix128(bits); }
        finally { foreach (ref UInt128 value in bits) value ^= sign; }
    }

    private static void SortUnsigned128(Span<UInt128> values)
    {
        if (TryOrderedUInt128(values)) return;
        if (values.Length is >= 64 and <= 128 && Vector512.IsHardwareAccelerated &&
            BitConverter.IsLittleEndian && TryRepairSmallWide(values)) return;
        if (values.Length >= 256 && TrySparseRepair(values)) return;
        if (values.Length <= 32) { InsertionInteger(values); return; }
        if (values.Length is >= 96 and <= 256 && PreferDirectBuckets && TrySortDirectBuckets(values)) return;
        if (values.Length is >= 768 and <= 2048 && PreferDirectBuckets && TrySortDirectBuckets(values)) return;
        if (values.Length is >= 8192 and <= 16384 && PreferDirectBuckets && TrySortDirectBuckets(values)) return;
        if (values.Length is >= 4096 and <= 16384 && PreferHighDigitBuckets && TryBucketInteger(values)) return;
        if (values.Length <= 65536 && TryProjectedCompact(values, Comparer<UInt128>.Default, false)) return;
        if (values.Length <= 1048576 && TryProjected128(values, Comparer<UInt128>.Default, false)) return;
        SortRadix128(values);
    }

    private static void SortRadix128(Span<UInt128> values)
    {
        if (values.Length <= 32) { InsertionInteger(values); return; }
        Span<int> counts = stackalloc int[16 * 256];
        counts.Clear();
        ref int h = ref MemoryMarshal.GetReference(counts);
        foreach (UInt128 value in values)
        {
            ulong low = (ulong)value, high = (ulong)(value >> 64);
            Unsafe.Add(ref h, 0 + (byte)(low >> 0))++;
            Unsafe.Add(ref h, 256 + (byte)(low >> 8))++;
            Unsafe.Add(ref h, 512 + (byte)(low >> 16))++;
            Unsafe.Add(ref h, 768 + (byte)(low >> 24))++;
            Unsafe.Add(ref h, 1024 + (byte)(low >> 32))++;
            Unsafe.Add(ref h, 1280 + (byte)(low >> 40))++;
            Unsafe.Add(ref h, 1536 + (byte)(low >> 48))++;
            Unsafe.Add(ref h, 1792 + (byte)(low >> 56))++;
            Unsafe.Add(ref h, 2048 + (byte)(high >> 0))++;
            Unsafe.Add(ref h, 2304 + (byte)(high >> 8))++;
            Unsafe.Add(ref h, 2560 + (byte)(high >> 16))++;
            Unsafe.Add(ref h, 2816 + (byte)(high >> 24))++;
            Unsafe.Add(ref h, 3072 + (byte)(high >> 32))++;
            Unsafe.Add(ref h, 3328 + (byte)(high >> 40))++;
            Unsafe.Add(ref h, 3584 + (byte)(high >> 48))++;
            Unsafe.Add(ref h, 3840 + (byte)(high >> 56))++;
        }
        UInt128[]? rented = null;
        Span<UInt128> scratch = values.Length <= 4096 ? stackalloc UInt128[values.Length] :
            (rented = ArrayPool<UInt128>.Shared.Rent(values.Length)).AsSpan(0, values.Length);
        try
        {
            UInt128 first = values[0];
            bool inScratch = false;
            for (int digit = 0; digit < 16; digit++)
            {
                int shift = digit * 8;
                var histogram = counts.Slice(digit * 256, 256);
                if (histogram[(byte)(first >> shift)] == values.Length) continue;
                PrefixPrimitive(histogram);
                if (inScratch) Scatter128(scratch, values, histogram, shift);
                else Scatter128(values, scratch, histogram, shift);
                inScratch = !inScratch;
            }
            if (inScratch) scratch.CopyTo(values);
        }
        finally { if (rented is not null) ArrayPool<UInt128>.Shared.Return(rented); }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Scatter128(ReadOnlySpan<UInt128> source, Span<UInt128> target, Span<int> counts, int shift)
    {
        ref UInt128 input = ref MemoryMarshal.GetReference(source);
        ref UInt128 output = ref MemoryMarshal.GetReference(target);
        ref int h = ref MemoryMarshal.GetReference(counts);
        bool high = shift >= 64;
        shift &= 63;
        for (int i = 0; i < source.Length; i++)
        {
            UInt128 value = Unsafe.Add(ref input, i);
            ulong word = high ? (ulong)(value >> 64) : (ulong)value;
            Unsafe.Add(ref output, Unsafe.Add(ref h, (byte)(word >> shift))++) = value;
        }
    }

    // Use the high bits of a wide integer (or decimal prefix) as a monotone coarse key,
    // packing the original index into the remaining bits. Full comparisons
    // resolve collisions; dense prefixes fall back to the wider projection.
    private static bool TryProjectedCompact<T, TComparer>(Span<T> values, TComparer comparer, bool signed, bool sparseOnly = false)
        where T : unmanaged where TComparer : IComparer<T>
    {
        int length = values.Length;
        int indexBits = BitOperations.Log2((uint)(length - 1)) + 1;
        uint indexMask = (1u << indexBits) - 1;
        uint sign = signed ? 0u : 0x80000000u;
        int[]? rentedKeys = null;
        Span<int> keys = length <= 16384 ? stackalloc int[length] :
            (rentedKeys = ArrayPool<int>.Shared.Rent(length)).AsSpan(0, length);
        try
        {
            ref T input = ref MemoryMarshal.GetReference(values);
            ref int keyData = ref MemoryMarshal.GetReference(keys);
            uint first = 0, varying = 0;
            Span<int> parts = stackalloc int[4];
            int index = 0;
            bool compactDecimal = typeof(T) == typeof(decimal) &&
                (length < 8192 || HasSparseDecimalDisorder(MemoryMarshal.Cast<T, decimal>(values)));
            if (compactDecimal && length >= 8192 &&
                TryParallelDecimalProjection(MemoryMarshal.Cast<T, decimal>(values),
                    keys, indexMask, out first, out varying))
                index = length;
            else if (typeof(T) == typeof(ulong) && Vector512.IsHardwareAccelerated)
            {
                ref ulong words = ref Unsafe.As<T, ulong>(ref input);
                var signMask = Vector512.Create(sign);
                var prefixMask = Vector512.Create(~indexMask);
                var offsets = Vector512.Create(0u, 1u, 2u, 3u, 4u, 5u, 6u, 7u,
                    8u, 9u, 10u, 11u, 12u, 13u, 14u, 15u);
                first = ((uint)(words >> 32) ^ sign) & ~indexMask;
                var firstVector = Vector512.Create(first);
                var differences = Vector512<uint>.Zero;
                for (; index <= length - 16; index += 16)
                {
                    var a = Vector512.LoadUnsafe(ref words, (nuint)index);
                    var b = Vector512.LoadUnsafe(ref words, (nuint)(index + 8));
                    var prefixes = (Vector512.Narrow(a >> 32, b >> 32) ^ signMask) & prefixMask;
                    differences |= prefixes ^ firstVector;
                    (prefixes | (offsets + Vector512.Create((uint)index))).AsInt32()
                        .StoreUnsafe(ref keyData, (nuint)index);
                }
                for (int lane = 0; lane < 16; lane++)
                    varying |= differences.GetElement(lane);
            }
            else if (typeof(T) != typeof(decimal) && typeof(T) != typeof(ulong) && BitConverter.IsLittleEndian && Avx512F.IsSupported)
            {
                ref uint words = ref Unsafe.As<T, uint>(ref input);
                var pick = Vector512.Create(3u, 7u, 11u, 15u, 19u, 23u, 27u, 31u,
                    3u, 7u, 11u, 15u, 19u, 23u, 27u, 31u);
                var signMask = Vector256.Create(sign);
                var prefixMask = Vector256.Create(~indexMask);
                var offsets = Vector256.Create(0u, 1u, 2u, 3u, 4u, 5u, 6u, 7u);
                first = (Unsafe.Add(ref words, 3) ^ sign) & ~indexMask;
                var firstVector = Vector256.Create(first);
                var differences = Vector256<uint>.Zero;
                for (; index <= length - 8; index += 8)
                {
                    var a = Vector512.LoadUnsafe(ref words, (nuint)index * 4);
                    var b = Vector512.LoadUnsafe(ref words, (nuint)index * 4 + 16);
                    var prefixes = (Avx512F.PermuteVar16x32x2(a, pick, b).GetLower() ^ signMask) & prefixMask;
                    differences |= prefixes ^ firstVector;
                    (prefixes | (offsets + Vector256.Create((uint)index))).AsInt32()
                        .StoreUnsafe(ref keyData, (nuint)index);
                }
                for (int lane = 0; lane < 8; lane++)
                    varying |= differences.GetElement(lane);
            }
            for (; index < length; index++)
            {
                uint high = typeof(T) == typeof(decimal)
                    ? compactDecimal
                        ? CompactDecimalPrefix(Unsafe.As<T, decimal>(ref Unsafe.Add(ref input, index)), parts)
                        : (uint)(DecimalPrefix(Unsafe.As<T, decimal>(ref Unsafe.Add(ref input, index)), parts) >> 32)
                    : typeof(T) == typeof(ulong)
                        ? (uint)(Unsafe.As<T, ulong>(ref Unsafe.Add(ref input, index)) >> 32)
                        : (uint)(Unsafe.As<T, UInt128>(ref Unsafe.Add(ref input, index)) >> 96);
                uint prefix = (high ^ sign) & ~indexMask;
                if (index == 0) first = prefix;
                varying |= prefix ^ first;
                Unsafe.Add(ref keyData, index) = (int)(prefix | (uint)index);
            }

            if (BitOperations.PopCount(varying) < 4) return false;
            ulong sparseLow = 0, sparseHigh = 0;
            bool repaired = length is >= 64 and <= 128 && Vector512.IsHardwareAccelerated &&
                TryRepairSmallProjected(keys, out sparseLow, out sparseHigh);
            // Decimal comparisons are expensive; repair compact integer
            // keys first, then resolve equal prefixes with the exact comparer.
            bool sparse = !repaired && (sparseOnly || typeof(T) == typeof(decimal)) && length >= 256 &&
                TrySparseRepair(keys);
            if (!repaired && !sparse)
            {
                if (sparseOnly) return false;
                SortProjectedInt32(keys, indexBits);
            }
            int maxCollision = Math.Max(64, length / 8);
            for (int i = maxCollision; i < length; i += maxCollision)
                if (((uint)keys[i] & ~indexMask) == ((uint)keys[i - maxCollision] & ~indexMask))
                    return false;

            if (repaired || sparse)
            {
                if (repaired)
                    ApplySparseProjectedPermutation(values, keys, indexMask, sparseLow, sparseHigh);
                else
                    ApplyProjectedCycles(values, keys, (int)indexMask);
                for (int i = 1; i < length; i++)
                {
                    i = NextProjectedCollision(ref keyData, i, length, indexMask);
                    if (i == length) break;
                    int firstIndex = i - 1, lastIndex = i + 1;
                    uint prefix = (uint)Unsafe.Add(ref keyData, firstIndex) & ~indexMask;
                    while (lastIndex < length &&
                        ((uint)Unsafe.Add(ref keyData, lastIndex) & ~indexMask) == prefix)
                        lastIndex++;
                    int groupLength = lastIndex - firstIndex;
                    if (groupLength == 2)
                    {
                        ref T left = ref Unsafe.Add(ref input, firstIndex);
                        ref T right = ref Unsafe.Add(ref input, i);
                        if (comparer.Compare(left, right) > 0) (left, right) = (right, left);
                    }
                    else
                        IntroSort(values.Slice(firstIndex, groupLength), comparer,
                            2 * (BitOperations.Log2((uint)groupLength) + 1));
                    i = lastIndex;
                }
                return true;
            }

            T[]? rented = null;
            Span<T> original = length <= 4096 ? stackalloc T[length] :
                (rented = ArrayPool<T>.Shared.Rent(length)).AsSpan(0, length);
            try
            {
                values.CopyTo(original);
                ref T copy = ref MemoryMarshal.GetReference(original);
                for (int i = 0; i < length; i++)
                    Unsafe.Add(ref input, i) = Unsafe.Add(ref copy, (int)((uint)Unsafe.Add(ref keyData, i) & indexMask));

                // Most projected keys are distinct. Scan adjacent keys once,
                // entering collision repair only when their prefixes match.
                for (int i = 1; i < length; i++)
                {
                    i = NextProjectedCollision(ref keyData, i, length, indexMask);
                    if (i == length) break;
                    int start = i - 1;
                    uint prefix = (uint)Unsafe.Add(ref keyData, start) & ~indexMask;
                    int end = i + 1;
                    while (end < length && ((uint)Unsafe.Add(ref keyData, end) & ~indexMask) == prefix) end++;
                    int count = end - start;
                    if (count == 2)
                    {
                        ref T left = ref Unsafe.Add(ref input, start);
                        ref T right = ref Unsafe.Add(ref input, i);
                        if (comparer.Compare(left, right) > 0) (left, right) = (right, left);
                    }
                    else
                        IntroSort(values.Slice(start, count), comparer, 2 * (BitOperations.Log2((uint)count) + 1));
                    i = end;
                }
            }
            finally { if (rented is not null) ArrayPool<T>.Shared.Return(rented); }
            return true;
        }
        finally { if (rentedKeys is not null) ArrayPool<int>.Shared.Return(rentedKeys); }
    }

    private static readonly UInt128[] DecimalPowers =
    [
        ((UInt128)0UL << 64) | 1UL,
        ((UInt128)0UL << 64) | 10UL,
        ((UInt128)0UL << 64) | 100UL,
        ((UInt128)0UL << 64) | 1000UL,
        ((UInt128)0UL << 64) | 10000UL,
        ((UInt128)0UL << 64) | 100000UL,
        ((UInt128)0UL << 64) | 1000000UL,
        ((UInt128)0UL << 64) | 10000000UL,
        ((UInt128)0UL << 64) | 100000000UL,
        ((UInt128)0UL << 64) | 1000000000UL,
        ((UInt128)0UL << 64) | 10000000000UL,
        ((UInt128)0UL << 64) | 100000000000UL,
        ((UInt128)0UL << 64) | 1000000000000UL,
        ((UInt128)0UL << 64) | 10000000000000UL,
        ((UInt128)0UL << 64) | 100000000000000UL,
        ((UInt128)0UL << 64) | 1000000000000000UL,
        ((UInt128)0UL << 64) | 10000000000000000UL,
        ((UInt128)0UL << 64) | 100000000000000000UL,
        ((UInt128)0UL << 64) | 1000000000000000000UL,
        ((UInt128)0UL << 64) | 10000000000000000000UL,
        ((UInt128)5UL << 64) | 7766279631452241920UL,
        ((UInt128)54UL << 64) | 3875820019684212736UL,
        ((UInt128)542UL << 64) | 1864712049423024128UL,
        ((UInt128)5421UL << 64) | 200376420520689664UL,
        ((UInt128)54210UL << 64) | 2003764205206896640UL,
        ((UInt128)542101UL << 64) | 1590897978359414784UL,
        ((UInt128)5421010UL << 64) | 15908979783594147840UL,
        ((UInt128)54210108UL << 64) | 11515845246265065472UL,
        ((UInt128)542101086UL << 64) | 4477988020393345024UL,
        ((UInt128)5421010862UL << 64) | 7886392056514347008UL
    ];

    // The highest 96-bit coefficients need at most one decimal shift.
    // The compact key only uses the high word of the normalized coefficient.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint CompactDecimalPrefix(decimal value, Span<int> parts)
    {
        decimal.GetBits(value, parts);
        uint high = (uint)parts[2];
        const uint Power28High = 542_101_086; // High word of 10^28.
        const uint Power27High = 54_210_108; // High word of 10^27.
        if (high > Power27High && high != Power28High)
        {
            int digits = 29;
            ulong normalizedHigh = high;
            if (high < Power28High)
            {
                ulong low = (uint)parts[0] | ((ulong)(uint)parts[1] << 32);
                normalizedHigh = high * 10UL + Math.BigMul(low, 10UL, out _);
                digits = 28;
            }

            int flags = parts[3];
            int exponent = digits - ((flags >> 16) & 255) + 28;
            uint key = 0x80000000u | ((uint)exponent << 25) | (uint)(normalizedHigh >> 8);
            return flags < 0 ? ~key : key;
        }

        return (uint)(DecimalPrefixFromBits(parts) >> 32);
    }

    // Normalize a decimal coefficient to 29 digits and encode its decimal
    // exponent. Equal numeric values have the same prefix regardless of scale.
    private static ulong DecimalPrefix(decimal value, Span<int> parts)
    {
        decimal.GetBits(value, parts);
        return DecimalPrefixFromBits(parts);
    }

    private static ulong DecimalPrefixFromBits(ReadOnlySpan<int> parts)
    {
        ulong low = (uint)parts[0] | ((ulong)(uint)parts[1] << 32);
        uint high = (uint)parts[2];
        if ((low | high) == 0) return 0x8000000000000000UL;
        UInt128 magnitude = ((UInt128)high << 64) | low;
        int bitLength = high == 0 ? BitOperations.Log2(low) + 1 : BitOperations.Log2(high) + 65;
        int digits = (bitLength * 1233) >> 12;
        if (magnitude >= DecimalPowers[digits]) digits++;
        UInt128 normalized = magnitude * DecimalPowers[29 - digits];
        int exponent = digits - ((parts[3] >> 16) & 255) + 28;
        ulong key = 0x8000000000000000UL | ((ulong)exponent << 57) | (ulong)(normalized >> 40);
        return parts[3] < 0 ? ~key : key;
    }

    private static bool TryProjected128<T, TComparer>(Span<T> values, TComparer comparer, bool signed)
        where T : unmanaged where TComparer : IComparer<T>
    {
        int length = values.Length;
        int indexBits = BitOperations.Log2((uint)(length - 1)) + 1;
        ulong indexMask = (1UL << indexBits) - 1;
        ulong[]? rentedKeys = null;
        Span<ulong> keys = length <= 8192 ? stackalloc ulong[length] :
            (rentedKeys = ArrayPool<ulong>.Shared.Rent(length)).AsSpan(0, length);
        Span<int> parts = stackalloc int[4];
        try
        {
            ulong first = 0, varying = 0;
            for (int i = 0; i < length; i++)
            {
                ulong prefix;
                if (typeof(T) == typeof(decimal))
                    prefix = DecimalPrefix(Unsafe.As<T, decimal>(ref values[i]), parts);
                else
                    prefix = (ulong)(Unsafe.As<T, UInt128>(ref values[i]) >> 64) ^
                        (signed ? 0x8000000000000000UL : 0UL);
                prefix &= ~indexMask;
                if (i == 0) first = prefix;
                varying |= prefix ^ first;
                keys[i] = prefix | (uint)i;
            }
            if (varying == 0) return false;
            SortUInt64(keys, indexBits / 8);

            T[]? rented = null;
            Span<T> original = length <= 4096 ? stackalloc T[length] :
                (rented = ArrayPool<T>.Shared.Rent(length)).AsSpan(0, length);
            try
            {
                values.CopyTo(original);
                for (int i = 0; i < length; i++)
                    values[i] = original[(int)(keys[i] & indexMask)];
                for (int start = 0; start < length;)
                {
                    int end = start + 1;
                    ulong prefix = keys[start] & ~indexMask;
                    while (end < length && (keys[end] & ~indexMask) == prefix) end++;
                    int count = end - start;
                    if (count > 1)
                        IntroSort(values.Slice(start, count), comparer, 2 * (BitOperations.Log2((uint)count) + 1));
                    start = end;
                }
            }
            finally { if (rented is not null) ArrayPool<T>.Shared.Return(rented); }
            return true;
        }
        finally { if (rentedKeys is not null) ArrayPool<ulong>.Shared.Return(rentedKeys); }
    }

    private readonly struct DecimalComparer : IComparer<decimal>
    {
        public int Compare(decimal x, decimal y) => decimal.Compare(x, y);
    }

    private static bool TryOrderedDecimal(Span<decimal> values)
    {
        ref decimal source = ref MemoryMarshal.GetReference(values);
        int i = 1, order = 0;
        while (i < values.Length &&
            (order = decimal.Compare(Unsafe.Add(ref source, i - 1), Unsafe.Add(ref source, i))) == 0)
            i++;

        if (order > 0)
        {
            for (++i; i < values.Length; i++)
                if (decimal.Compare(Unsafe.Add(ref source, i - 1), Unsafe.Add(ref source, i)) < 0)
                    return false;
            values.Reverse();
        }
        else
        {
            for (++i; i < values.Length; i++)
                if (decimal.Compare(Unsafe.Add(ref source, i - 1), Unsafe.Add(ref source, i)) > 0)
                    return false;
        }
        return true;
    }

    private static void SortDecimal(Span<decimal> values)
    {
        if (TryOrderedDecimal(values)) return;
        if (values.Length is >= 64 and <= 128 && TryRepairSmallDecimal(values)) return;
        if (values.Length is >= 64 and <= 65536 && TryProjectedCompact(values, new DecimalComparer(), false)) return;
        if (values.Length >= 64 && values.Length <= 1048576 && TryProjected128(values, new DecimalComparer(), false)) return;
        // Decimal is not a CLR primitive. Keep exact comparisons and avoid
        // virtual comparer dispatch; the original encoding of equal values is preserved.
        IntroSort(values, new DecimalComparer(), 2 * (BitOperations.Log2((uint)values.Length) + 1));
    }
}
