using System.Security.Cryptography;
using System.Text;
using Basalt.Binary;
using BasaltBE.Network.Enums;

namespace BasaltBE.Network.Packets;

internal sealed record DiscoveryPacket(DiscoveryPacketType Type, ulong SenderId, ulong RecipientId, byte[] Data) {
    public const int MaximumDatagramLength = 65_507;

    private const int MacLength = 32;
    private const int BlockLength = 16;
    private const int HeaderLength = 18;
    private static readonly byte[] ApplicationKey = CreateKey(0xDEADBEEF);

    public byte[] Encode(ulong applicationId = 0xDEADBEEF) {
        int contentLength = Type switch {
            DiscoveryPacketType.Request => 0,
            DiscoveryPacketType.Response => checked(Data.Length * 2 + sizeof(uint)),
            DiscoveryPacketType.Message => checked(Data.Length + sizeof(ulong) + sizeof(uint)),
            _ => throw new ArgumentOutOfRangeException(nameof(Type))
        };
        int plainLength = checked(sizeof(ushort) + HeaderLength + contentLength);
        int paddedLength = checked((plainLength / BlockLength + 1) * BlockLength);
        if (MacLength + paddedLength > MaximumDatagramLength || plainLength > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(Data), "Discovery packet is too large.");

        byte[] plaintext = new byte[paddedLength];
        using BinaryStream stream = new(plaintext.AsMemory(0, plainLength));
        Basalt.Binary.BinaryWriter writer = stream.GetWriter();
        writer.WriteUInt16((ushort)plainLength, littleEndian: true);
        writer.WriteUInt16((ushort)Type, littleEndian: true);
        writer.WriteUInt64(SenderId, littleEndian: true);
        writer.WriteUInt64(0, littleEndian: true);
        if (Type == DiscoveryPacketType.Response) {
            string hex = Convert.ToHexString(Data);
            byte[] encodedHex = Encoding.ASCII.GetBytes(hex);
            writer.WriteUInt32((uint)encodedHex.Length, littleEndian: true);
            writer.WriteBytes(encodedHex);
        } else if (Type == DiscoveryPacketType.Message) {
            writer.WriteUInt64(RecipientId, littleEndian: true);
            writer.WriteUInt32((uint)Data.Length, littleEndian: true);
            writer.WriteBytes(Data);
        }

        plaintext.AsSpan(plainLength).Fill((byte)(paddedLength - plainLength));
        byte[] output = new byte[MacLength + paddedLength];
        byte[] key = applicationId == 0xDEADBEEF ? ApplicationKey : CreateKey(applicationId);
        HMACSHA256.HashData(key, plaintext.AsSpan(0, plainLength), output.AsSpan(0, MacLength));
        using Aes aes = Aes.Create();
        aes.Key = key;
        aes.EncryptEcb(plaintext, output.AsSpan(MacLength), PaddingMode.None);
        return output;
    }

    public static DiscoveryPacket? Decode(ReadOnlySpan<byte> datagram, ulong applicationId = 0xDEADBEEF) {
        if (datagram.Length < MacLength + BlockLength || datagram.Length > MaximumDatagramLength ||
            (datagram.Length - MacLength) % BlockLength != 0)
            return null;

        byte[] plaintext = new byte[datagram.Length - MacLength];
        byte[] key = applicationId == 0xDEADBEEF ? ApplicationKey : CreateKey(applicationId);
        using (Aes aes = Aes.Create()) {
            aes.Key = key;
            aes.DecryptEcb(datagram[MacLength..], plaintext, PaddingMode.None);
        }
        int padding = plaintext[^1];
        if (padding is < 1 or > BlockLength || padding > plaintext.Length ||
            !IsUniform(plaintext.AsSpan(plaintext.Length - padding), (byte)padding))
            return null;

        int plainLength = plaintext.Length - padding;
        ReadOnlySpan<byte> body = plaintext.AsSpan(0, plainLength);
        Span<byte> expectedMac = stackalloc byte[MacLength];
        HMACSHA256.HashData(key, body, expectedMac);
        if (!CryptographicOperations.FixedTimeEquals(expectedMac, datagram[..MacLength]) ||
            body.Length < sizeof(ushort) + HeaderLength)
            return null;

        try {
            int offset = 0;
            Basalt.Binary.BinaryReader reader = new(body, ref offset);
            if (reader.ReadUInt16(littleEndian: true) != body.Length) return null;
            ushort rawType = reader.ReadUInt16(littleEndian: true);
            if (rawType > (ushort)DiscoveryPacketType.Message) return null;
            DiscoveryPacketType type = (DiscoveryPacketType)rawType;
            ulong senderId = reader.ReadUInt64(littleEndian: true);
            reader.ReadUInt64(littleEndian: true);
            ReadOnlySpan<byte> content = reader.GetRemainingBytes();
            ulong recipientId = 0;
            byte[] data = [];

            if (type == DiscoveryPacketType.Response) {
                if (content.Length < sizeof(uint)) return null;
                offset = 0;
                Basalt.Binary.BinaryReader contentReader = new(content, ref offset);
                uint hexLength = contentReader.ReadUInt32(littleEndian: true);
                if (hexLength != contentReader.Remaining || (hexLength & 1) != 0) return null;
                data = Convert.FromHexString(Encoding.ASCII.GetString(contentReader.ReadBytes((int)hexLength)));
            } else if (type == DiscoveryPacketType.Message) {
                if (content.Length < sizeof(ulong) + sizeof(uint)) return null;
                offset = 0;
                Basalt.Binary.BinaryReader contentReader = new(content, ref offset);
                recipientId = contentReader.ReadUInt64(littleEndian: true);
                uint length = contentReader.ReadUInt32(littleEndian: true);
                if (length != contentReader.Remaining) return null;
                data = contentReader.ReadBytes((int)length).ToArray();
            } else if (!content.IsEmpty) {
                return null;
            }

            return new DiscoveryPacket(type, senderId, recipientId, data);
        } catch (ArgumentOutOfRangeException) {
            return null;
        } catch (FormatException) {
            return null;
        }
    }

    private static byte[] CreateKey(ulong applicationId) {
        Span<byte> id = stackalloc byte[sizeof(ulong)];
        int offset = 0;
        Basalt.Binary.BinaryWriter writer = new(id, ref offset);
        writer.WriteUInt64(applicationId, littleEndian: true);
        return SHA256.HashData(id);
    }

    private static bool IsUniform(ReadOnlySpan<byte> value, byte expected) {
        foreach (byte item in value)
            if (item != expected) return false;
        return true;
    }
}
