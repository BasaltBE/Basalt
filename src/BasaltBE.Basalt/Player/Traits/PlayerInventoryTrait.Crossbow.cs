using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Enchantments.Vanilla;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

public sealed partial class PlayerInventoryTrait {
    private const string ChargedItem = "chargedItem";
    private const string Arrow = "minecraft:arrow";
    private const ulong CrossbowLoadRecoveryTicks = 6;
    private ItemStack? chargingCrossbow;
    private HandSlot chargingCrossbowHand;
    private ulong crossbowReadyTick;
    private bool crossbowChargeConfirmed;
    private ulong nextCrossbowUseTick;

    internal bool UseCrossbow(
        Player player, ItemStack crossbow, HandSlot hand, ItemUseInventoryTransactionTriggerType trigger, bool fire, bool legacyAirUse
    ) {
        if (trigger == ItemUseInventoryTransactionTriggerType.SimulationTick ||
            player.Dead || player.SimulationAge < nextCrossbowUseTick || ReferenceEquals(chargingCrossbow, crossbow) ||
            player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative))
            return false;

        bool creative = player.Abilities.Get(PlayerAbility.InstantBuild);
        CompoundTag? ammo = crossbow.Nbt?.Get<CompoundTag>(ChargedItem);
        bool loaded = ammo?.Get<StringTag>("Name")?.Value == Arrow;
        if (!loaded) {
            if (!legacyAirUse || !fire) StartCrossbow(player, crossbow, hand);
            return false;
        }

        if (!fire) return false;

        int shotCount = MultishotEnchantment.ShotCount(crossbow);
        int durability = shotCount;
        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent use = new(player, crossbow, PlayerItemUseAction.Use, durability);
            player.Network.Server.Events.Emit(use);
            if (use.IsCanceled() || player.Dead || player.Disposed ||
                !ReferenceEquals(GetHeldItem(hand), crossbow))
                return false;

            durability = use.DurabilityDamage;
        }

        Vec3 forward = player.GetLookDirection();
        var dimension = player.Dimension;
        uint arrowMetadata = unchecked((ushort)(ammo?.Get<ShortTag>("Damage")?.Value ?? 0));
        crossbow.Nbt!.Remove(ChargedItem);
        if (crossbow.Nbt.Tags.Count == 0) crossbow.Nbt = null;
        nextCrossbowUseTick = player.SimulationAge + 1;

        int piercing = PiercingEnchantment.OnShootCrossbow(crossbow);
        int spread = shotCount / 2;
        (float yawSin, float yawCos) = MathF.SinCos(player.Rotation.Y * (MathF.PI / 180));
        for (int shot = -spread; shot <= spread; shot++) {
            (float sin, float cos) = MathF.SinCos(shot * (MathF.PI / 18));
            float x = forward.X * cos - yawCos * sin;
            float z = forward.Z * cos - yawSin * sin;
            const float speed = 3.15f;
            dimension.LaunchProjectile(Arrow, player, new Vec3 {
                X = player.Position.X + forward.X * 0.16f,
                Y = player.Position.Y + player.HeadOffset - 0.1f + forward.Y * 0.16f,
                Z = player.Position.Z + forward.Z * 0.16f
            }, new Vec3 {
                X = x * speed,
                Y = forward.Y * cos * speed,
                Z = z * speed
            }, new ProjectileLaunchOptions {
                Critical = true, Piercing = piercing, Pickup = !creative && shot == 0, ArrowMetadata = arrowMetadata
            });
        }

        int previousNetId = crossbow.NetId;
        if (!creative) crossbow.DamageDurability(durability, DurabilityCause.ShootCrossbow);
        if (crossbow.NetId == previousNetId) crossbow.RefreshNetId();

        SyncCrossbowEquipment(player, hand);
        dimension.Broadcast(new PlaySoundPacket { Name = "crossbow.shoot", Position = player.Position }, player.Position);
        return true;
    }

    internal void StartCrossbow(Player player, ItemStack crossbow, HandSlot hand = HandSlot.Mainhand) {
        if (chargingCrossbow is not null || player.Dead || player.SimulationAge < nextCrossbowUseTick ||
            crossbow.Nbt?.Get<CompoundTag>(ChargedItem) is not null ||
            player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative) ||
            !player.Abilities.Get(PlayerAbility.InstantBuild) && Offhand.GetItem(Arrow) is null && Inventory.GetItem(Arrow) is null)
            return;

        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent use = new(player, crossbow, PlayerItemUseAction.Use, 0);
            player.Network.Server.Events.Emit(use);
            if (use.IsCanceled() || player.Dead || player.Disposed ||
                !ReferenceEquals(GetHeldItem(hand), crossbow))
                return;
        }

        chargingCrossbow = crossbow;
        chargingCrossbowHand = hand;
        crossbowReadyTick = player.SimulationAge + (ulong)QuickChargeEnchantment.ChargeTicks(crossbow);
        Entity.SetFlag(ActorFlag.UsingItem, true);
    }

    private void LoadCrossbow(Player player, ItemStack crossbow) {
        HandSlot hand = chargingCrossbowHand;
        StopCrossbow();
        if (player.Dead || player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative))
            return;

        bool creative = player.Abilities.Get(PlayerAbility.InstantBuild);
        ItemStack? arrow = Offhand.GetItem(Arrow) ?? Inventory.GetItem(Arrow);
        if (!creative && arrow is null) return;

        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent use = new(player, crossbow, PlayerItemUseAction.Release, 0);
            player.Network.Server.Events.Emit(use);
            if (use.IsCanceled() || player.Dead || player.Disposed ||
                !ReferenceEquals(GetHeldItem(hand), crossbow) ||
                arrow is not null && !ReferenceEquals(arrow.Container, Inventory) && !ReferenceEquals(arrow.Container, Offhand))
                return;
        }

        CompoundTag ammo = new();
        ammo.Add("Name", new StringTag { Value = Arrow });
        ammo.Add("Count", new ByteTag { Value = 1 });
        ammo.Add("Damage", new ShortTag { Value = arrow?.Metadata <= PotionPalette.Count ? (short)arrow.Metadata : (short)0 });
        ammo.Add("WasPickedUp", new ByteTag());
        crossbow.Nbt ??= new CompoundTag();
        crossbow.Nbt.Add(ChargedItem, ammo);
        if (!creative) arrow?.DecrementStack();
        crossbow.RefreshNetId();
        nextCrossbowUseTick = player.SimulationAge + CrossbowLoadRecoveryTicks;

        SyncCrossbowEquipment(player, hand);
        player.Dimension.Broadcast(new PlaySoundPacket {
            Name = "crossbow.loading.end",
            Position = player.Position
        }, player.Position);
    }

    private void SyncCrossbowEquipment(Player player, HandSlot hand) {
        if (hand == HandSlot.Offhand) {
            player.Dimension.Broadcast(CreateOffhandEquipment(), player);
            return;
        }

        player.Dimension.Broadcast(new MobEquipmentPacket {
            TargetRuntimeId = player.RuntimeId,
            Item = Inventory.GetItem(SelectedSlot)?.ToNetworkStackDescriptor() ?? new(),
            Slot = SelectedSlot,
            SelectedSlot = SelectedSlot,
            ContainerId = (byte)ContainerId.Inventory
        }, player);
    }

    internal void ReleaseCrossbow(ItemStack crossbow, ulong currentTick, bool completed) {
        if (!ReferenceEquals(chargingCrossbow, crossbow)) return;

        if (completed) {
            if (currentTick + 2 >= crossbowReadyTick) crossbowChargeConfirmed = true;
        } else if (!crossbowChargeConfirmed && currentTick + 2 < crossbowReadyTick) {
            StopCrossbow();
        }
    }

    internal void StopCrossbow(HandSlot? hand = null) {
        if (chargingCrossbow is null || hand is not null && chargingCrossbowHand != hand) return;

        chargingCrossbow = null;
        crossbowChargeConfirmed = false;
        Entity.SetFlag(ActorFlag.UsingItem, false);
    }
}
