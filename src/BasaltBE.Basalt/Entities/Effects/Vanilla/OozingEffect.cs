using BasaltBE.Basalt.Entities.Types;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class OozingEffect() : Effect("minecraft:oozing", 34) {
    internal static void OnDeath(Entity entity) {
        if (entity.SpawnedDimension is not { } dimension || EntityPalette.Find("minecraft:slime") is not { } type) return;

        for (int i = 0; i < 2; i++) {
            Entity slime = new(type);
            slime.Position.X = entity.Position.X;
            slime.Position.Y = entity.Position.Y + 0.5f;
            slime.Position.Z = entity.Position.Z;
            slime.Rotation.Y = Random.Shared.NextSingle() * 360;
            slime.Spawn(dimension);
        }
    }
}
