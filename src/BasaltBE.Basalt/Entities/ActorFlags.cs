using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using BasaltBE.Nbt.Types;

namespace BasaltBE.Basalt.Entities;

[Warmup]
public sealed class ActorFlags {
    private static readonly (string Name, ActorFlag Flag)[] persistentFlags = [
        ("IsBaby", ActorFlag.Baby),
        ("IsAngry", ActorFlag.Angry),
        ("IsTamed", ActorFlag.Tamed),
        ("IsOrphaned", ActorFlag.Orphaned),
        ("IsIllagerCaptain", ActorFlag.IllagerCaptain),
        ("IsTrusting", ActorFlag.Trusting),
        ("Saddled", ActorFlag.Saddled),
        ("Sheared", ActorFlag.Sheared),
        ("Chested", ActorFlag.Chested),
        ("ShowBottom", ActorFlag.ShowBottom),
        ("Sitting", ActorFlag.Sitting),
        ("CustomNameVisible", ActorFlag.AlwaysShowName)
    ];

    private UInt128 value;
    short? airSupply;
    short maximumAirSupply;
    float? scale;
    internal short? PotionAuxValue;
    internal long? OwnerUniqueId;
    internal int PotionColor;
    internal float? AreaEffectCloudRadius;
    internal int AreaEffectCloudDuration;
    internal int AreaEffectCloudParticle;
    internal int AreaEffectCloudWait;
    internal float? FreezingEffectStrength;
    internal float? CollisionWidth;
    internal float CollisionHeight;
    public bool Dirty;
    private string? nameTag;
    public string? NameTag => nameTag;

    public void SetNameTag(string name) {
        if (nameTag == name) return;
        nameTag = name;
        Set(ActorFlag.CanShowName, name.Length != 0);
        Set(ActorFlag.AlwaysShowName, name.Length != 0);
        Dirty = true;
    }

    internal void Read(CompoundTag tag) {
        foreach ((string name, ActorFlag flag) in persistentFlags) {
            if (tag.Get<ByteTag>(name) is { } saved) Set(flag, saved.Value != 0);
        }
    }

    internal void Write(CompoundTag tag) {
        foreach ((string name, ActorFlag flag) in persistentFlags)
            tag.Add(name, new ByteTag { Value = Get(flag) ? (byte)1 : (byte)0 });
    }

    internal void SetAirSupply(short supply, short maximum) {
        Dirty |= airSupply != supply || maximumAirSupply != maximum;
        airSupply = supply;
        maximumAirSupply = maximum;
    }

    internal void SetScale(float value) {
        Dirty |= scale != value;
        scale = value;
    }

    public bool Get(ActorFlag flag) {
        int index = (int)flag;
        if ((uint)index >= 127) throw new ArgumentOutOfRangeException(nameof(flag));
        return (value & ((UInt128)1 << index)) != 0;
    }

    internal bool Set(ActorFlag flag, bool enabled) {
        int index = (int)flag;
        if ((uint)index >= 127) throw new ArgumentOutOfRangeException(nameof(flag));

        UInt128 mask = (UInt128)1 << index;
        bool changed = ((value & mask) != 0) != enabled;
        if (enabled) value |= mask;
        else value &= ~mask;
        Dirty |= changed;
        return changed;
    }

    internal SetActorDataPacket CreateUpdate(ulong runtimeId, ulong tick = 0) {
        Dirty = false;
        return new SetActorDataPacket {
            ActorRuntimeId = runtimeId,
            Tick = tick,
            ActorData = CreateSnapshot()
        };
    }

    internal ActorDataItem[] CreateSnapshot() {
        int baseLength = (airSupply.HasValue ? 5 : 3) + (CollisionWidth.HasValue ? 2 : 0);
        int extraLength = (nameTag is null ? 0 : 1) + (PotionAuxValue.HasValue ? 1 : 0) +
            (AreaEffectCloudRadius.HasValue ? 5 : 0) + (FreezingEffectStrength.HasValue ? 1 : 0) +
            (OwnerUniqueId.HasValue ? 1 : 0);
        ActorDataItem[] data = new ActorDataItem[baseLength + (scale.HasValue ? 1 : 0) + extraLength];
        data[0] = new() { Id = (uint)ActorDataId.Reserved0, Type = DataItemType.Int64, Value = unchecked((long)(ulong)value) };
        data[1] = new() { Id = (uint)ActorDataId.AlwaysShowNameTag, Type = DataItemType.Byte, Value = (sbyte)(Get(ActorFlag.AlwaysShowName) ? 1 : 0) };
        data[2] = new() { Id = (uint)ActorDataId.Reserved092, Type = DataItemType.Int64, Value = unchecked((long)(ulong)(value >> 64)) };
        if (airSupply is short supply) {
            data[3] = new() { Id = (uint)ActorDataId.AirSupply, Type = DataItemType.Short, Value = supply };
            data[4] = new() { Id = (uint)ActorDataId.MaxAirSupply, Type = DataItemType.Short, Value = maximumAirSupply };
        }
        if (CollisionWidth is float width) {
            int collisionIndex = airSupply.HasValue ? 5 : 3;
            data[collisionIndex] = new() { Id = (uint)ActorDataId.BoundingBoxWidth, Type = DataItemType.Float, Value = width };
            data[collisionIndex + 1] = new() { Id = (uint)ActorDataId.BoundingBoxHeight, Type = DataItemType.Float, Value = CollisionHeight };
        }
        if (scale is float entityScale)
            data[baseLength++] = new() { Id = (uint)ActorDataId.Scale, Type = DataItemType.Float, Value = entityScale };
        if (nameTag is { } name)
            data[baseLength++] = new() { Id = (uint)ActorDataId.NameTag, Type = DataItemType.String, Value = name };
        if (PotionAuxValue is short potion)
            data[baseLength++] = new() { Id = (uint)ActorDataId.PotionAuxValue, Type = DataItemType.Short, Value = potion };
        if (OwnerUniqueId is long owner)
            data[baseLength++] = new() { Id = (uint)ActorDataId.Owner, Type = DataItemType.Int64, Value = owner };

        if (AreaEffectCloudRadius is float radius) {
            data[baseLength++] = new() { Id = (uint)ActorDataId.PotionColor, Type = DataItemType.Int, Value = PotionColor };
            data[baseLength++] = new() { Id = (uint)ActorDataId.AreaEffectCloudRadius, Type = DataItemType.Float, Value = radius };
            data[baseLength++] = new() { Id = (uint)ActorDataId.AreaEffectCloudWaiting, Type = DataItemType.Int, Value = AreaEffectCloudWait };
            data[baseLength++] = new() { Id = (uint)ActorDataId.AreaEffectCloudParticle, Type = DataItemType.Int, Value = AreaEffectCloudParticle };
            data[baseLength++] = new() { Id = (uint)ActorDataId.AreaEffectCloudDuration, Type = DataItemType.Int, Value = AreaEffectCloudDuration };
        }
        if (FreezingEffectStrength is float freezing)
            data[baseLength] = new() { Id = (uint)ActorDataId.FreezingEffectStrength, Type = DataItemType.Float, Value = freezing };

        return data;
    }
}
