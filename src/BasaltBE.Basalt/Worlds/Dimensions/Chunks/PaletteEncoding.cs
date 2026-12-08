using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Basalt.Worlds.Dimensions.Chunks;

static class PaletteEncoding {
    [ThreadStatic] static uint[]? scratchWords;

    internal static int GetBitsPerEntry(int paletteCount) => paletteCount switch {
        <= 1 => 0,
        <= 2 => 1,
        <= 4 => 2,
        <= 8 => 3,
        <= 16 => 4,
        <= 32 => 5,
        <= 64 => 6,
        <= 256 => 8,
        _ => 16
    };

    internal static void WriteIndices(ref BinaryWriter writer, ushort[] indices, int bits) {
        if (bits == 16 && BitConverter.IsLittleEndian) {
            writer.WriteBytes(MemoryMarshal.AsBytes(indices.AsSpan()));
            return;
        }

        int valuesPerWord = 32 / bits;
        int wordCount = (indices.Length + valuesPerWord - 1) / valuesPerWord;
        uint[] buffer = wordCount <= 1024 ? (scratchWords ??= new uint[1024]) : new uint[wordCount];
        Span<uint> words = buffer.AsSpan(0, wordCount);

        bool simd = Vector256.IsHardwareAccelerated;
        bool littleEndianSimd = simd && BitConverter.IsLittleEndian;

        switch (bits) {
            case 1 when simd && (indices.Length & 31) == 0:
                PackOneBit(indices, words);
                break;

            case 2 when littleEndianSimd && (indices.Length & 127) == 0:
                PackTwoBit(indices, MemoryMarshal.AsBytes(words));
                break;

            case 3:
                PackThreeBit(indices, words);
                break;

            case 4 when littleEndianSimd && (indices.Length & 63) == 0:
                PackFourBit(indices, MemoryMarshal.AsBytes(words));
                break;

            case 8 when littleEndianSimd && (indices.Length & 31) == 0:
                PackEightBit(indices, MemoryMarshal.AsBytes(words));
                break;

            default:
                PackGeneric(indices, words, bits, valuesPerWord);
                break;
        }

        if (BitConverter.IsLittleEndian) {
            writer.WriteBytes(MemoryMarshal.AsBytes(words));
            return;
        }

        foreach (uint word in words) writer.WriteUInt32(word, true);
    }

    internal static int ReadOneBitIndices(ref BinaryReader reader, ushort[] indices) {
        int ones = 0;

        if (Vector256.IsHardwareAccelerated && BitConverter.IsLittleEndian) {
            int wordCount = indices.Length >> 5;
            ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(reader.Buffer.Slice(reader.Offset, wordCount * sizeof(uint)));
            reader.Offset += wordCount * sizeof(uint);

            Vector256<ushort> masks = Vector256.Create(
                (ushort)1, 2, 4, 8, 16, 32, 64, 128,
                256, 512, 1024, 2048, 4096, 8192, 16384, 32768
            );

            ref ushort dst = ref MemoryMarshal.GetArrayDataReference(indices);

            for (int w = 0, cell = 0; w < words.Length; w++, cell += 32) {
                uint word = words[w];
                ones += BitOperations.PopCount(word);

                Vector256<ushort> low = Vector256.Create((ushort)word) & masks;
                Vector256<ushort> high = Vector256.Create((ushort)(word >> 16)) & masks;

                (Vector256.Equals(low, masks) >> 15).StoreUnsafe(ref dst, (nuint)cell);
                (Vector256.Equals(high, masks) >> 15).StoreUnsafe(ref dst, (nuint)(cell + 16));
            }

            return ones;
        }

        for (int cell = 0; cell < indices.Length;) {
            uint word = reader.ReadUInt32(true);
            ones += BitOperations.PopCount(word);

            for (int bit = 0; bit < 32; bit++, cell++, word >>= 1) indices[cell] = (ushort)(word & 1);
        }

        return ones;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector256<ushort> LoadNarrow32(ref ushort src, int offset) =>
        Vector256.Narrow(
            Vector256.LoadUnsafe(ref src, (nuint)offset),
            Vector256.LoadUnsafe(ref src, (nuint)(offset + 16))
        ).AsUInt16();

    static void PackOneBit(ushort[] indices, Span<uint> words) {
        ref ushort src = ref MemoryMarshal.GetArrayDataReference(indices);
        Vector256<ushort> one = Vector256.Create((ushort)1);

        for (int word = 0, cell = 0; word < words.Length; word++, cell += 32) {
            uint low = Vector256.Equals(Vector256.LoadUnsafe(ref src, (nuint)cell), one).ExtractMostSignificantBits();
            uint high = Vector256.Equals(Vector256.LoadUnsafe(ref src, (nuint)(cell + 16)), one).ExtractMostSignificantBits();
            words[word] = low | (high << 16);
        }
    }

    static void PackTwoBit(ushort[] indices, Span<byte> destination) {
        ref ushort src = ref MemoryMarshal.GetArrayDataReference(indices);
        ref byte dst = ref MemoryMarshal.GetReference(destination);

        Vector256<ushort> lowNibble = Vector256.Create((ushort)0x000F);
        Vector256<ushort> lowByte = Vector256.Create((ushort)0x00FF);

        for (int cell = 0, byteOffset = 0; cell < indices.Length; cell += 128, byteOffset += 32) {
            Vector256<ushort> a = LoadNarrow32(ref src, cell);
            Vector256<ushort> b = LoadNarrow32(ref src, cell + 32);
            Vector256<ushort> c = LoadNarrow32(ref src, cell + 64);
            Vector256<ushort> d = LoadNarrow32(ref src, cell + 96);

            a = (a | (a >> 6)) & lowNibble;
            b = (b | (b >> 6)) & lowNibble;
            c = (c | (c >> 6)) & lowNibble;
            d = (d | (d >> 6)) & lowNibble;

            Vector256<ushort> ab = Vector256.Narrow(a, b).AsUInt16();
            Vector256<ushort> cd = Vector256.Narrow(c, d).AsUInt16();

            ab = (ab | (ab >> 4)) & lowByte;
            cd = (cd | (cd >> 4)) & lowByte;

            Vector256.Narrow(ab, cd).StoreUnsafe(ref dst, (nuint)byteOffset);
        }
    }

    static void PackThreeBit(ushort[] indices, Span<uint> words) {
        int fullWords = indices.Length / 10;
        int cell = 0;

        for (int word = 0; word < fullWords; word++, cell += 10) {
            ReadOnlySpan<ushort> slice = indices.AsSpan(cell, 10);
            words[word] = (uint)slice[0]
                | ((uint)slice[1] << 3)
                | ((uint)slice[2] << 6)
                | ((uint)slice[3] << 9)
                | ((uint)slice[4] << 12)
                | ((uint)slice[5] << 15)
                | ((uint)slice[6] << 18)
                | ((uint)slice[7] << 21)
                | ((uint)slice[8] << 24)
                | ((uint)slice[9] << 27);
        }

        if (cell < indices.Length) {
            uint tail = 0;
            for (int shift = 0; cell < indices.Length; cell++, shift += 3) tail |= (uint)indices[cell] << shift;
            words[fullWords] = tail;
        }
    }

    static void PackFourBit(ushort[] indices, Span<byte> destination) {
        ref ushort src = ref MemoryMarshal.GetArrayDataReference(indices);
        ref byte dst = ref MemoryMarshal.GetReference(destination);

        Vector256<ushort> lowByte = Vector256.Create((ushort)0x00FF);

        for (int cell = 0, byteOffset = 0; cell < indices.Length; cell += 64, byteOffset += 32) {
            Vector256<ushort> low = LoadNarrow32(ref src, cell);
            Vector256<ushort> high = LoadNarrow32(ref src, cell + 32);

            low = (low | (low >> 4)) & lowByte;
            high = (high | (high >> 4)) & lowByte;

            Vector256.Narrow(low, high).StoreUnsafe(ref dst, (nuint)byteOffset);
        }
    }

    static void PackEightBit(ushort[] indices, Span<byte> destination) {
        ref ushort src = ref MemoryMarshal.GetArrayDataReference(indices);
        ref byte dst = ref MemoryMarshal.GetReference(destination);

        for (int cell = 0; cell < indices.Length; cell += 32) {
            Vector256.Narrow(
                Vector256.LoadUnsafe(ref src, (nuint)cell),
                Vector256.LoadUnsafe(ref src, (nuint)(cell + 16))
            ).StoreUnsafe(ref dst, (nuint)cell);
        }
    }

    static void PackGeneric(ushort[] indices, Span<uint> words, int bits, int valuesPerWord) {
        uint mask = (1u << bits) - 1;
        int fullWords = indices.Length / valuesPerWord;
        int cell = 0;

        for (int wordIndex = 0; wordIndex < fullWords; wordIndex++) {
            uint word = 0;
            for (int valueIndex = 0; valueIndex < valuesPerWord; valueIndex++, cell++)
                word |= ((uint)indices[cell] & mask) << (valueIndex * bits);

            words[wordIndex] = word;
        }

        if (cell < indices.Length) {
            uint word = 0;
            for (int valueIndex = 0; cell < indices.Length; valueIndex++, cell++)
                word |= ((uint)indices[cell] & mask) << (valueIndex * bits);

            words[fullWords] = word;
        }
    }
}
