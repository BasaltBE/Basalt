using BasaltBE.Basalt.Entities.Types;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class InfestedEffect() : Effect("minecraft:infested", 35) {
    internal static void OnHurt(Entity entity) {
        if (entity.SpawnedDimension is not { } dimension || Random.Shared.Next(10) != 0 ||
            EntityPalette.Find("minecraft:silverfish") is not { } type)
            return;

        int count = Random.Shared.Next(1, 3);
        for (int i = 0; i < count; i++) {
            Entity silverfish = new(type);
            silverfish.Position.X = entity.Position.X;
            silverfish.Position.Y = entity.Position.Y + entity.GetCollisionHeight() * 0.5f;
            silverfish.Position.Z = entity.Position.Z;
            silverfish.Rotation.Y = Random.Shared.NextSingle() * 360;
            silverfish.Spawn(dimension);
        }
    }
}
