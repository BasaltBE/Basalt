using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.BlockActors;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Items.Traits;

internal sealed class SpawnEggTrait : ItemTrait {
    internal static readonly SpawnEggTrait Instance = new();

    private SpawnEggTrait() { }

    internal override bool? BeforeBlockInteraction(
        Player player, Container inventory, ItemStack item, BlockPermutation clicked, BlockPos position, byte face, int slot
    ) {
        if (ResolveType(item) is not { } type) return null;

        Dimension dimension = player.Dimension;
        int x = position.X;
        int y = position.Y;
        int z = position.Z;
        if (dimension.GetChunk(x >> 4, z >> 4) is not { } chunk) return false;

        var spawner = dimension.GetBlockActor(chunk, x & 15, y, z & 15) as MobSpawnerBlockActor;
        if (clicked.Identifier != "minecraft:mob_spawner" && spawner is not { Configurable: true }) return null;

        if (!player.Abilities.Get(PlayerAbility.Build) || type.Summonable == false || type.Identifier == "minecraft:player" ||
            !ApproveUse(player, item) || !ReferenceEquals(inventory.GetItem(slot), item)) {
            if (!player.Disposed) inventory.UpdateSlot(slot);
            return false;
        }
        if (player.Dimension != dimension || dimension.GetLoadedPermutation(x, y, z) != clicked) {
            inventory.UpdateSlot(slot);
            return false;
        }

        spawner = dimension.GetBlockActor(chunk, x & 15, y, z & 15) as MobSpawnerBlockActor;
        spawner ??= dimension.PlaceBlockActor(x, y, z, clicked.Identifier, null, face) as MobSpawnerBlockActor;
        if (spawner is null || !spawner.CanSetSpawnType(player, type)) {
            inventory.UpdateSlot(slot);
            return false;
        }

        if (!player.Abilities.Get(PlayerAbility.InstantBuild)) item.DecrementStack();
        inventory.UpdateSlot(slot);
        spawner.SetSpawnType(type);
        return true;
    }

    internal override bool? UseOnBlock(
        Player player, Container inventory, ItemStack item, BlockPos position, byte face, int slot
    ) {
        if (ResolveType(item) is not { } type) return null;
        if (!player.Abilities.Get(PlayerAbility.Build)) return false;

        (int dx, int dy, int dz) = BlockDirections.OffsetByFace[face];
        int x = position.X + dx;
        int y = position.Y + dy;
        int z = position.Z + dz;
        Dimension dimension = player.Dimension;
        if (y < dimension.MinimumY || y + (type.PropertiesPayload?.Components.CollisionBox?.Height ?? 1.8) > dimension.MaximumY + 1 ||
            dimension.GetLoadedPermutation(x, y, z) is not { } target || !BlockPalette.Replaceable(target) ||
            !ApproveUse(player, item) || player.Dimension != dimension ||
            !ReferenceEquals(inventory.GetItem(slot), item))
            return false;

        Spawn(type, dimension, x, y, z);
        if (!player.Abilities.Get(PlayerAbility.InstantBuild)) item.DecrementStack();
        inventory.UpdateSlot(slot);
        return true;
    }

    internal override bool? Dispense(ItemStack item, Dimension dimension, int x, int y, int z) {
        if (ResolveType(item) is not { } type) return null;
        if (dimension.GetLoadedPermutation(x, y, z) is not { } target || BlockPalette.FindType(target.Identifier)?.Solid == true)
            return false;

        Spawn(type, dimension, x, y, z);
        return true;
    }

    private static EntityType? ResolveType(ItemStack item) =>
        item.Type.PropertiesPayload.EntityPlacer?.GetValueOrDefault("entity") is { } identifier
            ? EntityPalette.Find(identifier)
            : null;

    private static bool ApproveUse(Player player, ItemStack item) {
        var events = player.Network.Server.Events;
        if (!events.HasSubscribers<PlayerItemUseEvent>()) return true;

        PlayerItemUseEvent use = new(player, item, PlayerItemUseAction.UseOnBlock, 0);
        events.Emit(use);
        return !use.IsCanceled() && !player.Disposed;
    }

    private static void Spawn(EntityType type, Dimension dimension, int x, int y, int z) {
        Entity entity = new(type);
        entity.Position.X = x + 0.5f;
        entity.Position.Y = y;
        entity.Position.Z = z + 0.5f;
        entity.Spawn(dimension);
    }
}
