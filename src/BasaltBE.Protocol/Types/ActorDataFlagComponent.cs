using System.Numerics;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class ActorDataFlagComponent : DataType {
    public const int FlagCount = 133;
    public BigInteger Flags;

    public override void Read(ref BinaryReader reader) {
        BigInteger flags = BigInteger.Zero;
        for (int bit = 0; bit < FlagCount; bit += 7) {
            byte current = reader.ReadUInt8();
            flags |= (BigInteger)(current & 0x7F) << bit;
            if ((current & 0x80) != 0) continue;

            Flags = flags;
            return;
        }

        throw new InvalidDataException("Actor flag bitset exceeds 133 bits.");
    }

    public override void Write(ref BinaryWriter writer) {
        if (Flags.Sign < 0 || Flags.GetBitLength() > FlagCount)
            throw new InvalidDataException("Actor flag bitset exceeds 133 bits.");

        BigInteger remaining = Flags;
        while (remaining > 0x7F) {
            writer.WriteUInt8((byte)((remaining & 0x7F) | 0x80));
            remaining >>= 7;
        }

        writer.WriteUInt8((byte)remaining);
    }
}
