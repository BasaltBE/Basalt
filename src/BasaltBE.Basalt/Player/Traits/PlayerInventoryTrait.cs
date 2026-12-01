using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Network.Handlers;
using BasaltBE.Nbt.Enums;
using BasaltBE.Nbt.Types;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Identifiers = ["minecraft:player"])]
public sealed class PlayerInventoryTrait : EntityTrait {
    private readonly Dictionary<(Container Container, int Slot), SlotPrediction> slotPredictions = [];
    private readonly Queue<(
        InventoryTransactionData Transaction,
        int LegacyRequestId,
        LegacySetSlot[]? LegacySetItemSlots
    )> transactions = new(64);
    internal ulong BowStartTick;
    internal int BowSlot = -1;
    internal ulong NextLungeTick;
    internal FishingHookTrait? FishingHook;
    internal ulong NextFishingUseTick;

    internal void StartBow(int slot) {
        BowStartTick = Entity.SimulationAge;
        BowSlot = slot;
        Entity.SetFlag(ActorFlag.UsingItem, true);
    }

    internal void StopBow() {
        BowStartTick = 0;
        BowSlot = -1;
        Entity.SetFlag(ActorFlag.UsingItem, false);
    }

    public readonly EntityContainer Inventory;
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
    }

    public override void OnDespawn() {
        lock (transactions) transactions.Clear();

        StopBow();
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
        if (entityTag.Get<ListTag>("Inventory") is not { } items) return;

        foreach (Tag entry in items.Value) {
            if (entry is not CompoundTag item ||
                !item.TryGet("Slot", out ByteTag? slot) ||
                !item.TryGet("Name", out StringTag? name) ||
                !item.TryGet("Count", out ByteTag? count) ||
                slot!.Value >= Inventory.ContainerSize ||
                ItemPalette.Find(name!.Value) is not { } type ||
                count!.Value == 0)
                continue;

            uint metadata = item.Get<ShortTag>("Damage") is { } damage
                ? unchecked((ushort)damage.Value)
                : 0U;
            Inventory.LoadItem(slot.Value, new ItemStack(type, count.Value, metadata, item.Get<CompoundTag>("tag")));
        }
    }

    public override void Write(CompoundTag entityTag) {
        entityTag.Add("SelectedSlot", new ByteTag { Value = SelectedSlot });
        ListTag items = new() { ElementType = TagType.Compound };
        for (int slot = 0; slot < Inventory.ContainerSize; slot++) {
            if (Inventory.GetItem(slot) is not { } stack) continue;

            CompoundTag item = new();
            item.Add("Name", new StringTag { Value = stack.Type.Identifier });
            item.Add("Count", new ByteTag { Value = checked((byte)stack.StackSize) });
            item.Add("Damage", new ShortTag { Value = unchecked((short)stack.Metadata) });
            item.Add("Slot", new ByteTag { Value = checked((byte)slot) });
            if (stack.Nbt is { } itemNbt) item.Add("tag", BasaltBE.Nbt.Nbt.Clone(itemNbt));
            items.Value.Add(item);
        }
        entityTag.Add("Inventory", items);
    }

    internal bool MatchesClientRequestNetId(Container container, int slot, int clientRequestNetId, ItemStack? item) =>
        slotPredictions.TryGetValue((container, slot), out SlotPrediction prediction) &&
        prediction.ClientRequestNetId == clientRequestNetId &&
        prediction.ItemNetId == item?.NetId;

    internal void RememberClientRequestNetId(Container container, int slot, int clientRequestNetId, ItemStack? item) =>
        slotPredictions[(container, slot)] = new SlotPrediction(clientRequestNetId, item?.NetId);

    private readonly record struct SlotPrediction(int ClientRequestNetId, int? ItemNetId);
}
