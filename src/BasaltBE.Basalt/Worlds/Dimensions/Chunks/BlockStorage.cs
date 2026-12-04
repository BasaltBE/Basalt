using System.Runtime.InteropServices;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Nbt;
using BasaltBE.Nbt.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;
using NbtCodec = BasaltBE.Nbt.Nbt;

namespace BasaltBE.Basalt.Worlds.Dimensions.Chunks;

public sealed class BlockStorage {
    public const int Size = 16;
    public const int CellCount = Size * Size * Size;
    const int PaletteDictionaryThreshold = 16;

    static readonly byte[] SingletonIndices = new byte[CellCount / 8];
    [ThreadStatic] static (BlockPermutation Permutation, byte[] Nbt)[]? nativePermutations;
    public static readonly BlockPermutation Air = BlockPalette.FindDefaultPermutation("minecraft:air")
        ?? throw new InvalidOperationException("The air block permutation is missing.");

    ushort[]? indices;
    BlockPermutation implicitPermutation = Air;
    List<BlockPermutation>? palette;
    Dictionary<BlockPermutation, ushort>? paletteIndices;
    List<byte[]?>? nativePaletteNbt;
    byte[]? nativeImplicitNbt;
    int nonAirCount;
    internal int RandomTickCount;
    internal bool MayHaveObservers;

    public bool Empty => nonAirCount == 0;
    internal BlockPermutation? UniformPermutation => indices is null ? implicitPermutation : null;
    internal ReadOnlySpan<ushort> Indices => indices;
    internal ReadOnlySpan<BlockPermutation> Palette => CollectionsMarshal.AsSpan(palette);

    internal bool HasRedstone {
        get {
            if (palette is null) return IsRedstone(implicitPermutation);

            foreach (BlockPermutation permutation in palette) {
                if (IsRedstone(permutation)) return true;
            }

            return false;
        }
    }

    public BlockPermutation GetPermutation(int x, int y, int z) => GetPermutationAt(GetIndex(x, y, z));

    internal BlockPermutation GetPermutationAt(int index) => indices is null ? implicitPermutation : palette![indices[index]];

    public void SetPermutation(int x, int y, int z, BlockPermutation permutation) {
        ArgumentNullException.ThrowIfNull(permutation);
        SetPermutationAt(GetIndex(x, y, z), permutation);
    }

    internal void SetPermutationAt(int index, BlockPermutation permutation) {
        if (indices is null) {
            if (permutation == implicitPermutation) {
                return;
            }

            indices = new ushort[CellCount];
            palette = new List<BlockPermutation>(4) { implicitPermutation };
            if (nativeImplicitNbt is not null) nativePaletteNbt = [nativeImplicitNbt];
        }

        List<BlockPermutation> blockPalette = palette!;
        ushort oldIndex = indices[index];
        BlockPermutation previous = blockPalette[oldIndex];
        if (previous == permutation) {
            return;
        }

        if (!MayHaveObservers && permutation.Identifier == "minecraft:observer") MayHaveObservers = true;
        if (previous.Identifier != permutation.Identifier) {
            if (previous.HasRandomTicks()) RandomTickCount--;
            if (permutation.HasRandomTicks()) RandomTickCount++;
        }

        bool wasAir = previous == Air;
        bool isAir = permutation == Air;
        if (wasAir && !isAir) {
            nonAirCount++;
        } else if (!wasAir && isAir) {
            nonAirCount--;
            if (nonAirCount == 0) {
                indices = null;
                implicitPermutation = Air;
                palette = null;
                paletteIndices = null;
                nativePaletteNbt = null;
                nativeImplicitNbt = null;
                MayHaveObservers = false;
                return;
            }
        }

        int paletteIndex;
        if (paletteIndices is null) {
            paletteIndex = blockPalette.IndexOf(permutation);
        } else if (paletteIndices.TryGetValue(permutation, out ushort existingIndex)) {
            paletteIndex = existingIndex;
        } else {
            paletteIndex = -1;
        }

        if (paletteIndex < 0) {
            if (blockPalette.Count > CellCount) {
                throw new InvalidOperationException("A subchunk cannot contain more unique permutations than cells.");
            }

            paletteIndex = blockPalette.Count;
            blockPalette.Add(permutation);
            if (paletteIndices is not null) {
                paletteIndices.Add(permutation, checked((ushort)paletteIndex));
            } else if (blockPalette.Count > PaletteDictionaryThreshold) {
                paletteIndices = new Dictionary<BlockPermutation, ushort>(blockPalette.Count);
                for (int i = 0; i < blockPalette.Count; i++)
                    paletteIndices.TryAdd(blockPalette[i], checked((ushort)i));
            }
            nativePaletteNbt?.Add(null);
        }

        indices[index] = checked((ushort)paletteIndex);
    }

    public void Serialize(ref BinaryWriter writer, ChunkSerializationMode mode = ChunkSerializationMode.Network) {
        int paletteCount = palette?.Count ?? 1;
        int bitsPerBlock = Math.Max(1, PaletteEncoding.GetBitsPerEntry(paletteCount));
        writer.WriteUInt8((byte)((bitsPerBlock << 1) | (mode == ChunkSerializationMode.Network ? 1 : 0)));

        if (indices is null) {
            writer.WriteBytes(SingletonIndices);
        } else {
            PaletteEncoding.WriteIndices(ref writer, indices, bitsPerBlock);
        }

        if (mode == ChunkSerializationMode.Network) {
            writer.WriteZigZag(paletteCount);
            if (palette is null) {
                writer.WriteZigZag(implicitPermutation.NetworkId);
            } else {
                foreach (BlockPermutation permutation in palette) writer.WriteZigZag(permutation.NetworkId);
            }
            return;
        }

        writer.WriteInt32(paletteCount, true);
        if (palette is null) {
            if (nativeImplicitNbt is { } nativeNbt) writer.WriteBytes(nativeNbt);
            else WritePermutation(ref writer, implicitPermutation);
        } else {
            for (int i = 0; i < palette.Count; i++) {
                if (nativePaletteNbt is not null && nativePaletteNbt[i] is { } nativeNbt) writer.WriteBytes(nativeNbt);
                else WritePermutation(ref writer, palette[i]);
            }
        }
    }

    public static BlockStorage Deserialize(ref BinaryReader reader, ChunkSerializationMode mode = ChunkSerializationMode.Network) {
        byte format = reader.ReadUInt8();
        if (((format & 1) != 0) != (mode == ChunkSerializationMode.Network))
            throw new InvalidDataException("The block palette encoding does not match its chunk format.");

        int bitsPerBlock = format >> 1;
        if (bitsPerBlock is not (0 or 1 or 2 or 3 or 4 or 5 or 6 or 8 or 16))
            throw new InvalidDataException($"Invalid bits per block: {bitsPerBlock}.");

        int valuesPerWord = bitsPerBlock == 0 ? 0 : 32 / bitsPerBlock;
        int wordCount = valuesPerWord == 0 ? 0 : (CellCount + valuesPerWord - 1) / valuesPerWord;
        int wordBytes = wordCount * sizeof(uint);
        if (reader.Remaining < wordBytes) throw new InvalidDataException("The block index array is incomplete.");

        int wordsOffset = reader.Offset;
        reader.Offset += wordBytes;
        int paletteCount = mode == ChunkSerializationMode.Network ? reader.ReadZigZag() : reader.ReadInt32(true);
        if (paletteCount is < 1 or > CellCount + 1 || (bitsPerBlock == 0 && paletteCount != 1) ||
            (bitsPerBlock > 0 && paletteCount > 1 << bitsPerBlock))
            throw new InvalidDataException("Invalid block palette size.");

        BlockStorage storage = new();
        if (paletteCount > 1) {
            storage.palette = new List<BlockPermutation>(paletteCount);
            if (paletteCount > PaletteDictionaryThreshold)
                storage.paletteIndices = new Dictionary<BlockPermutation, ushort>(paletteCount);
            if (mode == ChunkSerializationMode.LevelDb) storage.nativePaletteNbt = new List<byte[]?>(paletteCount);
        }

        // Each count is at most CellCount, so the low half cannot carry into the high half.
        const int randomTickShift = 16;
        Span<uint> paletteCounts = stackalloc uint[paletteCount];
        for (int i = 0; i < paletteCount; i++) {
            BlockPermutation permutation;
            byte[]? nativeNbt = null;
            if (mode == ChunkSerializationMode.Network) {
                permutation = BlockPalette.FindByNetworkId(reader.ReadZigZag())
                    ?? throw new InvalidDataException("Unknown block network ID in palette.");
            } else {
                permutation = ReadPermutation(ref reader, out byte[] encoded);
                nativeNbt = encoded;
            }

            if (permutation.Identifier == "minecraft:observer") storage.MayHaveObservers = true;
            paletteCounts[i] = (permutation != Air ? 1u : 0u) |
                (permutation.HasRandomTicks() ? 1u << randomTickShift : 0u);
            if (paletteCount == 1) {
                storage.implicitPermutation = permutation;
                storage.nativeImplicitNbt = nativeNbt;
            } else {
                storage.palette!.Add(permutation);
                storage.paletteIndices?.TryAdd(permutation, checked((ushort)i));
                storage.nativePaletteNbt?.Add(nativeNbt);
            }
        }

        uint counts;
        if (paletteCount == 1) {
            counts = paletteCounts[0] * CellCount;
        } else {
            int paletteEnd = reader.Offset;
            reader.Offset = wordsOffset;
            ushort[] indices = storage.indices = new ushort[CellCount];
            if (bitsPerBlock == 1) {
                int ones = PaletteEncoding.ReadOneBitIndices(ref reader, indices);
                counts = paletteCounts[0] * (uint)(CellCount - ones) + paletteCounts[1] * (uint)ones;
            } else {
                counts = 0;
                uint mask = (1u << bitsPerBlock) - 1;
                int fullWords = CellCount / valuesPerWord;
                int cellIndex = 0;
                ReadOnlySpan<uint> words = BitConverter.IsLittleEndian
                    ? MemoryMarshal.Cast<byte, uint>(reader.Buffer.Slice(wordsOffset, wordBytes))
                    : default;

                for (int wordIndex = 0; wordIndex < fullWords; wordIndex++) {
                    uint word = BitConverter.IsLittleEndian ? words[wordIndex] : reader.ReadUInt32(true);
                    for (int valueIndex = 0; valueIndex < valuesPerWord; valueIndex++, cellIndex++, word >>= bitsPerBlock) {
                        ushort paletteIndex = (ushort)(word & mask);
                        if (paletteIndex >= paletteCount) throw new InvalidDataException("Block palette index is out of range.");

                        indices[cellIndex] = paletteIndex;
                        counts += paletteCounts[paletteIndex];
                    }
                }

                if (cellIndex < CellCount) {
                    uint word = BitConverter.IsLittleEndian ? words[fullWords] : reader.ReadUInt32(true);
                    for (; cellIndex < CellCount; cellIndex++, word >>= bitsPerBlock) {
                        ushort paletteIndex = (ushort)(word & mask);
                        if (paletteIndex >= paletteCount) throw new InvalidDataException("Block palette index is out of range.");

                        indices[cellIndex] = paletteIndex;
                        counts += paletteCounts[paletteIndex];
                    }
                }
            }
            reader.Offset = paletteEnd;
        }
        storage.nonAirCount = (ushort)counts;
        storage.RandomTickCount = (int)(counts >> randomTickShift);

        return storage;
    }

    static void WritePermutation(ref BinaryWriter writer, BlockPermutation permutation) =>
        writer.WriteBytes(permutation.GetLevelDbNbt());

    internal static CompoundTag CreatePermutationTag(BlockPermutation permutation) {
        CompoundTag state = new();
        CompoundTag blockStates = new();
        foreach ((string name, object value) in permutation.State.Values) {
            Tag tag = value switch {
                bool bit => new ByteTag { Value = bit ? (byte)1 : (byte)0 },
                byte number => new ByteTag { Value = number },
                short number => new ShortTag { Value = number },
                int number => new IntTag { Value = number },
                long number => new LongTag { Value = number },
                float number => new FloatTag { Value = number },
                double number => new DoubleTag { Value = number },
                string text => new StringTag { Value = text },
                _ => throw new InvalidDataException($"Unsupported block state value type {value.GetType()}.")
            };
            blockStates.Add(name, tag);
        }

        state.Add("name", new StringTag { Value = permutation.Identifier });
        state.Add("states", blockStates);
        state.Add("version", new IntTag { Value = 18168865 });
        return state;
    }

    static BlockPermutation ReadPermutation(ref BinaryReader reader, out byte[] nativeNbt) {
        int cacheIndex = -1;
        ReadOnlySpan<byte> unread = reader.Buffer[reader.Offset..];
        if (BlockPalette.Frozen && unread.Length >= 32) {
            nativePermutations ??= new (BlockPermutation Permutation, byte[] Nbt)[1024];
            HashCode hash = new();
            hash.AddBytes(unread[..32]);
            cacheIndex = hash.ToHashCode() & (nativePermutations.Length - 2);
            var cached = nativePermutations[cacheIndex];
            if (cached.Nbt is not null && unread.StartsWith(cached.Nbt)) {
                reader.Offset += cached.Nbt.Length;
                nativeNbt = cached.Nbt;
                return cached.Permutation;
            }

            var alternate = nativePermutations[cacheIndex + 1];
            if (alternate.Nbt is not null && unread.StartsWith(alternate.Nbt)) {
                nativePermutations[cacheIndex] = alternate;
                nativePermutations[cacheIndex + 1] = cached;
                reader.Offset += alternate.Nbt.Length;
                nativeNbt = alternate.Nbt;
                return alternate.Permutation;
            }
        }

        int start = reader.Offset;
        if (NbtCodec.Read(ref reader, Options.LittleEndian) is not CompoundTag state)
            throw new InvalidDataException("A stored block palette entry has invalid NBT.");

        nativeNbt = reader.Buffer[start..reader.Offset].ToArray();
        BlockPermutation? permutation = ReadPermutation(state);
        if (permutation is null) throw new InvalidDataException($"Unknown stored block state for {state.Get<StringTag>("name")?.Value} ({string.Join(", ", state.Get<CompoundTag>("states")?.Tags.Select(pair => pair.Value is StringTag value ? $"{pair.Key}={value.Value}" : pair.Key) ?? [])}).");
        if (cacheIndex >= 0 && nativeNbt.Length is >= 32 and <= 1024) {
            nativePermutations![cacheIndex + 1] = nativePermutations[cacheIndex];
            nativePermutations[cacheIndex] = (permutation, nativeNbt);
        }

        return permutation;
    }

    internal static BlockPermutation? ReadPermutation(CompoundTag state) {
        if (state.Get<StringTag>("name") is not { } identifier ||
            state.Get<CompoundTag>("states") is not { } blockStates)
            return null;

        string blockName = LegacyBlockNames.Resolve(identifier.Value, blockStates);

        BlockType? type = BlockPalette.FindType(blockName);
        if (type is null) return null;

        BlockState blockState = new();
        foreach ((string name, Tag tag) in blockStates.Tags) {
            if (Array.IndexOf(type.States, name) < 0) continue;

            object? stateValue = tag switch {
                ByteTag byteTag => BlockPalette.GetStateType(name) switch {
                    "bool" => byteTag.Value != 0,
                    "int" => (int)byteTag.Value,
                    _ => byteTag.Value
                },
                ShortTag shortTag => shortTag.Value,
                IntTag intTag => intTag.Value,
                LongTag longTag => longTag.Value,
                FloatTag floatTag => floatTag.Value,
                DoubleTag doubleTag => doubleTag.Value,
                StringTag stringTag => stringTag.Value,
                _ => null
            };
            if (stateValue is null) return null;
            blockState.Values.Add(name, stateValue);
        }

        if (Array.IndexOf(type.States, "minecraft:vertical_half") >= 0 &&
            !blockState.Values.ContainsKey("minecraft:vertical_half") &&
            blockStates.Get<ByteTag>("top_slot_bit") is { } top)
            blockState.Values.Add("minecraft:vertical_half", top.Value == 0 ? "bottom" : "top");

        return BlockPalette.FindStored(blockName, blockState);
    }

    internal static int GetIndex(int x, int y, int z) {
        if ((uint)(x | y | z) >= Size) {
            throw new ArgumentOutOfRangeException(nameof(x), "Subchunk coordinates must be from 0 to 15.");
        }

        return (x << 8) | (z << 4) | y;
    }

    static bool IsRedstone(BlockPermutation permutation) =>
        permutation.Identifier is "minecraft:redstone_wire" or "minecraft:observer" or
            "minecraft:lever" or "minecraft:powered_repeater" or "minecraft:unpowered_repeater" or
            "minecraft:powered_comparator" or "minecraft:unpowered_comparator" or
            "minecraft:redstone_torch" or "minecraft:unlit_redstone_torch" or
            "minecraft:daylight_detector" or "minecraft:daylight_detector_inverted" ||
        permutation.State.Values.ContainsKey("button_pressed_bit") ||
        BlockPalette.FindType(permutation.Identifier)?.Components.RedstoneProducer is not null;
}
