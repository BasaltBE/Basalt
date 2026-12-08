using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class CameraAimAssistPresetDefinition : DataType {
    public string Identifier = string.Empty;
    public CameraAimAssistPresetExclusions Exclusions = new();
    public string[] LiquidTargets = [];
    public Dictionary<string, string> ItemSettings = new(StringComparer.Ordinal);
    public string? DefaultItemSettings;
    public string? HandSettings;

    public override void Read(ref BinaryReader reader) {
        Identifier = reader.ReadVarString();
        Exclusions.Read(ref reader);

        uint liquidTargetsCount = reader.ReadVarUInt();
        if (liquidTargetsCount > reader.Remaining) throw new InvalidDataException("Invalid LiquidTargets count.");

        LiquidTargets = new string[liquidTargetsCount];
        for (int i = 0; i < LiquidTargets.Length; i++) LiquidTargets[i] = reader.ReadVarString();

        uint itemSettingsCount = reader.ReadVarUInt();
        if (itemSettingsCount > reader.Remaining) throw new InvalidDataException("Invalid ItemSettings count.");

        ItemSettings = new((int)itemSettingsCount, StringComparer.Ordinal);
        for (int i = 0; i < itemSettingsCount; i++) {
            string item = reader.ReadVarString();
            string settings = reader.ReadVarString();
            ItemSettings.Add(item, settings);
        }

        DefaultItemSettings = reader.ReadBool() ? reader.ReadVarString() : null;
        HandSettings = reader.ReadBool() ? reader.ReadVarString() : null;
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(Identifier);
        Exclusions.Write(ref writer);

        writer.WriteVarUInt((uint)LiquidTargets.Length);
        foreach (string liquid in LiquidTargets) writer.WriteVarString(liquid);

        writer.WriteVarUInt((uint)ItemSettings.Count);
        foreach ((string item, string settings) in ItemSettings) {
            writer.WriteVarString(item);
            writer.WriteVarString(settings);
        }

        writer.WriteBool(DefaultItemSettings is not null);
        if (DefaultItemSettings is string defaultSettings) writer.WriteVarString(defaultSettings);

        writer.WriteBool(HandSettings is not null);
        if (HandSettings is string handSettings) writer.WriteVarString(handSettings);
    }
}
