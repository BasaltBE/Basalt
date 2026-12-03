using BasaltBE.Basalt.Blocks;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class WeavingEffect() : Effect("minecraft:weaving", 33) {
    internal static void OnDeath(Entity entity) {
        if (entity.SpawnedDimension is not { } dimension ||
            BlockPalette.FindDefaultPermutation("minecraft:web") is not { } web)
            return;

        int centerX = (int)MathF.Floor(entity.Position.X);
        int centerY = (int)MathF.Floor(entity.Position.Y);
        int centerZ = (int)MathF.Floor(entity.Position.Z);
        int count = Random.Shared.Next(2, 4);
        for (int attempt = 0; attempt < 15 && count > 0; attempt++) {
            int x = centerX + Random.Shared.Next(-1, 2);
            int y = centerY + Random.Shared.Next(-1, 2);
            int z = centerZ + Random.Shared.Next(-1, 2);
            if (y <= dimension.MinimumY || y >= dimension.MaximumY ||
                dimension.GetChunk(x >> 4, z >> 4) is null ||
                dimension.GetPermutation(x, y, z).Identifier != "minecraft:air" ||
                !dimension.GetPermutation(x, y - 1, z).GetCollisionInfo().Solid ||
                !dimension.SetPermutation(x, y, z, web))
                continue;

            dimension.BroadcastBlockUpdate(x, y, z, web);
            dimension.UpdateNeighbors(x, y, z);
            count--;
        }
    }
}
