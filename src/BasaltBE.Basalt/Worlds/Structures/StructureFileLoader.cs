using System.Collections.Concurrent;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using BasaltBE.Logging;
using BasaltBE.Nbt;
using BasaltBE.Nbt.Types;
using NbtReader = BasaltBE.Nbt.Nbt;

namespace BasaltBE.Basalt.Worlds.Structures;

public static class StructureFileLoader {
    private const int MaximumFileSize = 64 * 1024 * 1024;
    private static readonly ScopedLogger Logger = BasaltBE.Logging.Logger.Scoped("Structures");

    public static int LoadDirectory(StructureRegistry registry, string directory) {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        string root = Path.GetFullPath(directory);
        Directory.CreateDirectory(root);
        ConcurrentBag<(string Path, Structure? Structure, Exception? Error)> loaded = [];

        Parallel.ForEach(Directory.EnumerateFiles(root, "*.mcstructure", SearchOption.AllDirectories), path => {
            try {
                FileInfo file = new(path);
                if (file.Length > MaximumFileSize) throw new InvalidDataException("Structure file exceeds 64 MiB.");
                loaded.Add((path, Read(path, root, File.ReadAllBytes(path)), null));
            } catch (Exception error) {
                loaded.Add((path, null, error));
            }
        });

        int count = 0;
        foreach ((string path, Structure? structure, Exception? error) in loaded.OrderBy(entry => entry.Path, StringComparer.Ordinal)) {
            if (error is not null) {
                Logger.Warn($"Could not load {Path.GetRelativePath(root, path)}: {error.Message}");
                continue;
            }

            try {
                registry.Register(structure!);
                count++;
            } catch (InvalidOperationException registrationError) {
                Logger.Warn($"Could not register {structure!.Identifier}: {registrationError.Message}");
            }
        }

        return count;
    }

    private static Structure Read(string path, string root, byte[] bytes) {
        int offset = 0;
        if (NbtReader.Read(bytes, ref offset, Options.LittleEndian,
            new NbtReadLimits(128, 2_000_000, 2_000_000, 10_000_000)) is not CompoundTag rootTag || offset != bytes.Length)
            throw new InvalidDataException("Structure file is not valid little-endian NBT.");

        if (rootTag.Get<IntTag>("format_version") is not { Value: 1 or 2 } ||
            rootTag.Get<CompoundTag>("structure") is not { } structureTag ||
            structureTag.Get<ListTag>("block_indices") is not { } layers ||
            structureTag.Get<CompoundTag>("palette")?.Get<CompoundTag>("default") is not { } paletteTag ||
            paletteTag.Get<ListTag>("block_palette") is not { } paletteEntries)
            throw new InvalidDataException("Structure file has an unsupported or incomplete format.");

        int[] size = ReadIntValues(rootTag.Get<Tag>("size"), "size");
        if (size.Length != 3) throw new InvalidDataException("Structure size must have three dimensions.");
        if (layers.Value.Count is < 1 or > 2) throw new InvalidDataException("Structure must have one or two block layers.");

        int volume = checked(size[0] * size[1] * size[2]);
        int[] primary = ReadIntValues(layers.Value[0], "block indices");
        int[]? secondary = layers.Value.Count == 2 ? ReadIntValues(layers.Value[1], "secondary block indices") : null;
        if (primary.Length != volume || secondary is not null && secondary.Length != volume)
            throw new InvalidDataException("Structure block index count does not match its size.");

        StructurePaletteEntry[] palette = new StructurePaletteEntry[paletteEntries.Value.Count];
        for (int index = 0; index < palette.Length; index++) {
            if (paletteEntries.Value[index] is not CompoundTag block || block.Get<StringTag>("name") is null)
                throw new InvalidDataException($"Block palette entry {index} is invalid.");

            BlockPermutation? permutation = BlockStorage.ReadPermutation(block);
            palette[index] = new StructurePaletteEntry(permutation, permutation is null ? block : null);
        }

        byte width = palette.Length <= byte.MaxValue - 1 ? (byte)1 : palette.Length <= ushort.MaxValue - 1 ? (byte)2 : (byte)4;
        uint voidIndex = width switch { 1 => byte.MaxValue, 2 => ushort.MaxValue, _ => uint.MaxValue };
        byte[] indices = new byte[checked(volume * width)];
        byte[]? secondaryIndices = secondary is null ? null : new byte[indices.Length];
        for (int cell = 0; cell < volume; cell++) {
            WriteIndex(indices, cell, width, primary[cell], palette.Length, voidIndex);
            if (secondaryIndices is not null)
                WriteIndex(secondaryIndices, cell, width, secondary![cell], palette.Length, voidIndex);
        }

        List<StructureBlockActor> actors = [];
        if (paletteTag.Get<CompoundTag>("block_position_data") is { } blockActors) {
            foreach ((string cellText, Tag tag) in blockActors.Tags) {
                if (!int.TryParse(cellText, out int cell) || (uint)cell >= (uint)volume ||
                    tag is not CompoundTag actor || actor.Get<CompoundTag>("block_entity_data") is not { } data)
                    throw new InvalidDataException($"Block actor entry '{cellText}' is invalid.");
                actors.Add(new StructureBlockActor(cell, NbtReader.Clone(data)));
            }
        }

        CompoundTag[] entities = [];
        if (structureTag.Get<ListTag>("entities") is { } entityList) {
            entities = new CompoundTag[entityList.Value.Count];
            for (int index = 0; index < entities.Length; index++) {
                if (entityList.Value[index] is not CompoundTag entity)
                    throw new InvalidDataException("Structure entity data has an invalid type.");
                entities[index] = NbtReader.Clone(entity);
            }
        }

        string identifier = IdentifierFor(root, path);
        return new Structure(identifier, size[0], size[1], size[2], 0, 0, 0, palette, width, indices,
            [.. actors], entities, NbtReader.Clone(rootTag), secondaryIndices);
    }

    private static int[] ReadIntValues(Tag? tag, string name) {
        if (tag is IntArrayTag array) return array.Value;
        if (tag is not ListTag { ElementType: BasaltBE.Nbt.Enums.TagType.Int } list)
            throw new InvalidDataException($"Structure {name} has an invalid type.");

        int[] values = new int[list.Value.Count];
        for (int index = 0; index < values.Length; index++) {
            if (list.Value[index] is not IntTag value)
                throw new InvalidDataException($"Structure {name} has an invalid value at index {index}.");
            values[index] = value.Value;
        }
        return values;
    }

    private static void WriteIndex(byte[] target, int cell, byte width, int index, int paletteLength, uint voidIndex) {
        if (index < -1 || index >= paletteLength)
            throw new InvalidDataException($"Structure block index {cell} is outside the palette.");

        uint value = index == -1 ? voidIndex : (uint)index;
        int offset = cell * width;
        for (int part = 0; part < width; part++) target[offset + part] = (byte)(value >> (part * 8));
    }

    private static string IdentifierFor(string root, string path) {
        string[] parts = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        parts[^1] = Path.GetFileNameWithoutExtension(parts[^1]);
        string identifier = parts.Length == 1 ? $"custom:{parts[0]}" : $"{parts[0]}:{string.Join('/', parts.Skip(1))}";
        identifier = identifier.ToLowerInvariant();
        if (identifier.Any(character => !(char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '_' or '-' or '.' or '/' or ':')))
            throw new InvalidDataException($"Structure path creates an invalid identifier: {identifier}.");
        return identifier;
    }
}
