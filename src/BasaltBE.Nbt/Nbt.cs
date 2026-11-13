using System.Text;
using Basalt.Binary;
using BasaltBE.Nbt.Enums;
using BasaltBE.Nbt.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Nbt;

public static class Nbt {
    public static CompoundTag Clone(CompoundTag tag) {
        ArgumentNullException.ThrowIfNull(tag);
        return (CompoundTag)CloneTag(tag);
    }

    public static bool AreEqual(Tag? left, Tag? right) {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null || left.Type != right.Type) return false;
        if (left.Type != TagType.End && !string.Equals(left.Name, right.Name, StringComparison.Ordinal)) return false;

        return ArePayloadsEqual(left, right);
    }

    internal static Tag CloneTag(Tag tag) {
        Tag clone = tag switch {
            ByteTag value => new ByteTag { Value = value.Value },
            ShortTag value => new ShortTag { Value = value.Value },
            IntTag value => new IntTag { Value = value.Value },
            LongTag value => new LongTag { Value = value.Value },
            FloatTag value => new FloatTag { Value = value.Value },
            DoubleTag value => new DoubleTag { Value = value.Value },
            ByteArrayTag value => new ByteArrayTag { Value = value.Value.Length == 0 ? [] : (byte[])value.Value.Clone() },
            StringTag value => new StringTag { Value = value.Value },
            ListTag value => CloneList(value),
            CompoundTag value => value.CloneContents(),
            IntArrayTag value => new IntArrayTag { Value = value.Value.Length == 0 ? [] : (int[])value.Value.Clone() },
            LongArrayTag value => new LongArrayTag { Value = value.Value.Length == 0 ? [] : (long[])value.Value.Clone() },
            EndTag => new EndTag(),
            _ => throw new ArgumentOutOfRangeException(nameof(tag))
        };

        clone.Name = tag.Name;
        return clone;
    }

    internal static bool ArePayloadsEqual(Tag left, Tag right) => (left, right) switch {
        (ByteTag leftValue, ByteTag rightValue) => leftValue.Value == rightValue.Value,
        (ShortTag leftValue, ShortTag rightValue) => leftValue.Value == rightValue.Value,
        (IntTag leftValue, IntTag rightValue) => leftValue.Value == rightValue.Value,
        (LongTag leftValue, LongTag rightValue) => leftValue.Value == rightValue.Value,
        (FloatTag leftValue, FloatTag rightValue) =>
            BitConverter.SingleToInt32Bits(leftValue.Value) == BitConverter.SingleToInt32Bits(rightValue.Value),
        (DoubleTag leftValue, DoubleTag rightValue) =>
            BitConverter.DoubleToInt64Bits(leftValue.Value) == BitConverter.DoubleToInt64Bits(rightValue.Value),
        (ByteArrayTag leftValue, ByteArrayTag rightValue) => leftValue.Value.AsSpan().SequenceEqual(rightValue.Value),
        (StringTag leftValue, StringTag rightValue) => string.Equals(leftValue.Value, rightValue.Value, StringComparison.Ordinal),
        (ListTag leftValue, ListTag rightValue) => ListPayloadsEqual(leftValue, rightValue),
        (CompoundTag leftValue, CompoundTag rightValue) => leftValue.ContentsEqual(rightValue),
        (IntArrayTag leftValue, IntArrayTag rightValue) => leftValue.Value.AsSpan().SequenceEqual(rightValue.Value),
        (LongArrayTag leftValue, LongArrayTag rightValue) => leftValue.Value.AsSpan().SequenceEqual(rightValue.Value),
        (EndTag, EndTag) => true,
        _ => false
    };

    private static ListTag CloneList(ListTag tag) {
        ListTag clone = new() {
            ElementType = tag.Value.Count == 0 ? tag.ElementType : tag.Value[0].Type,
            Value = new List<Tag>(tag.Value.Count)
        };
        for (int index = 0; index < tag.Value.Count; index++) {
            Tag item = CloneTag(tag.Value[index]);
            item.Name = string.Empty;
            clone.Value.Add(item);
        }

        return clone;
    }

    private static bool ListPayloadsEqual(ListTag left, ListTag right) {
        TagType leftType = left.Value.Count == 0 ? left.ElementType : left.Value[0].Type;
        TagType rightType = right.Value.Count == 0 ? right.ElementType : right.Value[0].Type;
        if (leftType != rightType || left.Value.Count != right.Value.Count) return false;

        for (int index = 0; index < left.Value.Count; index++)
            if (!ArePayloadsEqual(left.Value[index], right.Value[index])) return false;

        return true;
    }

    public static Tag Read(ReadOnlySpan<byte> buffer, ref int offset, Options? options = null) =>
        Read(buffer, ref offset, options, null);

    public static Tag Read(ReadOnlySpan<byte> buffer, ref int offset, Options? options, NbtReadLimits? limits) {
        BinaryReader reader = new(buffer, ref offset);
        return Read(ref reader, options, limits);
    }

    public static Tag Read(BinaryStream stream, Options? options = null) => Read(stream, options, null);

    public static Tag Read(BinaryStream stream, Options? options, NbtReadLimits? limits) {
        ArgumentNullException.ThrowIfNull(stream);
        BinaryReader reader = stream.GetReader();
        return Read(ref reader, options, limits);
    }

    public static Tag Read(ref BinaryReader reader, Options? options = null) => Read(ref reader, options, null);

    public static Tag Read(ref BinaryReader reader, Options? options, NbtReadLimits? limits) {
        options ??= Options.LittleEndian;
        NbtReadContext context = new(limits);
        TagType type = ReadTagType(ref reader);
        if (type == TagType.End) return new EndTag();
        string name = options.HasName ? ReadString(ref reader, options) : string.Empty;
        Tag tag = Read(ref reader, type, options, ref context);
        tag.Name = name;
        return tag;
    }

    internal static Tag Read(ref BinaryReader reader, TagType type, Options options, ref NbtReadContext context) {
        if (context.Limits is not null)
            context.EnterTag();

        Tag tag = type switch {
            TagType.Byte => new ByteTag(),
            TagType.Short => new ShortTag(),
            TagType.Int => new IntTag(),
            TagType.Long => new LongTag(),
            TagType.Float => new FloatTag(),
            TagType.Double => new DoubleTag(),
            TagType.ByteArray => new ByteArrayTag(),
            TagType.String => new StringTag(),
            TagType.List => new ListTag(),
            TagType.Compound => new CompoundTag(),
            TagType.IntArray => new IntArrayTag(),
            TagType.LongArray => new LongArrayTag(),
            _ => throw new InvalidDataException($"Unknown NBT tag type {(byte)type}.")
        };
        if (context.Limits is null) {
            tag.Read(ref reader, options, ref context);
        }
        else {
            try {
                tag.Read(ref reader, options, ref context);
            }
            finally {
                context.ExitTag();
            }
        }
        return tag;
    }

    public static void Write(Tag tag, Span<byte> buffer, ref int offset, Options? options = null) {
        BinaryWriter writer = new(buffer, ref offset);
        Write(tag, ref writer, options);
    }

    public static void Write(BinaryStream stream, Tag tag, Options? options = null) {
        ArgumentNullException.ThrowIfNull(stream);
        BinaryWriter writer = stream.GetWriter();
        Write(tag, ref writer, options);
    }

    public static void Write(Tag tag, ref BinaryWriter writer, Options? options = null) {
        ArgumentNullException.ThrowIfNull(tag);
        options ??= Options.LittleEndian;
        writer.WriteUInt8((byte)tag.Type);
        if (tag.Type == TagType.End) return;
        if (options.HasName) WriteString(ref writer, tag.Name, options);
        Write(ref writer, tag, options);
    }

    internal static void Write(ref BinaryWriter writer, Tag tag, Options options) => tag.Write(ref writer, options);

    internal static int GetStringSize(string value, Options options) {
        int length = Encoding.UTF8.GetByteCount(value);
        if (length > 16 * 1024 * 1024)
            throw new InvalidDataException("NBT string length is invalid.");

        return checked((options.StringLengthVarInt ? GetVarUIntSize((uint)length) : sizeof(ushort)) + length);
    }

    internal static int GetLengthSize(int length, Options options) {
        if (length < 0 || length > 16 * 1024 * 1024)
            throw new InvalidDataException("NBT collection length is invalid.");

        return options.VarInt ? GetVarIntSize(length) : sizeof(int);
    }

    internal static int GetVarUIntSize(uint value) =>
        value < 1u << 7 ? 1 : value < 1u << 14 ? 2 : value < 1u << 21 ? 3 : value < 1u << 28 ? 4 : 5;

    internal static int GetVarIntSize(int value) =>
        GetVarUIntSize(unchecked((uint)((value << 1) ^ (value >> 31))));

    internal static int GetVarIntSize(long value) {
        ulong encoded = unchecked((ulong)((value << 1) ^ (value >> 63)));
        return encoded < 1UL << 7 ? 1 : encoded < 1UL << 14 ? 2 : encoded < 1UL << 21 ? 3 :
            encoded < 1UL << 28 ? 4 : encoded < 1UL << 35 ? 5 : encoded < 1UL << 42 ? 6 :
            encoded < 1UL << 49 ? 7 : encoded < 1UL << 56 ? 8 : encoded < 1UL << 63 ? 9 : 10;
    }

    internal static TagType ReadTagType(ref BinaryReader reader) {
        byte type = reader.ReadUInt8();
        if (type > (byte)TagType.LongArray) throw new InvalidDataException($"Unknown NBT tag type {type}.");
        return (TagType)type;
    }

    internal static int ReadLength(ref BinaryReader reader, Options options) {
        int length = options.VarInt ? reader.ReadZigZag() : reader.ReadInt32(options.ByteOrder == ByteOrder.LittleEndian);
        if (length < 0 || length > 16 * 1024 * 1024) throw new InvalidDataException("NBT collection length is invalid.");
        return length;
    }

    internal static void WriteLength(ref BinaryWriter writer, int length, Options options) {
        if (length < 0 || length > 16 * 1024 * 1024) throw new InvalidDataException("NBT collection length is invalid.");
        if (options.VarInt) writer.WriteZigZag(length);
        else writer.WriteInt32(length, options.ByteOrder == ByteOrder.LittleEndian);
    }

    internal static string ReadString(ref BinaryReader reader, Options options) {
        string value = options.StringLengthVarInt ? reader.ReadVarString() : reader.ReadString16(options.ByteOrder == ByteOrder.LittleEndian);
        if (value.Length > 16 * 1024 * 1024) throw new InvalidDataException("NBT string length is invalid.");
        return value;
    }

    internal static void WriteString(ref BinaryWriter writer, string value, Options options) {
        if (Encoding.UTF8.GetByteCount(value) > 16 * 1024 * 1024) throw new InvalidDataException("NBT string length is invalid.");
        if (options.StringLengthVarInt) writer.WriteVarString(value);
        else writer.WriteString16(value, options.ByteOrder == ByteOrder.LittleEndian);
    }

    internal static byte[] ReadBytes(ref BinaryReader reader, int length) => reader.ReadBytes(length).ToArray();
}
