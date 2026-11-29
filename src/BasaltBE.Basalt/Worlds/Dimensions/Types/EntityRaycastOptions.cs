using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Worlds.Dimensions.Types;

public sealed class EntityRaycastOptions
{
    public const float DefaultMaxDistance = 16;

    public float MaxDistance = DefaultMaxDistance;
    public bool IgnoreBlockCollision;
    public bool IncludeLiquidBlocks;
    public bool IncludePassableBlocks;
    public int BlockLayer;

    public string? Type;
    public IReadOnlyList<string>? ExcludeTypes;
    public IReadOnlyList<string>? Families;
    public IReadOnlyList<string>? ExcludeFamilies;
    public string? Name;
    public IReadOnlyList<string>? ExcludeNames;
    public GameType? GameType;
    public IReadOnlyList<GameType>? ExcludeGameTypes;
    public Entity? IgnoredEntity;
    public Predicate<Entity>? Filter;

    internal bool Matches(Entity entity, Entity? excluded)
    {
        if (entity.Dead || entity.Type is null ||
            ReferenceEquals(entity, IgnoredEntity) ||
            ReferenceEquals(entity, excluded) ||
            entity is Player { Spawned: false } or Player { Disposed: true })
            return false;

        if (Type is not null && !string.Equals(entity.Type.Identifier, Type, StringComparison.Ordinal))
            return false;
        if (ContainsString(ExcludeTypes, entity.Type.Identifier, StringComparison.Ordinal))
            return false;

        if (Families is { Count: > 0 })
        {
            for (int index = 0; index < Families.Count; index++)
            {
                if (Array.IndexOf(entity.Type.Families, Families[index]) < 0) return false;
            }
        }

        if (ExcludeFamilies is { Count: > 0 })
        {
            for (int index = 0; index < ExcludeFamilies.Count; index++)
            {
                if (Array.IndexOf(entity.Type.Families, ExcludeFamilies[index]) >= 0) return false;
            }
        }

        string? entityName = entity is Player namedPlayer ? namedPlayer.Username : entity.Flags.NameTag;
        if (Name is not null && !string.Equals(entityName, Name, StringComparison.OrdinalIgnoreCase))
            return false;
        if (entityName is not null && ContainsString(ExcludeNames, entityName, StringComparison.OrdinalIgnoreCase))
            return false;

        if (GameType is { } requiredGameType &&
            (entity is not Player gameTypePlayer || gameTypePlayer.GameType != requiredGameType))
            return false;

        if (ExcludeGameTypes is { Count: > 0 } && entity is Player excludedPlayer)
        {
            for (int index = 0; index < ExcludeGameTypes.Count; index++)
            {
                if (ExcludeGameTypes[index] == excludedPlayer.GameType) return false;
            }
        }

        return Filter is null || Filter(entity);
    }

    static bool ContainsString(IReadOnlyList<string>? values, string target, StringComparison comparison)
    {
        if (values is null) return false;
        for (int index = 0; index < values.Count; index++)
        {
            if (string.Equals(values[index], target, comparison)) return true;
        }

        return false;
    }
}
