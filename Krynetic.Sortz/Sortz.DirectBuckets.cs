using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace Krynetic.Sortz;

public static partial class Sortz
{
    private static readonly bool PreferDirectBuckets = DetectIntelAvx512();

    private static bool DetectIntelAvx512()
    {
        if (!Avx512F.IsSupported)
            return false;

        var vendor = X86Base.CpuId(0, 0);
        // CPUID returns "GenuineIntel" in EBX, EDX, ECX order.
        return vendor.Ebx == 0x756e6547 && vendor.Edx == 0x49656e69 && vendor.Ecx == 0x6c65746e;
    }

    // A wide leading digit usually has a single key. Store it directly,
    // pairing the first two keys in larger inputs to keep overflow small.
    private readonly struct SingleSlot;
    private readonly struct PairedSlots;

    private static bool TrySortDirectBuckets<T>(Span<T> values) where T : unmanaged, IBinaryInteger<T> =>
        values.Length >= 8192
            ? TrySortDirectBuckets<T, PairedSlots>(values)
            : TrySortDirectBuckets<T, SingleSlot>(values);

    private static bool TrySortDirectBuckets<T, TSlots>(Span<T> values)
        where T : unmanaged, IBinaryInteger<T> where TSlots : struct
    {
        bool paired = typeof(TSlots) == typeof(PairedSlots);
        int bitsPerSlot = values.Length < 4096 ? Math.Clamp(BitOperations.Log2((uint)values.Length) + 3, 10, 13) : 16;
        int slotCount = 1 << bitsPerSlot;
        int shift = Math.Min(Unsafe.SizeOf<T>() * 8, 64) - bitsPerSlot;
        int sign = typeof(T) == typeof(int) || typeof(T) == typeof(long) || typeof(T) == typeof(Int128)
            ? slotCount >> 1 : 0;
        Span<ulong> present = stackalloc ulong[slotCount / 64];
        Span<ulong> collided = stackalloc ulong[slotCount / 64];
        Span<ulong> repeated = paired ? stackalloc ulong[slotCount / 64] : [];
        present.Clear();
        collided.Clear();
        repeated.Clear();
        Span<T> overflow = stackalloc T[values.Length >> 3];
        T[] rented = ArrayPool<T>.Shared.Rent(paired ? slotCount * 2 : slotCount);
        try
        {
            ref T slots = ref MemoryMarshal.GetArrayDataReference(rented);
            ref T secondary = ref Unsafe.Add(ref slots, paired ? slotCount : 0);
            ref ulong repeatWords = ref MemoryMarshal.GetReference(repeated);
            ref ulong seen = ref MemoryMarshal.GetReference(present);
            ref ulong overflowWords = ref MemoryMarshal.GetReference(collided);
            int overflowCount = 0;
            foreach (T key in values)
            {
                int slot = GetDirectSlot(key, shift) ^ sign;
                int word = slot >> 6;
                ulong bit = 1UL << slot;
                ref ulong flags = ref Unsafe.Add(ref seen, word);
                if ((flags & bit) == 0)
                {
                    flags |= bit;
                    Unsafe.Add(ref slots, slot) = key;
                }
                else
                {
                    ref ulong shared = ref Unsafe.Add(ref overflowWords, word);
                    if (paired && (shared & bit) == 0)
                    {
                        shared |= bit;
                        Unsafe.Add(ref secondary, slot) = key;
                    }
                    else
                    {
                        if (overflowCount == overflow.Length) return false;
                        overflow[overflowCount++] = key;
                        if (paired)
                            Unsafe.Add(ref repeatWords, word) |= bit;
                        else
                            shared |= bit;
                    }
                }
            }

            var extras = overflow[..overflowCount];
            if (typeof(T) == typeof(int))
                SortInt32Unordered(MemoryMarshal.Cast<T, int>(extras));
            else if (typeof(T) == typeof(ulong))
                SortPrimitiveUInt64(MemoryMarshal.Cast<T, ulong>(extras));
            else
                Sort(extras);

            ref T result = ref MemoryMarshal.GetReference(values);
            int output = 0, spill = 0;
            for (int word = 0; word < present.Length; word++)
            {
                ulong bits = Unsafe.Add(ref seen, word);
                ulong shared = Unsafe.Add(ref overflowWords, word);
                ulong extraSlots = paired ? Unsafe.Add(ref repeatWords, word) : 0;
                int slotBase = word << 6;
                while (shared != 0)
                {
                    ulong collision = shared & (0UL - shared);
                    ulong lower = collision - 1;
                    ulong singles = bits & lower;
                    for (; singles != 0; singles &= singles - 1)
                        Unsafe.Add(ref result, output++) = Unsafe.Add(ref slots,
                            slotBase + BitOperations.TrailingZeroCount(singles));

                    int slot = slotBase + BitOperations.TrailingZeroCount(shared);
                    T lowerKey = Unsafe.Add(ref slots, slot);
                    if (paired)
                    {
                        T upperKey = Unsafe.Add(ref secondary, slot);
                        if (lowerKey > upperKey) (lowerKey, upperKey) = (upperKey, lowerKey);
                        if ((extraSlots & collision) == 0)
                        {
                            Unsafe.Add(ref result, output++) = lowerKey;
                            Unsafe.Add(ref result, output++) = upperKey;
                        }
                        else
                        {
                            while (spill < overflowCount && extras[spill] < lowerKey)
                                Unsafe.Add(ref result, output++) = extras[spill++];
                            Unsafe.Add(ref result, output++) = lowerKey;
                            while (spill < overflowCount && extras[spill] < upperKey)
                                Unsafe.Add(ref result, output++) = extras[spill++];
                            Unsafe.Add(ref result, output++) = upperKey;
                            while (spill < overflowCount && (GetDirectSlot(extras[spill], shift) ^ sign) == slot)
                                Unsafe.Add(ref result, output++) = extras[spill++];
                        }
                    }
                    else
                    {
                        while (spill < overflowCount && extras[spill] < lowerKey)
                            Unsafe.Add(ref result, output++) = extras[spill++];
                        Unsafe.Add(ref result, output++) = lowerKey;
                        while (spill < overflowCount && (GetDirectSlot(extras[spill], shift) ^ sign) == slot)
                            Unsafe.Add(ref result, output++) = extras[spill++];
                    }
                    bits &= ~(collision | lower);
                    shared &= shared - 1;
                }

                for (; bits != 0; bits &= bits - 1)
                    Unsafe.Add(ref result, output++) = Unsafe.Add(ref slots,
                        slotBase + BitOperations.TrailingZeroCount(bits));
            }
            return true;
        }
        finally { ArrayPool<T>.Shared.Return(rented); }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetDirectSlot<T>(T key, int shift) where T : unmanaged, IBinaryInteger<T>
    {
        if (Unsafe.SizeOf<T>() == sizeof(ulong) * 2)
            return (int)((ulong)(Unsafe.As<T, UInt128>(ref key) >> 64) >> shift);
        return int.CreateTruncating(key >>> shift);
    }

}
