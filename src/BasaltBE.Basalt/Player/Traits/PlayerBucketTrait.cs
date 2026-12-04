using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Identifiers = ["minecraft:player"])]
public sealed class PlayerBucketTrait(Entity entity) : EntityTrait(entity) {
    public bool UseOnBlock(
        PlayerInventoryTrait inventory,
        ItemStack? item,
        BlockPermutation clicked,
        BlockPos position,
        byte face
    ) => UseOnBlock(inventory.Inventory, inventory.SelectedSlot, item, clicked, position, face);

    internal bool UseOnBlock(Container usedInventory, int usedSlot, ItemStack? item, BlockPermutation clicked, BlockPos position, byte face) {
        if (item is null || face > 5) return false;

        string bucket = item.Type.Identifier;
        Player player = (Player)Entity;
        if (bucket == "minecraft:glass_bottle") {
            if (clicked.Identifier != "minecraft:water" ||
                clicked.State.Values.GetValueOrDefault("liquid_depth") is not 0 ||
                player.GetTrait<PlayerInventoryTrait>() is not { } inventory)
                return false;

            ItemStack bottle = new("minecraft:potion");
            if (!player.Abilities.Get(PlayerAbility.InstantBuild)) usedInventory.TakeItem(usedSlot);
            if (usedInventory.GetItem(usedSlot) is null && usedInventory.CanContain(usedSlot, bottle))
                usedInventory.SetItem(usedSlot, bottle);
            else if (inventory.Inventory.AddItem(bottle) is { } remaining)
                new ItemEntity(remaining, player, randomly: false).Spawn(player.Dimension);

            PlaySound(player, position.X, position.Y, position.Z, "bottle.fill");
            return true;
        }

        if (bucket is not ("minecraft:bucket" or "minecraft:water_bucket" or "minecraft:lava_bucket")) return false;

        if (bucket == "minecraft:bucket") {
            if (clicked.Identifier is not ("minecraft:water" or "minecraft:lava") ||
                clicked.State.Values.GetValueOrDefault("liquid_depth") is not 0)
                return false;

            bool collectingWater = clicked.Identifier == "minecraft:water";
            string filledBucket = collectingWater ? "minecraft:water_bucket" : "minecraft:lava_bucket";
            BlockPermutation air = BlockPalette.FindDefaultPermutation("minecraft:air")!;
            bool creative = player.Abilities.Get(PlayerAbility.InstantBuild);
            if (!creative && !player.Dimension.SetPermutation(position.X, position.Y, position.Z, air)) return false;

            usedInventory.SetItem(usedSlot, new ItemStack(filledBucket));
            if (!creative) UpdateFluid(player.Dimension, position.X, position.Y, position.Z, air);
            PlaySound(player, position.X, position.Y, position.Z, collectingWater ? "bucket_fill_water" : "bucket_fill_lava");
            return true;
        }

        if (!player.Abilities.Get(PlayerAbility.Build)) return false;

        int x = position.X;
        int y = position.Y;
        int z = position.Z;
        if (!BlockPalette.Replaceable(clicked)) {
            (int offsetX, int offsetY, int offsetZ) = BlockDirections.OffsetByFace[face];
            x += offsetX;
            y += offsetY;
            z += offsetZ;
        }
        if (y < player.Dimension.MinimumY || y > player.Dimension.MaximumY ||
            player.Dimension.GetLoadedPermutation(x, y, z) is not { } target ||
            !BlockPalette.Replaceable(target))
            return false;

        bool water = bucket == "minecraft:water_bucket";
        string replacement = water ? "minecraft:water" : "minecraft:lava";
        string targetIdentifier = target.Identifier;
        if (targetIdentifier is "minecraft:water" or "minecraft:flowing_water" or "minecraft:lava" or "minecraft:flowing_lava") {
            bool targetWater = targetIdentifier is "minecraft:water" or "minecraft:flowing_water";
            bool source = targetIdentifier is "minecraft:water" or "minecraft:lava";
            if (water == targetWater) {
                if (source) return false;
            } else {
                replacement = source ? "minecraft:obsidian" : "minecraft:cobblestone";
            }
        }

        BlockPermutation placed = BlockPalette.FindDefaultPermutation(replacement)!;
        if (!player.Dimension.SetPermutation(x, y, z, placed)) return false;

        if (!player.Abilities.Get(PlayerAbility.InstantBuild))
            usedInventory.SetItem(usedSlot, new ItemStack("minecraft:bucket"));
        UpdateFluid(player.Dimension, x, y, z, placed);
        PlaySound(player, x, y, z, water ? "bucket_empty_water" : "bucket_empty_lava");
        return true;
    }

    static void UpdateFluid(Worlds.Dimensions.Dimension dimension, int x, int y, int z, BlockPermutation placed) {
        dimension.BroadcastBlockUpdate(x, y, z, placed);
        dimension.UpdateNeighbors(x, y, z);
        BlockPalette.OnPlaced(placed.Identifier, dimension, x, y, z);
    }

    static void PlaySound(Player player, int x, int y, int z, string sound) {
        player.Dimension.Broadcast(new LevelSoundEventPacket {
            SoundEvent = sound,
            Position = new Vec3 { X = x + 0.5f, Y = y + 0.5f, Z = z + 0.5f },
            ActorUniqueId = -1
        }, x >> 4, z >> 4);
    }
}
