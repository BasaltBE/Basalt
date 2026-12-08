using System.Text;
using Basalt.Binary;

namespace BasaltBE.Network.Types;

public sealed record ServerAdvertisement {
    private const byte CurrentVersion = 7;

    public required string Name { get; init; }
    public required int Protocol { get; init; }
    public required string Version { get; init; }
    public required string Level { get; init; }
    public int Players { get; init; }
    public int MaxPlayers { get; init; }
    public int GameType { get; init; }
    public bool EditorWorld { get; init; }
    public bool Hardcore { get; init; }
    public bool AcceptsOnlineAuth { get; init; } = true;
    public bool AcceptsSelfSignedAuth { get; init; } = false;
    public string Nonce { get; init; } = "";
    public int ConnectionType { get; init; } = 4;

    public byte[] Encode() {
        int capacity = checked(50 + Encoding.UTF8.GetByteCount(Name) + Encoding.UTF8.GetByteCount(Version) +
            Encoding.UTF8.GetByteCount(Level) + Encoding.UTF8.GetByteCount(Nonce));
        using BinaryStream stream = BinaryStream.Rent(capacity);
        Basalt.Binary.BinaryWriter writer = stream.GetWriter();
        writer.WriteUInt8(CurrentVersion);
        writer.WriteVarString(Name);
        writer.WriteZigZag(Protocol);
        writer.WriteVarString(Version);
        writer.WriteVarString(Level);
        writer.WriteZigZag(Players);
        writer.WriteZigZag(MaxPlayers);
        writer.WriteZigZag(GameType);
        writer.WriteBool(EditorWorld);
        writer.WriteBool(Hardcore);
        writer.WriteBool(AcceptsOnlineAuth);
        writer.WriteBool(AcceptsSelfSignedAuth);
        writer.WriteVarString(Nonce);
        writer.WriteZigZag(ConnectionType);
        return stream.GetProcessedBytes().ToArray();
    }
}
