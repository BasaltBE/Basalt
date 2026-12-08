using BasaltBE.Basalt.Blocks.BlockActors.Types;
using BasaltBE.Basalt.Crafting;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Blocks.BlockActors;

public sealed class BrewingStandBlockActor : BlockActor {
    internal const int IngredientSlot = 0;
    internal const int FirstBottleSlot = 1;
    internal const int FuelSlot = 4;
    private const int BrewDuration = 400;
    private const int BrewsPerFuel = 20;
    private static readonly string[] bottleStates = ["brewing_stand_slot_a_bit", "brewing_stand_slot_b_bit", "brewing_stand_slot_c_bit"];

    private readonly BlockContainer container;
    private int brewTime;
    private int fuel;
    private ItemType? brewingIngredient;
    private uint brewingMetadata;
    private bool bottlesDirty = true;

    public override string ActorIdentifier => "BrewingStand";
    public override Container Inventory => container;

    public BrewingStandBlockActor(BlockActorContext context) : base(context) {
        container = new BrewingContainer(Position);
        container.Changed += () => {
            bottlesDirty = true;
            MarkDirty();
        };
    }

    public override void OnRead(CompoundTag nbt) {
        brewTime = Math.Clamp((int)(nbt.Get<ShortTag>("CookTime")?.Value ?? 0), 0, BrewDuration);
        fuel = Math.Clamp((int)(nbt.Get<ShortTag>("FuelAmount")?.Value ?? 0), 0, BrewsPerFuel);
        ReadItems(nbt, container);
        ItemStack? ingredient = container.GetItem(IngredientSlot);
        brewingIngredient = ingredient?.Type;
        brewingMetadata = ingredient?.Metadata ?? 0;
        bottlesDirty = true;
    }

    public override void OnWrite(CompoundTag nbt) {
        nbt.Add("BlockEntityVersion", new IntTag { Value = 0 });
        nbt.Add("CookTime", new ShortTag { Value = (short)brewTime });
        nbt.Add("FuelAmount", new ShortTag { Value = (short)fuel });
        nbt.Add("FuelTotal", new ShortTag { Value = BrewsPerFuel });
        nbt.Add("Items", WriteItems(container));
    }

    public override void OnInteract(Player player) {
        if (container.Open(player)) SendProperties(player);
    }

    public override bool CanInsert(int slot, ItemStack item, byte face) =>
        (face == 1 ? slot == IngredientSlot : face >= 2 && slot != IngredientSlot) && container.CanContain(slot, item);

    public override bool CanExtract(int slot, ItemStack item, byte face) =>
        face == 0 && (slot is >= FirstBottleSlot and < FuelSlot || slot == IngredientSlot && item.Type.Identifier == "minecraft:glass_bottle");

    public override void OnBreak(Player player) {
        for (int slot = 0; slot < container.ContainerSize; slot++) {
            if (container.TakeItem(slot, ushort.MaxValue) is { } item)
                new ItemEntity(item, player, Position.X, Position.Y, Position.Z).Spawn(Dimension);
        }
    }

    public override void OnRemove() => container.CloseViewers();

    public override void Tick() {
        int previousTime = brewTime;
        int previousFuel = fuel;
        ItemStack? ingredient = container.GetItem(IngredientSlot);
        bool canBrew = false;
        if (ingredient is not null) {
            for (int slot = FirstBottleSlot; slot < FuelSlot; slot++)
                canBrew |= CraftingPalette.Brewing.Find(container.GetItem(slot), ingredient) is not null;
        }

        if (brewTime > 0) {
            if (!canBrew || ingredient!.Type != brewingIngredient || ingredient.Metadata != brewingMetadata) {
                brewTime = 0;
            } else if (--brewTime == 0) {
                for (int slot = FirstBottleSlot; slot < FuelSlot; slot++) {
                    if (CraftingPalette.Brewing.Find(container.GetItem(slot), ingredient) is { } result)
                        container.SetItem(slot, new ItemStack(result.Type, 1, result.Metadata));
                }

                container.TakeItem(IngredientSlot);
                Dimension.Broadcast(new LevelSoundEventPacket { SoundEvent = "potion.brewed", Position = new Vec3 {
                    X = Position.X + 0.5f, Y = Position.Y + 0.5f, Z = Position.Z + 0.5f
                } }, Position.X >> 4, Position.Z >> 4);
            }
        } else if (canBrew) {
            if (fuel == 0 && container.GetItem(FuelSlot)?.Type.Identifier == "minecraft:blaze_powder") {
                container.TakeItem(FuelSlot);
                fuel = BrewsPerFuel;
            }

            if (fuel > 0) {
                fuel--;
                brewTime = BrewDuration;
                brewingIngredient = ingredient!.Type;
                brewingMetadata = ingredient.Metadata;
            }
        }

        if (bottlesDirty) {
            bottlesDirty = false;
            BlockPermutation current = Dimension.GetPermutation(Position.X, Position.Y, Position.Z);
            BlockPermutation next = current;
            for (int i = 0; i < bottleStates.Length; i++) {
                bool present = container.GetItem(FirstBottleSlot + i) is not null;
                next = BlockPalette.Find(current.Identifier, next.State, bottleStates[i], present) ?? next;
            }

            if (next != current && Dimension.SetPermutation(Position.X, Position.Y, Position.Z, next))
                Dimension.BroadcastBlockUpdate(Position.X, Position.Y, Position.Z, next);
        }

        if (previousTime == brewTime && previousFuel == fuel) return;

        MarkDirty();
        if (!container.HasViewers) return;
        foreach (Player player in Dimension.GetPlayers()) {
            if (!player.Disposed && ReferenceEquals(player.OpenedContainer, container))
                SendProperties(player, previousTime != brewTime, previousFuel != fuel, false);
        }
    }

    private void SendProperties(Player player, bool time = true, bool amount = true, bool total = true) {
        byte id = unchecked((byte)(sbyte)container.ContainerId);
        if (time) player.SendPacket(new ContainerSetDataPacket { ContainerId = id, Property = 0, Value = brewTime });
        if (amount) player.SendPacket(new ContainerSetDataPacket { ContainerId = id, Property = 1, Value = fuel });
        if (total) player.SendPacket(new ContainerSetDataPacket { ContainerId = id, Property = 2, Value = BrewsPerFuel });
    }

    private sealed class BrewingContainer(BlockPos position) : BlockContainer(
        position, 5, ContainerId.First, ContainerEnumName.BrewingStandInput, ContainerType.BrewingStand,
        slotNames: [
            ContainerEnumName.BrewingStandInput, ContainerEnumName.BrewingStandResult, ContainerEnumName.BrewingStandResult,
            ContainerEnumName.BrewingStandResult, ContainerEnumName.BrewingStandFuel
        ]) {
        public override bool CanContain(int slot, ItemStack item) => slot switch {
            IngredientSlot => CraftingPalette.Brewing.IsIngredient(item),
            FuelSlot => item.Type.Identifier == "minecraft:blaze_powder",
            >= FirstBottleSlot and < FuelSlot => PotionPalette.Bottle(item.Type) || item.Type.Identifier == "minecraft:glass_bottle",
            _ => false
        };
    }
}
