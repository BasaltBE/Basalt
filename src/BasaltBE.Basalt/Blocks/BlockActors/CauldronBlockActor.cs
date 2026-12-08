using BasaltBE.Basalt.Blocks.BlockActors.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Blocks.BlockActors;

public sealed class CauldronBlockActor(BlockActorContext context) : BlockActor(context) {
    private const int BottleFill = 2;
    private const int MaximumFill = 6;
    private short potionId = -1;
    private short potionType = -1;

    public override string ActorIdentifier => "Cauldron";

    public override void OnRead(CompoundTag nbt) {
        potionId = nbt.Get<ShortTag>("PotionId")?.Value ?? -1;
        potionType = nbt.Get<ShortTag>("PotionType")?.Value ?? -1;
        if (potionId <= 0 || potionId >= PotionPalette.Count || potionType < 0 ||
            potionType >= PotionPalette.BottleIdentifiers.Length)
            potionId = potionType = -1;
    }

    public override void OnWrite(CompoundTag nbt) {
        nbt.Add("BlockEntityVersion", new IntTag { Value = 0 });
        nbt.Add("PotionId", new ShortTag { Value = potionId });
        nbt.Add("PotionType", new ShortTag { Value = potionType });
        if (Nbt.Get<IntTag>("CustomColor") is { } color) nbt.Add("CustomColor", color);
        nbt.Add("Items", new ListTag());
    }

    public override bool OnUseItem(Player player, ItemStack item, int slot) {
        if (item.Container is not { } held || player.GetTrait<PlayerInventoryTrait>() is not { } inventory) return false;

        BlockPermutation current = Dimension.GetPermutation(Position.X, Position.Y, Position.Z);
        if (current.State.Values.GetValueOrDefault("fill_level") is not int level ||
            current.State.Values.GetValueOrDefault("cauldron_liquid") is not "water")
            return false;

        if (item.Type.Identifier == "minecraft:water_bucket" && level == MaximumFill && potionId < 0)
            return true;

        Interaction? interaction;
        if (PotionPalette.Bottle(item.Type) && item.Metadata < PotionPalette.Count) {
            interaction = PourPotion(item, level);
            if (interaction is null) return true;
        } else {
            interaction = item.Type.Identifier switch {
                "minecraft:glass_bottle" when level >= BottleFill => FillBottle(level),
                "minecraft:arrow" when item.Metadata == 0 && level > 0 &&
                    potionId > 0 && PotionPalette.Find((uint)potionId).EffectId != 0 => TipArrows(item, level),
                "minecraft:water_bucket" => new Interaction(potionId < 0 ? MaximumFill : 0, -1, -1,
                    new ItemStack("minecraft:bucket"),
                    potionId < 0 ? LevelEvent.CauldronFillWater : LevelEvent.CauldronExplode, ClearColor: true),
                _ => null
            };
        }

        if (interaction is not { } change ||
            BlockPalette.Find(current.Identifier, current.State, "fill_level", change.Level) is not { } next ||
            !Dimension.SetPermutation(Position.X, Position.Y, Position.Z, next))
            return false;

        potionId = change.Level == 0 ? (short)-1 : change.PotionId;
        potionType = potionId < 0 ? (short)-1 : change.PotionType;
        if (change.Level == 0 || change.ClearColor) Nbt.Remove("CustomColor");

        Dimension.BroadcastBlockUpdate(Position.X, Position.Y, Position.Z, next);
        Dimension.UpdateNeighbors(Position.X, Position.Y, Position.Z);
        Update();

        bool creative = player.Abilities.Get(PlayerAbility.InstantBuild);
        bool consumesItem = !creative || item.Type.Identifier == "minecraft:arrow";
        if (consumesItem) held.TakeItem(slot, change.Amount);
        if (consumesItem || item.Type.Identifier == "minecraft:glass_bottle") {
            if (held.GetItem(slot) is null && held.CanContain(slot, change.Result)) held.SetItem(slot, change.Result);
            else if (inventory.Inventory.AddItem(change.Result) is { } remaining)
                new ItemEntity(remaining, player, randomly: false).Spawn(Dimension);
        }

        Dimension.Broadcast(new LevelEventPacket {
            EventId = (int)change.Sound,
            Position = new Vec3 { X = Position.X + 0.5f, Y = Position.Y + 0.5f, Z = Position.Z + 0.5f }
        }, Position.X >> 4, Position.Z >> 4);
        return true;
    }

    private Interaction? PourPotion(ItemStack item, int level) {
        short incomingId = item.Metadata == 0 ? (short)-1 : (short)item.Metadata;
        short incomingType = (short)PotionPalette.BottleIdentifiers.IndexOf(item.Type.Identifier);
        bool mixed = level > 0 && (potionId != incomingId || potionId >= 0 && potionType != incomingType);
        if (!mixed && level >= MaximumFill) return null;

        ItemStack bottle = new("minecraft:glass_bottle");
        return mixed
            ? new Interaction(0, -1, -1, bottle, LevelEvent.CauldronExplode, ClearColor: true)
            : new Interaction(Math.Min(MaximumFill, level + BottleFill), incomingId, incomingType,
                bottle, LevelEvent.CauldronFillPotion, ClearColor: true);
    }

    private Interaction FillBottle(int level) {
        string identifier = potionType < 0 ? "minecraft:potion" : PotionPalette.BottleIdentifiers[potionType];
        ItemStack bottle = new(identifier, metadata: (uint)Math.Max(0, (int)potionId));
        return new Interaction(level - BottleFill, potionId, potionType, bottle, LevelEvent.CauldronTakePotion);
    }

    private Interaction TipArrows(ItemStack item, int level) {
        int capacity = level == MaximumFill ? 64 : level >= 4 ? 32 : 16;
        ushort amount = (ushort)Math.Min(item.StackSize, capacity);
        int cost = amount <= 16 ? BottleFill : amount <= 32 ? 4 : MaximumFill;
        ItemStack arrows = new(item.Type, amount, (uint)potionId + 1);
        return new Interaction(Math.Max(0, level - cost), potionId, potionType, arrows, LevelEvent.CauldronTakePotion, amount);
    }

    private readonly record struct Interaction(
        int Level, short PotionId, short PotionType, ItemStack Result, LevelEvent Sound,
        ushort Amount = 1, bool ClearColor = false
    );
}
