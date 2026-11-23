using Basalt.Binary;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public abstract class ScorePacketEntry : DataType {
    public abstract ScorePacketEntryAction Action { get; }

    public static ScorePacketEntry ReadEntry(ref BinaryReader reader) {
        uint discriminator = reader.ReadVarUInt();
        ScorePacketEntryAction action = (ScorePacketEntryAction)discriminator;
        ScorePacketEntry entry = action switch {
            ScorePacketEntryAction.Remove => new RemoveScoreEntry(),
            ScorePacketEntryAction.ChangePlayer => new ChangePlayerScoreEntry(),
            ScorePacketEntryAction.ChangeEntity => new ChangeEntityScoreEntry(),
            ScorePacketEntryAction.ChangeFakePlayer => new ChangeFakePlayerScoreEntry(),
            _ => throw new InvalidDataException($"Unknown score packet entry action {(uint)action}.")
        };
        if (!string.Equals(reader.ReadVarString(), action.ToString(), StringComparison.Ordinal))
            throw new InvalidDataException($"Score packet entry action does not match discriminator {discriminator}.");

        entry.Read(ref reader);
        return entry;
    }

    public void WriteEntry(ref BinaryWriter writer) {
        writer.WriteVarUInt((uint)Action);
        writer.WriteVarString(Action.ToString());
        Write(ref writer);
    }
}
