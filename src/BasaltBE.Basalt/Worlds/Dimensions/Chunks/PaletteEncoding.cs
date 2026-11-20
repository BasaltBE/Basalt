using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Basalt.Worlds.Dimensions.Chunks;

static class PaletteEncoding {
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
        if (bits == 1 && Vector256.IsHardwareAccelerated) {
            Vector256<ushort> one = Vector256.Create((ushort)1);
            for (int cellIndex = 0; cellIndex < indices.Length; cellIndex += 32) {
                uint low = Vector256.Equals(Vector256.LoadUnsafe(ref indices[cellIndex]), one).ExtractMostSignificantBits();
                uint high = Vector256.Equals(Vector256.LoadUnsafe(ref indices[cellIndex + 16]), one).ExtractMostSignificantBits();
                writer.WriteUInt32(low | (high << 16), true);
            }
        } else if (bits == 8 && Vector256.IsHardwareAccelerated && BitConverter.IsLittleEndian) {
            for (int cellIndex = 0; cellIndex < indices.Length; cellIndex += 32) {
                Vector256<ushort> low = Vector256.LoadUnsafe(ref indices[cellIndex]);
                Vector256<ushort> high = Vector256.LoadUnsafe(ref indices[cellIndex + 16]);
                Vector256<uint> words = Vector256.Narrow(low, high).AsUInt32();
                for (int word = 0; word < Vector256<uint>.Count; word++) writer.WriteUInt32(words.GetElement(word), true);
            }
        } else if (bits == 16 && BitConverter.IsLittleEndian) {
            writer.WriteBytes(MemoryMarshal.AsBytes(indices.AsSpan()));
        } else {
            int valuesPerWord = 32 / bits;
            int wordCount = (indices.Length + valuesPerWord - 1) / valuesPerWord;
            uint mask = (1u << bits) - 1;
            int cellIndex = 0;
            for (int wordIndex = 0; wordIndex < wordCount; wordIndex++) {
                uint word = 0;
                int count = Math.Min(valuesPerWord, indices.Length - cellIndex);
                for (int valueIndex = 0; valueIndex < count; valueIndex++, cellIndex++)
                    word |= ((uint)indices[cellIndex] & mask) << (valueIndex * bits);

                writer.WriteUInt32(word, true);
            }
        }
    }

    internal static int ReadOneBitIndices(ref BinaryReader reader, ushort[] indices) {
        int ones = 0;
        if (Vector256.IsHardwareAccelerated) {
            Vector256<ushort> masks = Vector256.Create(
                (ushort)1, 2, 4, 8, 16, 32, 64, 128,
                256, 512, 1024, 2048, 4096, 8192, 16384, 32768);
            for (int cell = 0; cell < indices.Length; cell += 32) {
                uint word = reader.ReadUInt32(true);
                ones += BitOperations.PopCount(word);
                Vector256<ushort> low = Vector256.Create((ushort)word) & masks;
                Vector256<ushort> high = Vector256.Create((ushort)(word >> 16)) & masks;
                (Vector256.Equals(low, masks) >> 15).StoreUnsafe(ref indices[cell]);
                (Vector256.Equals(high, masks) >> 15).StoreUnsafe(ref indices[cell + 16]);
            }
        } else {
            for (int cell = 0; cell < indices.Length;) {
                uint word = reader.ReadUInt32(true);
                ones += BitOperations.PopCount(word);
                for (int bit = 0; bit < 32; bit++, cell++, word >>= 1) indices[cell] = (ushort)(word & 1);
            }
        }
        return ones;
    }
}
