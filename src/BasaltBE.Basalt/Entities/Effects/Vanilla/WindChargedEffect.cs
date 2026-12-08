using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class WindChargedEffect() : Effect("minecraft:wind_charged", 32) {
    internal static void OnDeath(Entity entity) {
        if (entity.SpawnedDimension is { } dimension)
            ProjectileTrait.EmitWindBurst(dimension, entity, Random.Shared.NextSingle() * 2 + 3);
    }
}
