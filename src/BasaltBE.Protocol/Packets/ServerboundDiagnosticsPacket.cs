using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(315)]
public sealed class ServerboundDiagnosticsPacket : DataPacket {
    public float AverageFps;
    public float AverageServerSimTickTimeMs;
    public float AverageClientSimTickTimeMs;
    public float AverageBeginFrameTimeMs;
    public float AverageInputTimeMs;
    public float AverageRenderTimeMs;
    public float AverageEndFrameTimeMs;
    public float AverageRemainderTimePercent;
    public float AverageUnaccountedTimePercent;
    public MemoryCategoryCounter[] MemoryCategories = [];
    public EntityDiagnosticTimingInfo[] Entities = [];
    public SystemDiagnosticTimingInfo[] Systems = [];
    public SystemCategory[]? Categories;
    public ScopeDataSummary[] WhiskerScopes = [];

    public override void Deserialize(ref BinaryReader reader) {
        AverageFps = reader.ReadF32(true);
        AverageServerSimTickTimeMs = reader.ReadF32(true);
        AverageClientSimTickTimeMs = reader.ReadF32(true);
        AverageBeginFrameTimeMs = reader.ReadF32(true);
        AverageInputTimeMs = reader.ReadF32(true);
        AverageRenderTimeMs = reader.ReadF32(true);
        AverageEndFrameTimeMs = reader.ReadF32(true);
        AverageRemainderTimePercent = reader.ReadF32(true);
        AverageUnaccountedTimePercent = reader.ReadF32(true);
        uint memoryCategoriesCount = reader.ReadVarUInt();
        if (memoryCategoriesCount > 111 || memoryCategoriesCount > reader.Remaining) throw new InvalidDataException("Invalid MemoryCategories count.");
        MemoryCategories = new MemoryCategoryCounter[memoryCategoriesCount];
        for (int i = 0; i < MemoryCategories.Length; i++) {
            MemoryCategories[i] = new();
            MemoryCategories[i].Read(ref reader);
        }
        uint entitiesCount = reader.ReadVarUInt();
        if (entitiesCount > reader.Remaining) throw new InvalidDataException("Invalid Entities count.");
        Entities = new EntityDiagnosticTimingInfo[entitiesCount];
        for (int i = 0; i < Entities.Length; i++) {
            Entities[i] = new();
            Entities[i].Read(ref reader);
        }
        uint systemsCount = reader.ReadVarUInt();
        if (systemsCount > reader.Remaining) throw new InvalidDataException("Invalid Systems count.");
        Systems = new SystemDiagnosticTimingInfo[systemsCount];
        for (int i = 0; i < Systems.Length; i++) {
            Systems[i] = new();
            Systems[i].Read(ref reader);
        }
        Categories = null;
        if (reader.ReadBool()) {
            uint categoriesCount = reader.ReadVarUInt();
            if (categoriesCount > reader.Remaining) throw new InvalidDataException("Invalid Categories count.");
            Categories = new SystemCategory[categoriesCount];
            for (int i = 0; i < Categories.Length; i++) {
                Categories[i] = new();
                Categories[i].Read(ref reader);
            }
        }
        uint whiskerScopesCount = reader.ReadVarUInt();
        if (whiskerScopesCount > 33 || whiskerScopesCount > reader.Remaining) throw new InvalidDataException("Invalid WhiskerScopes count.");
        WhiskerScopes = new ScopeDataSummary[whiskerScopesCount];
        for (int i = 0; i < WhiskerScopes.Length; i++) {
            WhiskerScopes[i] = new();
            WhiskerScopes[i].Read(ref reader);
        }
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteF32(AverageFps, true);
        writer.WriteF32(AverageServerSimTickTimeMs, true);
        writer.WriteF32(AverageClientSimTickTimeMs, true);
        writer.WriteF32(AverageBeginFrameTimeMs, true);
        writer.WriteF32(AverageInputTimeMs, true);
        writer.WriteF32(AverageRenderTimeMs, true);
        writer.WriteF32(AverageEndFrameTimeMs, true);
        writer.WriteF32(AverageRemainderTimePercent, true);
        writer.WriteF32(AverageUnaccountedTimePercent, true);
        if (MemoryCategories.Length > 111) throw new InvalidDataException("Invalid MemoryCategories count.");
        writer.WriteVarUInt((uint)MemoryCategories.Length);
        foreach (MemoryCategoryCounter item in MemoryCategories) item.Write(ref writer);
        writer.WriteVarUInt((uint)Entities.Length);
        foreach (EntityDiagnosticTimingInfo item in Entities) item.Write(ref writer);
        writer.WriteVarUInt((uint)Systems.Length);
        foreach (SystemDiagnosticTimingInfo item in Systems) item.Write(ref writer);
        writer.WriteBool(Categories is not null);
        if (Categories is not null) {
            writer.WriteVarUInt((uint)Categories.Length);
            foreach (SystemCategory item in Categories) item.Write(ref writer);
        }
        if (WhiskerScopes.Length > 33) throw new InvalidDataException("Invalid WhiskerScopes count.");
        writer.WriteVarUInt((uint)WhiskerScopes.Length);
        foreach (ScopeDataSummary item in WhiskerScopes) item.Write(ref writer);
    }
}
