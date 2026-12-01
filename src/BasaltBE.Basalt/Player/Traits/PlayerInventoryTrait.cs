using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Basalt.Network.Handlers;
using BasaltBE.Nbt.Enums;
using BasaltBE.Nbt.Types;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Identifiers = ["minecraft:player"])]
public sealed partial class PlayerInventoryTrait : EntityTrait {
    private readonly Dictionary<(Container Container, int Slot), SlotPrediction> slotPredictions = [];
    private readonly Queue<(
        InventoryTransactionData Transaction,
        int LegacyRequestId,
        LegacySetSlot[]? LegacySetItemSlots
    )> transactions = new(64);
    internal ulong BowStartTick;
    internal ItemStack? ChargingBow;
    internal ulong NextLungeTick;
    internal FishingHookTrait? FishingHook;
    internal ulong NextFishingUseTick;

    internal void StartBow(Player player, ItemStack bow) {
        if (ChargingBow is not null || player.Dead ||
            player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative) ||
            !player.Abilities.Get(PlayerAbility.InstantBuild) && Offhand.GetItem(Arrow) is null && Inventory.GetItem(Arrow) is null)
            return;

        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent use = new(player, bow, PlayerItemUseAction.Use, 0);
            player.Network.Server.Events.Emit(use);
            if (use.IsCanceled() || player.Dead || player.Disposed || !ReferenceEquals(Inventory.GetItem(SelectedSlot), bow))
                return;
        }

        BowStartTick = Entity.SimulationAge;
        ChargingBow = bow;
        Entity.SetFlag(ActorFlag.UsingItem, true);
    }

    internal void StopBow() {
        BowStartTick = 0;
        ChargingBow = null;
        Entity.SetFlag(ActorFlag.UsingItem, false);
    }

    private int? offhandNetId;

    public readonly EntityContainer Inventory;
    public readonly EntityContainer Offhand;
    public readonly EntityContainer Cursor;
    public readonly EntityContainer CraftingGrid;
    public byte SelectedSlot;

    internal void QueueTransaction(
        InventoryTransactionData transaction,
        int legacyRequestId,
        LegacySetSlot[]? legacySetItemSlots = null
    ) {
        lock (transactions) {
            if (transactions.Count >= 64) return;
            transactions.Enqueue((transaction, legacyRequestId, legacySetItemSlots));
        }
    }

    public override void Tick() {
        using ProfilerZone profile = Profiler.Zone("PlayerInventory.Tick");
        Player player = (Player)Entity;
        if (FishingHook is { } hook && !hook.Active(this)) {
            FishingHook = null;
            hook.Entity.Despawn();
        }

        for (int i = 0; i < 64; i++) {
            (
                InventoryTransactionData Transaction,
                int LegacyRequestId,
                LegacySetSlot[]? LegacySetItemSlots
            ) pending;
            lock (transactions) {
                if (!transactions.TryDequeue(out pending)) break;
            }

            try {
                InventoryTransactionHandler.ProcessTransaction(
                    player,
                    pending.Transaction,
                    pending.LegacyRequestId,
                    pending.LegacySetItemSlots
                );
            } catch (Exception error) when (error is PeerDisconnectedException or ObjectDisposedException) {
                player.Network.RemovePlayer(player.Peer);
                return;
            }
        }
        if (ChargingBow is { } bow && (player.Dead || !ReferenceEquals(Inventory.GetItem(SelectedSlot), bow)))
            StopBow();

        if (chargingCrossbow is { } crossbow) {
            if (player.Dead || !ReferenceEquals(Inventory.GetItem(SelectedSlot), crossbow))
                StopCrossbow();
            else if (player.SimulationAge >= crossbowReadyTick)
                LoadCrossbow(player, crossbow);
        }

        UpdateShield();
        int? currentOffhandNetId = Offhand.GetItem(0)?.NetId;
        if (offhandNetId != currentOffhandNetId) {
            offhandNetId = currentOffhandNetId;
            player.SpawnedDimension?.Broadcast(CreateOffhandEquipment(), player, exclude: player);
        }
    }

    internal void UpdateShield() => Entity.SetFlag(ActorFlag.Blocking, BlockingShield() is not null);

    internal MobEquipmentPacket CreateOffhandEquipment() => new() {
        TargetRuntimeId = Entity.RuntimeId,
        Item = Offhand.GetItem(0)?.ToNetworkStackDescriptor() ?? new(),
        ContainerId = (byte)ContainerId.Offhand
    };

    private ItemStack? BlockingShield() {
        if (Entity.Dead || !Entity.Flags.Get(ActorFlag.Sneaking) ||
            Entity.Flags.Get(ActorFlag.UsingItem) || Entity.Flags.Get(ActorFlag.Sleeping))
            return null;

        ItemStack? offhand = Offhand.GetItem(0);
        if (offhand?.Type.Identifier == "minecraft:shield") return offhand;
        ItemStack? held = Inventory.GetItem(SelectedSlot);
        return held?.Type.Identifier == "minecraft:shield" ? held : null;
    }

    internal bool BlockDamage(float damage, float sourceX, float sourceZ) {
        if (BlockingShield() is not { } shield || Entity.SpawnedDimension is not { } dimension) return false;

        float yaw = Entity.Rotation.Y * (MathF.PI / 180);
        (float sin, float cos) = MathF.SinCos(yaw);
        if (!(-sin * sourceX + cos * sourceZ > 0)) return false;

        bool mainHand = ReferenceEquals(shield.Container, Inventory);
        bool broken = damage >= 3 && !((Player)Entity).Abilities.Get(PlayerAbility.InstantBuild) &&
            shield.DamageDurability((int)MathF.Min(shield.Type.MaxDurability, 1 + MathF.Floor(damage)), DurabilityCause.BlockWithShield);
        if (broken) {
            UpdateShield();
            if (mainHand) {
                dimension.Broadcast(new MobEquipmentPacket {
                    TargetRuntimeId = Entity.RuntimeId,
                    Slot = SelectedSlot,
                    SelectedSlot = SelectedSlot,
                    ContainerId = (byte)ContainerId.Inventory
                }, Entity, exclude: (Player)Entity);
            }
        }

        dimension.Broadcast(new PlaySoundPacket {
            Name = "item.shield.block",
            Position = Entity.Position
        }, Entity.Position);
        return true;
    }

    public override void OnDespawn() {
        Offhand.RemovePersistence((Player)Entity);
        offhandNetId = null;
        Entity.SetFlag(ActorFlag.Blocking, false);
        lock (transactions) transactions.Clear();

        StopBow();
        StopCrossbow();
        FishingHook?.Entity.Despawn();
        FishingHook = null;
        NextFishingUseTick = 0;
    }

    internal bool MatchesItem(int slot, NetworkItemStackDescriptor descriptor, out ItemStack? item) {
        item = null;
        if ((uint)slot >= Inventory.ContainerSize) return false;

        item = Inventory.GetItem(slot);
        if (item is null || item.StackSize == 0 || item.Type.NetworkId == 0) {
            item = null;
            return descriptor.Id == 0 && descriptor.StackSize == 0;
        }

        return descriptor.Id == item.Type.NetworkId && descriptor.StackSize == item.StackSize &&
            descriptor.AuxValue == item.Metadata &&
            (descriptor.NetIdVariant is not int netId || netId == item.NetId ||
            MatchesClientRequestNetId(Inventory, slot, netId, item));
    }

    public PlayerInventoryTrait(Entity entity) : base(entity) {
        Player player = entity as Player
            ?? throw new ArgumentException("Player inventory traits require a player entity.", nameof(entity));
        Inventory = new EntityContainer(player, 36);
        Offhand = new EntityContainer(player, 1, ContainerId.Offhand, ContainerEnumName.Offhand);
        Cursor = new EntityContainer(
            player,
            1,
            ContainerId.PlayerOnlyUi,
            ContainerEnumName.Cursor,
            ContainerType.Inventory,
            dynamicId: 0
        );
        CraftingGrid = new EntityContainer(
            player,
            4,
            ContainerId.PlayerOnlyUi,
            ContainerEnumName.CraftingInput,
            ContainerType.Inventory,
            slotOffset: 28
        );
    }

    public override void OnSpawn() {
        Player player = (Player)Entity;
        Inventory.AddPersistent(player);
        Offhand.AddPersistent(player);
        Cursor.AddPersistent(player);
        CraftingGrid.AddPersistent(player);
        player.SendPacket(new MobEquipmentPacket {
            TargetRuntimeId = player.RuntimeId,
            Item = Inventory.GetItem(SelectedSlot)?.ToNetworkStackDescriptor() ?? new NetworkItemStackDescriptor(),
            Slot = SelectedSlot,
            SelectedSlot = SelectedSlot,
            ContainerId = (byte)ContainerId.Inventory
        });
    }

    public override void Read(CompoundTag entityTag) {
        SelectedSlot = Math.Min((byte)8, entityTag.Get<ByteTag>("SelectedSlot")?.Value ?? 0);
        ReadItems(entityTag.Get<ListTag>("Inventory"), Inventory);
        ReadItems(entityTag.Get<ListTag>("Offhand"), Offhand);
    }

    private static void ReadItems(ListTag? items, EntityContainer container) {
        if (items is null) return;

        foreach (Tag entry in items.Value) {
            if (entry is not CompoundTag item ||
                !item.TryGet("Slot", out ByteTag? slot) ||
                !item.TryGet("Name", out StringTag? name) ||
                !item.TryGet("Count", out ByteTag? count) ||
                slot!.Value >= container.ContainerSize ||
                ItemPalette.Find(name!.Value) is not { } type ||
                count!.Value == 0)
                continue;

            uint metadata = item.Get<ShortTag>("Damage") is { } damage
                ? unchecked((ushort)damage.Value)
                : 0U;
            container.LoadItem(slot.Value, new ItemStack(type, count.Value, metadata, item.Get<CompoundTag>("tag")));
        }
    }

    public override void Write(CompoundTag entityTag) {
        entityTag.Add("SelectedSlot", new ByteTag { Value = SelectedSlot });
        entityTag.Add("Inventory", WriteItems(Inventory));
        entityTag.Add("Offhand", WriteItems(Offhand));
    }

    private static ListTag WriteItems(EntityContainer container) {
        ListTag items = new() { ElementType = TagType.Compound };
        for (int slot = 0; slot < container.ContainerSize; slot++) {
            if (container.GetItem(slot) is not { } stack) continue;

            CompoundTag item = new();
            item.Add("Name", new StringTag { Value = stack.Type.Identifier });
            item.Add("Count", new ByteTag { Value = checked((byte)stack.StackSize) });
            item.Add("Damage", new ShortTag { Value = unchecked((short)stack.Metadata) });
            item.Add("Slot", new ByteTag { Value = checked((byte)slot) });
            if (stack.Nbt is { } itemNbt) item.Add("tag", BasaltBE.Nbt.Nbt.Clone(itemNbt));
            items.Value.Add(item);
        }
        return items;
    }

    internal bool MatchesClientRequestNetId(Container container, int slot, int clientRequestNetId, ItemStack? item) =>
        slotPredictions.TryGetValue((container, slot), out SlotPrediction prediction) &&
        prediction.ClientRequestNetId == clientRequestNetId &&
        prediction.ItemNetId == item?.NetId;

    internal void RememberClientRequestNetId(Container container, int slot, int clientRequestNetId, ItemStack? item) =>
        slotPredictions[(container, slot)] = new SlotPrediction(clientRequestNetId, item?.NetId);

    private readonly record struct SlotPrediction(int ClientRequestNetId, int? ItemNetId);
}
