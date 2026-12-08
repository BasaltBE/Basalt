using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Effects;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.BlockActors;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Basalt.Items.Enchantments;
using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Basalt.Items.Enchantments.Vanilla;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Logging;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Network.Handlers;

[Warmup]
internal sealed class InventoryTransactionHandler {
    private const float BlockReachSquared = 6 * 6;
    [ThreadStatic]
    private static UpdateBlockPacket? blockUpdate;

    public void Handle(NetworkPeer peer, Player? player, InventoryTransactionPacket packet) {
        if (player is null) throw new InvalidDataException("Inventory transaction arrived before player login.");
        using Lock.Scope tickSync = player.TickSync.EnterScope();
        if (player.Disposed || !player.Spawned) return;

        player.GetTrait<PlayerInventoryTrait>()?.QueueTransaction(
            packet.Transaction,
            packet.LegacyRequestId,
            packet.LegacySetItemSlots
        );
    }

    internal static void ProcessTransaction(
        Player player,
        InventoryTransactionData transaction,
        int legacyRequestId,
        LegacySetSlot[]? legacySetItemSlots
    ) {
        lock (player.Sync) {
            PlayerInventoryTrait? inventory = player.GetTrait<PlayerInventoryTrait>();
            if (player.Disposed || !player.Spawned || inventory is null) return;

            if (transaction is ItemReleaseInventoryTransaction release) {
                ReleaseItem(player, inventory, release);
                return;
            }

            if (transaction is NormalTransactionData normal &&
                normal.Actions.Actions.Any(action => action.Source.Type == InventorySourceType.WorldInteraction))
            {
                DropWorldItem(player, inventory, normal.Actions.Actions, legacyRequestId);
                return;
            }

            if (transaction is NormalTransactionData armorTransaction &&
                EquipArmor(player, inventory, armorTransaction.Actions.Actions))
                return;

            if (transaction is ItemUseInventoryTransaction legacyArmorUse &&
                EquipArmorFromLegacyUse(player, inventory, legacyArmorUse, legacyRequestId, legacySetItemSlots))
                return;

            if (legacyRequestId != 0 && transaction is not (ItemUseInventoryTransaction or ItemUseOnActorInventoryTransaction)) {
                player.SendPacket(new ItemStackResponsePacket {
                    Responses = [new ItemStackResponseInfo {
                        ClientRequestId = legacyRequestId,
                        Result = ItemStackNetResult.Error
                    }]
                });
                inventory.Inventory.Update();
                return;
            }

            var (slot, hand, descriptor, origin) = transaction switch {
                ItemUseInventoryTransaction use => (use.Slot, use.Hand, use.Item, use.FromPosition),
                ItemUseOnActorInventoryTransaction actor => (actor.Slot, actor.Hand, actor.Item, actor.FromPosition),
                _ => (-1, HandSlot.Mainhand, null, null)
            };
            if (transaction is ItemUseInventoryTransaction { ActionType: ItemUseInventoryTransactionActionType.Use } armorUse &&
                armorUse.Hand == HandSlot.Mainhand &&
                (uint)armorUse.Slot < inventory.Inventory.ContainerSize &&
                armorUse.Slot != inventory.SelectedSlot &&
                float.IsFinite(armorUse.FromPosition.X) && float.IsFinite(armorUse.FromPosition.Y) &&
                float.IsFinite(armorUse.FromPosition.Z) &&
                inventory.Inventory.GetItem(armorUse.Slot)?.Type.ArmorSlot is not null &&
                inventory.MatchesItem(armorUse.Slot, armorUse.Item, out _) &&
                player.GetTrait<EntityArmorTrait>() is { } armor)
            {
                armor.Equip(inventory, armorUse.Slot);
                return;
            }

            bool attack = transaction is ItemUseOnActorInventoryTransaction {
                ActionType: ItemUseOnActorInventoryTransactionActionType.Attack
            };
            bool damageItems = !player.Abilities.Get(PlayerAbility.InstantBuild);
            bool offhand = hand == HandSlot.Offhand;
            if (descriptor is null || origin is null || hand is not (HandSlot.Mainhand or HandSlot.Offhand) ||
                (offhand ? attack : (uint)slot >= 9 || slot != inventory.SelectedSlot) ||
                !float.IsFinite(origin.X) || !float.IsFinite(origin.Y) || !float.IsFinite(origin.Z))
            {
                return;
            }
            Container usedInventory = offhand ? inventory.Offhand : inventory.Inventory;
            int usedSlot = offhand ? 0 : slot;
            if (transaction is ItemUseInventoryTransaction crossbowUse &&
                (crossbowUse.ActionType == ItemUseInventoryTransactionActionType.Use ||
                 crossbowUse.ActionType == ItemUseInventoryTransactionActionType.Destroy && crossbowUse.Face == byte.MaxValue ||
                 crossbowUse.ActionType == ItemUseInventoryTransactionActionType.Place && crossbowUse.Face > 5) &&
                usedInventory.GetItem(usedSlot) is { Type.Identifier: "minecraft:crossbow" } crossbow) {
                bool legacyAirUse = crossbowUse.ActionType == ItemUseInventoryTransactionActionType.Destroy;
                bool fire = !legacyAirUse || Array.Exists(crossbowUse.Actions.Actions, action =>
                    action.Source.Type == InventorySourceType.ContainerInventory &&
                    action.Source.ContainerId == (sbyte)usedInventory.ContainerId &&
                    (offhand || action.Slot == slot) && action.FromItem.Id == descriptor.Id &&
                    (action.ToItem.Id == 0 || action.ToItem.Id == descriptor.Id &&
                     action.FromItem.UserData != action.ToItem.UserData));

                bool fired = descriptor.Id == crossbow.Type.NetworkId && descriptor.StackSize == crossbow.StackSize &&
                    inventory.UseCrossbow(player, crossbow, hand, crossbowUse.TriggerType, fire, legacyAirUse);
                if (legacyRequestId != 0) {
                    ItemStack? remaining = usedInventory.GetItem(usedSlot);
                    player.SendPacket(new ItemStackResponsePacket {
                        Responses = [new ItemStackResponseInfo {
                            ClientRequestId = legacyRequestId,
                            Result = fired ? ItemStackNetResult.Success : ItemStackNetResult.Error,
                            Containers = fired ? [new ItemStackResponseContainerInfo {
                                ContainerName = usedInventory.GetFullContainerName(),
                                Slots = [new ItemStackResponseSlotInfo {
                                    RequestedSlot = (byte)usedSlot,
                                    Slot = (byte)usedSlot,
                                    Amount = (byte)(remaining?.StackSize ?? 0),
                                    ItemStackNetId = remaining?.NetId,
                                    DurabilityCorrection = remaining?.Damage ?? 0
                                }]
                            }] : null
                        }]
                    });
                    if (!fired) usedInventory.UpdateSlot(usedSlot);
                }

                return;
            }

            ItemStack? item;
            if (attack) {
                item = inventory.Inventory.GetItem(slot);
            } else if (!inventory.MatchesItem(usedInventory, usedSlot, descriptor, out item) &&
                !(transaction is ItemUseInventoryTransaction {
                    ActionType: ItemUseInventoryTransactionActionType.Place,
                    TriggerType: ItemUseInventoryTransactionTriggerType.SimulationTick,
                    Face: <= 5
                } && item is { StackSize: > 0 } &&
                    (item.Type.PlacementPermutation is not null || item.Type.SeedCropPermutation is not null) &&
                    descriptor.Id == item.Type.NetworkId && descriptor.AuxValue == item.Metadata &&
                    descriptor.StackSize > 0 && descriptor.StackSize <= item.Type.MaxAmount)) {
                if (transaction is ItemUseInventoryTransaction { ActionType: ItemUseInventoryTransactionActionType.Place } predicted)
                    RepairPlacement(player, predicted);
                usedInventory.UpdateSlot(usedSlot);
                return;
            }

            switch (transaction) {
                case ItemUseInventoryTransaction use:
                    if (item?.Type.Identifier == "minecraft:fishing_rod" &&
                        (use.ActionType == ItemUseInventoryTransactionActionType.Use ||
                         use.ActionType == ItemUseInventoryTransactionActionType.Destroy && use.Face == byte.MaxValue ||
                         use.ActionType == ItemUseInventoryTransactionActionType.Place && use.Face > 5)) {
                        UseFishingRod(player, inventory, item, hand);
                        break;
                    }

                    if (use.ActionType == ItemUseInventoryTransactionActionType.Destroy && use.Face == byte.MaxValue &&
                        item is not null && ThrowProjectile(player, usedInventory, item, usedSlot))
                        break;

                    if (use.ActionType == ItemUseInventoryTransactionActionType.Place && use.Face > 5 &&
                        item is not null && ThrowProjectile(player, usedInventory, item, usedSlot))
                        break;

                    bool offhandChargeInAir = offhand && use.Face == byte.MaxValue &&
                        use.ActionType is ItemUseInventoryTransactionActionType.Destroy or ItemUseInventoryTransactionActionType.Place &&
                        item is not null && (item.Type.Identifier is "minecraft:bow" or "minecraft:trident" || item.Type.FoodNutrition > 0);
                    bool consumeInAir = use.Face == byte.MaxValue &&
                        use.ActionType is ItemUseInventoryTransactionActionType.Destroy or ItemUseInventoryTransactionActionType.Place &&
                        item is not null && (PotionPalette.Drink(item) ||
                            item.Type.Identifier == "minecraft:trident" || item.Type.FoodNutrition > 0 && item.Type.FoodCanAlwaysEat);
                    if (use.ActionType == ItemUseInventoryTransactionActionType.Use || offhandChargeInAir || consumeInAir) {
                        if (item?.Type.Identifier == "minecraft:bow") {
                            inventory.StartBow(player, item, hand);
                            break;
                        }

                        if (item?.Type.Identifier == "minecraft:trident") {
                            inventory.StartTrident(player, item, hand);
                            break;
                        }

                        if (item is not null && ThrowProjectile(player, usedInventory, item, usedSlot)) break;

                        if (item is not null && (item.Type.FoodNutrition > 0 || PotionPalette.Drink(item))) {
                            player.GetTrait<PlayerHungerTrait>()?.StartEating(usedSlot, item, hand);
                            break;
                        }

                        int durabilityDamage = item?.Type.MaxDurability > 0 && item.Type.ArmorSlot is null ? 1 : 0;
                        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
                            PlayerItemUseEvent itemUse = new(player, item, PlayerItemUseAction.Use, durabilityDamage);
                            player.Network.Server.Events.Emit(itemUse);
                            durabilityDamage = itemUse.DurabilityDamage;
                            if (itemUse.IsCanceled()) {
                                if (damageItems) item?.DamageDurability(durabilityDamage);
                                break;
                            }
                        }
                        player.OnUseItem(item);
                        if (damageItems) item?.DamageDurability(durabilityDamage);
                    } else if (use.ActionType == ItemUseInventoryTransactionActionType.Place) {
                        bool placed = UseItemOnBlock(player, inventory, usedInventory, usedSlot, item, use);
                        if (legacyRequestId != 0) {
                            ItemStack? remaining = usedInventory.GetItem(usedSlot);
                            player.SendPacket(new ItemStackResponsePacket {
                                Responses = [new ItemStackResponseInfo {
                                    ClientRequestId = legacyRequestId,
                                    Result = placed ? ItemStackNetResult.Success : ItemStackNetResult.Error,
                                    Containers = placed ? [new ItemStackResponseContainerInfo {
                                        ContainerName = usedInventory.GetFullContainerName(),
                                        Slots = [new ItemStackResponseSlotInfo {
                                            RequestedSlot = (byte)usedSlot,
                                            Slot = (byte)usedSlot,
                                            Amount = (byte)(remaining?.StackSize ?? 0),
                                            ItemStackNetId = remaining?.NetId
                                        }]
                                    }] : null
                                }]
                            });
                        }
                    }
                    break;
                case ItemUseOnActorInventoryTransaction actor:
                    if (actor.ActionType is not (ItemUseOnActorInventoryTransactionActionType.Interact or
                        ItemUseOnActorInventoryTransactionActionType.ItemInteract or
                        ItemUseOnActorInventoryTransactionActionType.Attack) ||
                        !float.IsFinite(actor.HitPosition.X) || !float.IsFinite(actor.HitPosition.Y) ||
                        !float.IsFinite(actor.HitPosition.Z))
                    {

                        return;
                    }

                    Entity? target = player.Dimension.GetEntity(actor.RuntimeId);
                    if (player.Dead || target is null || target.Dead || ReferenceEquals(target, player) ||
                        target is Player targetPlayer && (targetPlayer.Disposed || !targetPlayer.Spawned ||
                        !ReferenceEquals(targetPlayer.Dimension, player.Dimension)))
                    {

                        return;
                    }
                    if (attack && (player.GameType == GameType.Spectator ||
                        target is Player { GameType: GameType.Spectator }))
                    {
                        return;
                    }

                    float targetWidth = target.CollisionWidth;
                    float targetHeight = target.GetCollisionHeight();
                    float eyeX = player.Position.X;
                    float eyeY = player.Position.Y + player.GetEyeHeight();
                    float eyeZ = player.Position.Z;
                    float closestX = Math.Clamp(eyeX, target.Position.X - targetWidth * 0.5f, target.Position.X + targetWidth * 0.5f);
                    float closestY = Math.Clamp(eyeY, target.Position.Y, target.Position.Y + targetHeight);
                    float closestZ = Math.Clamp(eyeZ, target.Position.Z - targetWidth * 0.5f, target.Position.Z + targetWidth * 0.5f);
                    float distanceX = eyeX - closestX;
                    float distanceY = eyeY - closestY;
                    float distanceZ = eyeZ - closestZ;
                    float distanceSquared = distanceX * distanceX + distanceY * distanceY + distanceZ * distanceZ;
                    float reach = player.InputMode == InputMode.Touch ? 6 : player.GameType == GameType.Creative ? 5 : 3;
                    if (!float.IsFinite(distanceSquared) || distanceSquared > reach * reach) {

                        return;
                    }

                    if (attack) {
                        int durabilityDamage = item?.Type.AttackDurabilityDamage ?? 0;
                        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
                            PlayerItemUseEvent itemUse = new(player, item, PlayerItemUseAction.Attack, durabilityDamage);
                            player.Network.Server.Events.Emit(itemUse);
                            durabilityDamage = itemUse.DurabilityDamage;
                            if (itemUse.IsCanceled()) {
                                if (damageItems) item?.DamageDurability(durabilityDamage, DurabilityCause.AttackEntity);
                                break;
                            }
                        }
                        PerformMeleeAttack(player, target, item, durabilityDamage, damageItems);
                    } else if (actor.ActionType == ItemUseOnActorInventoryTransactionActionType.Interact)
                        player.OnUseItemOnEntity(item, target, actor.HitPosition);
                    if (transaction is ItemUseOnActorInventoryTransaction
                        {
                            ActionType: ItemUseOnActorInventoryTransactionActionType.ItemInteract
                        })
                    {
                        int durabilityDamage = item?.Type.MaxDurability > 0 ? 1 : 0;
                        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
                            PlayerItemUseEvent itemUse = new(player, item, PlayerItemUseAction.UseOnEntity, durabilityDamage);
                            player.Network.Server.Events.Emit(itemUse);
                            durabilityDamage = itemUse.DurabilityDamage;
                            if (itemUse.IsCanceled()) {
                                if (damageItems) item?.DamageDurability(durabilityDamage);
                                break;
                            }
                        }
                        player.OnUseItemOnEntity(item, target, actor.HitPosition);
                        if (damageItems) item?.DamageDurability(durabilityDamage);
                    }
                    break;
            }
        }
    }

    private static void PerformMeleeAttack(Player player, Entity target, ItemStack? item, int durabilityDamage, bool damageItems) {
        player.OnAttack(target, item);
        if (player.Dead) return;
        if (item is not null) LungeEnchantment.OnJab(player, item);

        if (target.GetTrait<EntityHealthTrait>() is not { } health) {
            if (damageItems) item?.DamageDurability(durabilityDamage, DurabilityCause.AttackEntity);
            return;
        }

        float baseDamage = (player.Attributes.Get("minecraft:attack_damage")?.Current ?? 1) + (item?.Type.AttackDamageBonus ?? 0);
        baseDamage = player.GetTrait<EntityEffectTrait>()?.ModifyMeleeDamage(baseDamage) ?? baseDamage;
        EnchantAttackEntityContext enchantments = default;
        if (item is not null) {
            enchantments = new(item, target);
            SharpnessEnchantment.OnAttackEntity(ref enchantments);
            FireAspectEnchantment.OnAttackEntity(ref enchantments);
            SmiteEnchantment.OnAttackEntity(ref enchantments);
            BaneOfArthropodsEnchantment.OnAttackEntity(ref enchantments);
            ImpalingEnchantment.OnAttackEntity(ref enchantments);
            KnockbackEnchantment.OnAttackEntity(ref enchantments);
        }

        int breach = item?.GetEnchantmentLevel(EnchantmentPalette.Breach) ?? 0;

        float sharpnessBonus = enchantments.DamageBonus;

        EntityMovementTrait? attackerMovement = player.GetTrait<EntityMovementTrait>();
        EntityHealthTrait? attackerHealth = player.GetTrait<EntityHealthTrait>();
        float fallDistance = attackerHealth?.FallDistance ?? 0;
        bool maceSmash = item?.Type.Identifier == "minecraft:mace" &&
            fallDistance > 1.5f &&
            attackerMovement?.VerticalCollision != true &&
            !player.Abilities.Get(PlayerAbility.Flying) &&
            !player.Flags.Get(ActorFlag.Gliding);
        float smashBonus = 0;
        float densityBonus = 0;
        if (maceSmash) {
            float first = MathF.Min(fallDistance, 3);
            float second = MathF.Min(MathF.Max(fallDistance - 3, 0), 5);
            float third = MathF.Max(fallDistance - 8, 0);
            smashBonus = first * 4 + second * 2 + third;
            int density = item!.GetEnchantmentLevel(EnchantmentPalette.Density);
            if (density > 0) densityBonus = density * 0.5f * fallDistance;
        }

        bool sprinting = player.Flags.Get(ActorFlag.Sprinting);
        bool critical = !sprinting && IsCriticalHit(player, attackerMovement, attackerHealth);
        float damage = (baseDamage + smashBonus) * (critical ? 1.5f : 1);
        damage += sharpnessBonus + densityBonus + enchantments.TargetDamageBonus;

        int extraKnockback = enchantments.Knockback + (sprinting ? 1 : 0);
        var targetDimension = target.SpawnedDimension;

        if (!health.ApplyDamage(
            damage,
            EntityDamageCause.Entity,
            player,
            ignitionTicks: enchantments.IgnitionTicks,
            projectileMotion: null,
            extraKnockback: extraKnockback,
            breachLevel: breach
        ))
            return;

        player.GetTrait<PlayerHungerTrait>()?.AddExhaustion(0.1f);
        if (sprinting) {
            player.SetFlag(ActorFlag.Sprinting, false);
            if (attackerMovement is not null) {
                attackerMovement.Motion.X *= 0.6f;
                attackerMovement.Motion.Z *= 0.6f;
            }
        }
        if (maceSmash) attackerHealth?.ResetFallDamage();

        if (targetDimension is not null) {
            if (critical) {
                targetDimension.Broadcast(new AnimatePacket {
                    Action = AnimateAction.CriticalHit,
                    TargetActorRuntimeId = target.RuntimeId
                }, target);
            }
            if (sharpnessBonus + enchantments.TargetDamageBonus + densityBonus > 0) {
                targetDimension.Broadcast(new AnimatePacket {
                    Action = AnimateAction.MagicCriticalHit,
                    TargetActorRuntimeId = target.RuntimeId
                }, target);
            }
        }

        if (damageItems) item?.DamageDurability(durabilityDamage, DurabilityCause.AttackEntity);
    }

    private static bool IsCriticalHit(Player player, EntityMovementTrait? movement, EntityHealthTrait? health) {
        if (movement is null || movement.VerticalCollision ||
            player.GetTrait<EntityEffectTrait>()?.GetAmplifier(EffectPalette.Blindness) is not null ||
            player.Abilities.Get(PlayerAbility.Flying) ||
            player.Flags.Get(ActorFlag.Swimming) ||
            player.Flags.Get(ActorFlag.Gliding) ||
            player.Flags.Get(ActorFlag.Sleeping) ||
            player.Flags.Get(ActorFlag.Riding) ||
            player.GetFluidContact().WaterDepth > 0 ||
            IsClimbing(player))
            return false;

        return movement.Motion.Y < -0.001f || (health is { FallDistance: > 0 } && movement.Motion.Y <= 0);
    }

    private static bool IsClimbing(Player player) {
        int x = (int)MathF.Floor(player.Position.X);
        int y = (int)MathF.Floor(player.Position.Y);
        int z = (int)MathF.Floor(player.Position.Z);
        if (player.Dimension.GetChunk(x >> 4, z >> 4) is null) return false;

        return player.Dimension.GetPermutation(x, y, z).Identifier is
            "minecraft:ladder" or "minecraft:vine" or "minecraft:scaffolding" or
            "minecraft:weeping_vines" or "minecraft:twisting_vines" or "minecraft:cave_vines" or
            "minecraft:cave_vines_body_with_berries" or "minecraft:cave_vines_head_with_berries";
    }

    private static void ReleaseItem(Player player, PlayerInventoryTrait inventory, ItemReleaseInventoryTransaction release) {
        if (release.ActionType is not (ItemReleaseInventoryTransactionActionType.Release or ItemReleaseInventoryTransactionActionType.Use) ||
            release.Hand is not (HandSlot.Mainhand or HandSlot.Offhand) ||
            release.Hand == HandSlot.Mainhand && ((uint)release.Slot >= 9 || release.Slot != inventory.SelectedSlot))
            return;

        if (inventory.GetHeldItem(release.Hand) is { } food && release.Item.Id == food.Type.NetworkId) {
            if (PotionPalette.Drink(food))
                player.GetTrait<PlayerHungerTrait>()?.ReleaseDrink(release.Hand, food, release.ActionType);
            else if (release.ActionType == ItemReleaseInventoryTransactionActionType.Release && food.Type.FoodNutrition > 0)
                player.GetTrait<PlayerHungerTrait>()?.ReleaseFood(release.Hand, food);
        }

        Container usedInventory = release.Hand == HandSlot.Offhand ? inventory.Offhand : inventory.Inventory;
        int usedSlot = release.Hand == HandSlot.Offhand ? 0 : release.Slot;
        if (usedInventory.GetItem(usedSlot) is { Type.Identifier: "minecraft:trident" } trident) {
            if (inventory.MatchesItem(usedInventory, usedSlot, release.Item, out _))
                inventory.ReleaseTrident(player, release.Hand, trident);
            return;
        }

        if (usedInventory.GetItem(usedSlot) is { Type.Identifier: "minecraft:crossbow" } crossbow) {
            inventory.ReleaseCrossbow(crossbow, player.SimulationAge, release.ActionType == ItemReleaseInventoryTransactionActionType.Use);

            return;
        }

        if (release.ActionType == ItemReleaseInventoryTransactionActionType.Release &&
            inventory.MatchesItem(usedInventory, usedSlot, release.Item, out ItemStack? item) &&
            item?.Type.Identifier == "minecraft:bow")
            ReleaseBow(player, inventory, release);
    }

    private static void ReleaseBow(Player player, PlayerInventoryTrait inventory, ItemReleaseInventoryTransaction release) {
        if (inventory.ChargingBowHand != release.Hand) return;

        ItemStack? bow = inventory.ChargingBow;
        ulong startTick = inventory.BowStartTick;
        inventory.StopBow();
        if (bow is null || player.Dead || !ReferenceEquals(inventory.GetHeldItem(release.Hand), bow) ||
            player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative))
            return;

        int chargeTicks = (int)Math.Min(20, player.SimulationAge >= startTick ? player.SimulationAge - startTick : 0);
        float charge = chargeTicks / 20f;
        float power = Math.Clamp((charge * charge + charge * 2) / 3, 0, 1);
        if (power < 0.1f) return;

        ItemStack? arrow = inventory.Offhand.GetItem("minecraft:arrow") ?? inventory.Inventory.GetItem("minecraft:arrow");
        bool creative = player.Abilities.Get(PlayerAbility.InstantBuild);
        if (arrow is null && !creative) return;

        int durabilityDamage = 1;
        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent itemUse = new(player, bow, PlayerItemUseAction.Release, durabilityDamage);
            player.Network.Server.Events.Emit(itemUse);
            if (player.Dead || player.Disposed || !ReferenceEquals(inventory.GetHeldItem(release.Hand), bow) ||
                !creative && !ReferenceEquals(arrow?.Container, inventory.Inventory) && !ReferenceEquals(arrow?.Container, inventory.Offhand))
                return;

            durabilityDamage = itemUse.DurabilityDamage;
            if (itemUse.IsCanceled()) {
                if (!creative) bow.DamageDurability(durabilityDamage, DurabilityCause.ShootBow);
                return;
            }
        }

        Vec3 direction = player.GetLookDirection();
        float velocity = power * 3;
        ProjectileLaunchOptions launch = new() { Critical = charge >= 1, Pickup = !creative, ArrowMetadata = arrow?.Metadata ?? 0 };
        EnchantShootBowContext enchantments = new(bow, arrow, launch);
        PowerEnchantment.OnShootBow(ref enchantments);
        PunchEnchantment.OnShootBow(ref enchantments);
        FlameEnchantment.OnShootBow(ref enchantments);
        InfinityEnchantment.OnShootBow(ref enchantments);

        player.Dimension.LaunchProjectile(
            "minecraft:arrow",
            player,
            new Vec3 {
                X = player.Position.X + direction.X * 0.16f,
                Y = player.Position.Y + player.HeadOffset - 0.1f + direction.Y * 0.16f,
                Z = player.Position.Z + direction.Z * 0.16f
            },
            new Vec3 { X = direction.X * velocity, Y = direction.Y * velocity, Z = direction.Z * velocity },
            launch
        );
        if (!creative && enchantments.ConsumeArrow) arrow?.DecrementStack();
        if (!creative) bow.DamageDurability(durabilityDamage, DurabilityCause.ShootBow);

        player.Dimension.Broadcast(new LevelSoundEventPacket {
            SoundEvent = "bow.shoot",
            Position = player.Position,
            ActorIdentifier = "minecraft:player",
            ActorUniqueId = unchecked((long)player.RuntimeId)
        }, player);
    }

    internal static void QueueProjectileUse(Player player, PlayerInventoryTrait inventory) {
        int slot = inventory.SelectedSlot;
        if (inventory.Inventory.GetItem(slot) is not { } item ||
            item.Type.Identifier != "minecraft:fishing_rod" && ProjectileIdentifier(item) is null) return;

        inventory.QueueTransaction(new ItemUseInventoryTransaction {
            ActionType = ItemUseInventoryTransactionActionType.Use,
            TriggerType = ItemUseInventoryTransactionTriggerType.PlayerInput,
            Slot = slot,
            Hand = HandSlot.Mainhand,
            Item = item.ToNetworkStackDescriptor(),
            FromPosition = player.GetHeadPosition()
        }, 0);
    }

    private static void UseFishingRod(Player player, PlayerInventoryTrait inventory, ItemStack rod, HandSlot hand) {
        if (player.Dead || player.Disposed || player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative) ||
            !ReferenceEquals(inventory.GetHeldItem(hand), rod) ||
            player.SimulationAge < inventory.NextFishingUseTick)
            return;

        inventory.NextFishingUseTick = player.SimulationAge + 3;
        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent use = new(player, rod, PlayerItemUseAction.Use, 0);
            player.Network.Server.Events.Emit(use);
            if (use.IsCanceled() || player.Dead || player.Disposed ||
                !ReferenceEquals(inventory.GetHeldItem(hand), rod))
                return;
        }

        if (inventory.FishingHook is { } hook) {
            bool active = hook.Active(inventory);
            if (active && !ReferenceEquals(hook.Rod, rod)) return;

            inventory.FishingHook = null;
            if (active) {
                int wear = hook.ReelIn();
                if (!player.Abilities.Get(PlayerAbility.InstantBuild)) rod.DamageDurability(wear, DurabilityCause.ReelIn);
                return;
            }
            hook.Entity.Despawn();
        }

        Vec3 direction = player.GetLookDirection();
        Entity bobber = new("minecraft:fishing_hook") { Persistent = false };
        bobber.Position.X = player.Position.X + direction.X * 0.3f;
        bobber.Position.Y = player.Position.Y + player.HeadOffset - 0.1f;
        bobber.Position.Z = player.Position.Z + direction.Z * 0.3f;
        EntityMovementTrait movement = new(bobber) { Gravity = 0.03f };
        movement.Motion.X = direction.X * 0.9f;
        movement.Motion.Y = direction.Y * 0.9f;
        movement.Motion.Z = direction.Z * 0.9f;
        FishingHookTrait fishing = new(bobber, player, rod, hand, movement);
        bobber.AddTrait(movement);
        bobber.AddTrait(fishing);
        bobber.Spawn(player.Dimension);
        inventory.FishingHook = fishing;
        player.Dimension.Broadcast(new LevelSoundEventPacket {
            SoundEvent = "throw",
            Position = player.Position,
            ActorIdentifier = "minecraft:player",
            ActorUniqueId = player.UniqueId
        }, player);
    }

    private static bool ThrowProjectile(Player player, Container usedInventory, ItemStack item, int slot) {
        string? projectileIdentifier = ProjectileIdentifier(item);
        if (projectileIdentifier is null || EntityPalette.Find(projectileIdentifier) is null) return false;
        bool potion = PotionPalette.Bottle(item.Type);
        PlayerInventoryTrait? inventory = potion ? player.GetTrait<PlayerInventoryTrait>() : null;
        if (potion && (inventory is null || !ReferenceEquals(usedInventory.GetItem(slot), item) ||
            player.Dead || player.Disposed || player.SimulationAge < inventory.NextPotionThrowTick ||
            player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative)))
            return true;

        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent itemUse = new(player, item, PlayerItemUseAction.Use, 0);
            player.Network.Server.Events.Emit(itemUse);
            if (itemUse.IsCanceled() || player.Dead || player.Disposed ||
                !ReferenceEquals(usedInventory.GetItem(slot), item))
                return true;
        }

        Vec3 direction = player.GetLookDirection();
        float eyeLift = projectileIdentifier == "minecraft:eye_of_ender_signal" ? 0.5f : potion ? 0.3f : 0;
        float speed = potion ? 0.5f : 1.5f;
        if (inventory is not null) inventory.NextPotionThrowTick = player.SimulationAge + 4;
        player.Dimension.LaunchProjectile(
            projectileIdentifier,
            player,
            new Vec3 {
                X = player.Position.X,
                Y = player.Position.Y + player.HeadOffset - 0.125f,
                Z = player.Position.Z
            },
            new Vec3 {
                X = direction.X * speed,
                Y = (direction.Y + eyeLift) * speed,
                Z = direction.Z * speed
            },
            potion ? new ProjectileLaunchOptions { PotionMetadata = item.Metadata } : null
        );
        if (!player.Abilities.Get(PlayerAbility.InstantBuild)) item.DecrementStack();
        usedInventory.UpdateSlot(slot);

        if (potion) {
            player.Dimension.Broadcast(new PlaySoundPacket {
                Name = "random.bow", Position = player.Position, Volume = 0.5f, Pitch = 0.8f
            }, player.Position);
            return true;
        }

        player.Dimension.Broadcast(new LevelSoundEventPacket {
            SoundEvent = projectileIdentifier == "minecraft:wind_charge_projectile" ? "wind_charge.throw" : "throw",
            Position = player.Position,
            ActorIdentifier = "minecraft:player",
            ActorUniqueId = unchecked((long)player.RuntimeId)
        }, player);
        return true;
    }

    // idk it's prob best to add an Identifier list to avoid writing each name cause its annoyibg
    private static string? ProjectileIdentifier(ItemStack item) => item.Type.Identifier is "minecraft:red_egg" ||
        item.Type.Tags.Contains("minecraft:egg", StringComparer.Ordinal)
            ? "minecraft:egg"
            : item.Type.Identifier switch {
        "minecraft:snowball" => "minecraft:snowball",
        "minecraft:ender_pearl" => "minecraft:ender_pearl",
        "minecraft:ender_eye" => "minecraft:eye_of_ender_signal",
        "minecraft:wind_charge" => "minecraft:wind_charge_projectile",
        "minecraft:splash_potion" or "minecraft:lingering_potion" when item.Metadata < PotionPalette.Count => item.Type.Identifier,
        _ => null
    };

    private static bool EquipArmorFromLegacyUse(
        Player player,
        PlayerInventoryTrait inventory,
        ItemUseInventoryTransaction transaction,
        int legacyRequestId,
        LegacySetSlot[]? legacySetItemSlots
    ) {
        if (legacyRequestId == 0 || legacySetItemSlots is null) return false;

        byte? requestedArmorSlot = null;
        foreach (LegacySetSlot legacySlot in legacySetItemSlots) {
            if (legacySlot.ContainerEnum != ContainerEnumName.Armor) continue;
            if (legacySlot.Slots.Length != 1 || requestedArmorSlot.HasValue) return false;
            requestedArmorSlot = legacySlot.Slots[0];
        }

        if (requestedArmorSlot is not byte armorSlot) return false;

        EntityArmorTrait? armor = player.GetTrait<EntityArmorTrait>();
        InventoryAction[] actions = transaction.Actions.Actions;
        if (armor is null || transaction.ActionType != ItemUseInventoryTransactionActionType.Destroy ||
            transaction.Hand != HandSlot.Mainhand || transaction.Slot < 0 ||
            (uint)transaction.Slot >= inventory.Inventory.ContainerSize || actions.Length != 1 ||
            armorSlot >= armor.Armor.ContainerSize)
            return Reject();

        InventoryAction action = actions[0];
        ItemStack? item = inventory.Inventory.GetItem(transaction.Slot);
        ItemStack? equipped = armor.Armor.GetItem(armorSlot);
        bool valid = action.Source.Type == InventorySourceType.ContainerInventory &&
            action.Source.ContainerId == (sbyte)inventory.Inventory.ContainerId &&
            action.Slot == (uint)transaction.Slot && item?.Type.ArmorSlot == (ArmorSlot)armorSlot &&
            inventory.MatchesItem(transaction.Slot, transaction.Item, out ItemStack? usedItem) &&
            ReferenceEquals(item, usedItem) &&
            MatchesArmorStack(action.FromItem, item) &&
            (MatchesArmorStack(action.ToItem, null) || MatchesArmorStack(action.ToItem, equipped)) &&
            transaction.Item.Id == item.Type.NetworkId && transaction.Item.StackSize == item.StackSize;

        if (!valid || !armor.Equip(inventory, transaction.Slot)) return Reject();

        equipped = armor.Armor.GetItem(armorSlot);
        player.SendPacket(new ItemStackResponsePacket {
            Responses = [new ItemStackResponseInfo {
                ClientRequestId = legacyRequestId,
                Result = ItemStackNetResult.Success,
                Containers = [
                    new ItemStackResponseContainerInfo {
                        ContainerName = inventory.Inventory.GetFullContainerName(),
                        Slots = [new ItemStackResponseSlotInfo {
                            RequestedSlot = checked((byte)transaction.Slot),
                            Slot = checked((byte)inventory.Inventory.GetNetworkSlot(transaction.Slot)),
                            Amount = checked((byte)(inventory.Inventory.GetItem(transaction.Slot)?.StackSize ?? 0)),
                            ItemStackNetId = inventory.Inventory.GetItem(transaction.Slot)?.NetId
                        }]
                    },
                    new ItemStackResponseContainerInfo {
                        ContainerName = armor.Armor.GetFullContainerName(),
                        Slots = [new ItemStackResponseSlotInfo {
                            RequestedSlot = armorSlot,
                            Slot = checked((byte)armor.Armor.GetNetworkSlot(armorSlot)),
                            Amount = checked((byte)(equipped?.StackSize ?? 0)),
                            ItemStackNetId = equipped?.NetId
                        }]
                    }
                ]
            }]
        });
        return true;

        bool Reject() {
            player.SendPacket(new ItemStackResponsePacket {
                Responses = [new ItemStackResponseInfo {
                    ClientRequestId = legacyRequestId,
                    Result = ItemStackNetResult.Error
                }]
            });
            inventory.Inventory.Update();
            armor?.Armor.Update();
            return true;
        }
    }

    private static bool EquipArmor(Player player, PlayerInventoryTrait inventory, InventoryAction[] actions) {
        if (!actions.Any(static action => action.Source.ContainerId == (sbyte)ContainerId.Armor)) return false;

        EntityArmorTrait? armor = player.GetTrait<EntityArmorTrait>();
        InventoryAction? inventoryAction = null;
        InventoryAction? armorAction = null;
        bool valid = armor is not null && actions.Length == 2;
        foreach (InventoryAction action in actions) {
            if (action.Source.Type != InventorySourceType.ContainerInventory) {
                valid = false;
                continue;
            }

            if (action.Source.ContainerId == (sbyte)inventory.Inventory.ContainerId && inventoryAction is null)
                inventoryAction = action;
            else if (action.Source.ContainerId == (sbyte)ContainerId.Armor && armorAction is null) armorAction = action;
            else valid = false;
        }

        valid = valid && inventoryAction is not null && armorAction is not null &&
            inventoryAction.Slot < inventory.Inventory.ContainerSize &&
            armorAction.Slot < armor!.Armor.ContainerSize;

        if (valid) {
            int inventorySlot = (int)inventoryAction!.Slot;
            int armorSlot = (int)armorAction!.Slot;
            ItemStack? item = inventory.Inventory.GetItem(inventorySlot);
            ItemStack? equipped = armor!.Armor.GetItem(armorSlot);
            valid = item?.Type.ArmorSlot == (ArmorSlot)armorSlot &&
                MatchesArmorStack(inventoryAction.FromItem, item) &&
                MatchesArmorStack(inventoryAction.ToItem, equipped) &&
                MatchesArmorStack(armorAction.FromItem, equipped) &&
                MatchesArmorStack(armorAction.ToItem, item);

            if (valid) valid = armor.Equip(inventory, inventorySlot);
        }

        if (!valid) {
            inventory.Inventory.Update();
            armor?.Armor.Update();
        }

        return true;
    }

    private static bool MatchesArmorStack(NetworkItemStackDescriptor descriptor, ItemStack? item) =>
        item is null
            ? descriptor.Id == 0 && descriptor.StackSize == 0
            : descriptor.Id == item.Type.NetworkId && descriptor.StackSize == item.StackSize && descriptor.AuxValue == item.Metadata;

    private static void DropWorldItem(Player player, PlayerInventoryTrait inventory, InventoryAction[] actions, int legacyRequestId) {
        InventoryAction? worldAction = null;
        InventoryAction? inventoryAction = null;
        bool invalidAction = false;
        foreach (InventoryAction action in actions) {
            if (action.Source.Type == InventorySourceType.WorldInteraction) {
                if (worldAction is not null) {
                    invalidAction = true;
                    break;
                }
                worldAction = action;
            } else if (action.Source.Type == InventorySourceType.ContainerInventory &&
                action.Source.ContainerId == (sbyte)inventory.Inventory.ContainerId)
            {
                if (inventoryAction is not null) {
                    invalidAction = true;
                    break;
                }
                inventoryAction = action;
            } else {
                invalidAction = true;
                break;
            }
        }

        ItemStack? item = null;
        bool valid = !invalidAction && actions.Length == 2 && worldAction is not null && inventoryAction is not null &&
            inventoryAction.Slot < inventory.Inventory.ContainerSize &&
            inventory.MatchesItem((int)inventoryAction.Slot, inventoryAction.FromItem, out item) && item is not null;
        int amount = valid ? inventoryAction!.FromItem.StackSize - inventoryAction.ToItem.StackSize : 0;
        if (valid) {
            NetworkItemStackDescriptor from = inventoryAction!.FromItem;
            NetworkItemStackDescriptor remaining = inventoryAction.ToItem;
            NetworkItemStackDescriptor dropped = worldAction!.ToItem;
            valid = amount > 0 && amount <= item!.StackSize &&
                (remaining.StackSize == 0 || remaining.Id == from.Id && remaining.AuxValue == from.AuxValue) &&
                dropped.Id == from.Id && dropped.AuxValue == from.AuxValue && dropped.StackSize == amount;
        }

        if (!valid) {
            Logger.Scoped("Network").Warn($"Rejected item drop from {player.Username}: invalid inventory transaction.");
            inventory.Inventory.Update();
            if (legacyRequestId != 0) {
                player.SendPacket(new ItemStackResponsePacket {
                    Responses = [new ItemStackResponseInfo {
                        ClientRequestId = legacyRequestId,
                        Result = ItemStackNetResult.Error
                    }]
                });
            }
            return;
        }

        ItemStack sourceItem = item!;
        InventoryAction sourceAction = inventoryAction!;
        InventoryAction dropAction = worldAction!;
        ItemStack drop = sourceItem.Clone((ushort)amount, cloneNbt: amount != sourceItem.StackSize);
        ItemEntity droppedEntity = new(
            drop,
            player,
            dropAction.Source.Flags == InventorySourceFlags.WorldInteractionRandom
        );
        if (inventory.Inventory.TakeItem((int)sourceAction.Slot, (ushort)amount) is null) {
            Logger.Scoped("Network").Warn($"Rejected item drop from {player.Username}: source slot was empty.");
            inventory.Inventory.Update();
            if (legacyRequestId != 0) {
                player.SendPacket(new ItemStackResponsePacket {
                    Responses = [new ItemStackResponseInfo {
                        ClientRequestId = legacyRequestId,
                        Result = ItemStackNetResult.Error
                    }]
                });
            }
            return;
        }
        droppedEntity.Spawn(player.Dimension);

        if (legacyRequestId != 0) {
            ItemStack? remaining = inventory.Inventory.GetItem((int)sourceAction.Slot);
            player.SendPacket(new ItemStackResponsePacket {
                Responses = [new ItemStackResponseInfo {
                    ClientRequestId = legacyRequestId,
                    Result = ItemStackNetResult.Success,
                    Containers = [new ItemStackResponseContainerInfo {
                        ContainerName = inventory.Inventory.GetFullContainerName(),
                        Slots = [new ItemStackResponseSlotInfo {
                            RequestedSlot = (byte)sourceAction.Slot,
                            Slot = (byte)sourceAction.Slot,
                            Amount = (byte)(remaining?.StackSize ?? 0),
                            ItemStackNetId = remaining?.NetId
                        }]
                    }]
                }]
            });
        }
    }

    private static bool UseItemOnBlock(Player player, PlayerInventoryTrait inventory, Container usedInventory, int usedSlot, ItemStack? item, ItemUseInventoryTransaction use) {
        PlayerChunkRenderingTrait? rendering = player.GetTrait<PlayerChunkRenderingTrait>();
        bool heldPlacement = use.TriggerType == ItemUseInventoryTransactionTriggerType.SimulationTick;
        Vec3 click = use.ClickPosition;
        bool outsideFace = click.X < 0 || click.X > 1 || click.Y < 0 || click.Y > 1 || click.Z < 0 || click.Z > 1;
        if (use.Face > 5 || use.Position.Y < player.Dimension.MinimumY || use.Position.Y > player.Dimension.MaximumY ||
            use.ClientInteractPrediction is not (ItemUseInventoryTransactionPredictedResult.Failure or
                ItemUseInventoryTransactionPredictedResult.Success) ||
            !float.IsFinite(click.X) || !float.IsFinite(click.Y) || !float.IsFinite(click.Z) ||
            (!heldPlacement && outsideFace) ||
            rendering is null || !rendering.Viewing(use.Position.X >> 4, use.Position.Z >> 4))
        {
            RepairPlacement(player, use);
            usedInventory.UpdateSlot(usedSlot);
            return false;
        }

        if (outsideFace) {
            click.X = Math.Clamp(click.X, 0, 1);
            click.Y = Math.Clamp(click.Y, 0, 1);
            click.Z = Math.Clamp(click.Z, 0, 1);
        }

        float reachX = use.Position.X + use.ClickPosition.X - player.Position.X;
        float reachY = use.Position.Y + use.ClickPosition.Y - (player.Position.Y + player.HeadOffset);
        float reachZ = use.Position.Z + use.ClickPosition.Z - player.Position.Z;
        var clickedChunk = player.Dimension.GetChunk(use.Position.X >> 4, use.Position.Z >> 4);
        if (reachX * reachX + reachY * reachY + reachZ * reachZ > BlockReachSquared || clickedChunk is null) {
            RepairPlacement(player, use);
            usedInventory.UpdateSlot(usedSlot);
            return false;
        }

        BlockPermutation clicked = clickedChunk.GetPermutation(use.Position.X & 15, use.Position.Y, use.Position.Z & 15);
        if (unchecked((uint)clicked.Hash) != use.TargetBlockId || clicked.Identifier == "minecraft:air") {
            RepairPlacement(player, use);
            usedInventory.UpdateSlot(usedSlot);
            return false;
        }

        var itemTrait = item?.Type.Trait;
        if (itemTrait?.BeforeBlockInteraction(player, usedInventory, item!, clicked, use.Position, use.Face, usedSlot) is bool handled)
            return handled;

        if (item is not null && clicked.Identifier == "minecraft:cauldron" &&
            player.Dimension.GetBlockActor(clickedChunk, use.Position.X & 15, use.Position.Y, use.Position.Z & 15)
                is CauldronBlockActor cauldron && cauldron.OnUseItem(player, item, usedSlot))
            return true;

        if (item is not null && item.Type.Identifier == clicked.Identifier &&
            player.Abilities.Get(PlayerAbility.Build) &&
            player.Dimension.GetBlockActor(clickedChunk, use.Position.X & 15, use.Position.Y, use.Position.Z & 15)
                ?.OnUseItem(player, item, usedSlot) == true) {
            RepairPlacement(player, use);
            return true;
        }

        if (use.ClientInteractPrediction == ItemUseInventoryTransactionPredictedResult.Success && use.Hand == HandSlot.Mainhand &&
            !player.Flags.Get(ActorFlag.Sneaking))
        {
            if (player.Dimension.GetBlockActor(clickedChunk, use.Position.X & 15, use.Position.Y, use.Position.Z & 15) is { } actor) {
                actor.OnInteract(player);
                return true;
            }
            if (BlockPalette.OnInteract(clicked.Identifier, player, use.Position)) return true;
        }

        if (use.ClientInteractPrediction == ItemUseInventoryTransactionPredictedResult.Success &&
            player.GetTrait<PlayerBucketTrait>() is { } buckets &&
            buckets.UseOnBlock(usedInventory, usedSlot, item, clicked, use.Position, use.Face))
            return true;

        if (BlockPalette.OnUseItemOnBlock(
            clicked.Identifier,
            player,
            item,
            clicked,
            use.Position,
            use.Face,
            use.ClickPosition
        ))
            return true;

        if (itemTrait?.UseOnBlock(player, usedInventory, item!, use.Position, use.Face, usedSlot) is bool used)
            return used;

        BlockPermutation? permutation = item?.Type.SeedCropPermutation ?? item?.Type.PlacementPermutation;
        bool predicted = use.ClientInteractPrediction == ItemUseInventoryTransactionPredictedResult.Success;
        if (permutation is null || (!predicted && !heldPlacement)) {
            if (use.ClientInteractPrediction == ItemUseInventoryTransactionPredictedResult.Success) {
                RepairPlacement(player, use);
                usedInventory.UpdateSlot(usedSlot);
            }
            if (item?.Type.ComponentBased == true && permutation is null &&
                player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
                PlayerItemUseEvent itemUse = new(player, item, PlayerItemUseAction.UseOnBlock, 0);
                player.Network.Server.Events.Emit(itemUse);
                if (itemUse.IsCanceled()) return false;
            }
            player.OnUseItemOnBlock(item, clicked, use.Position, use.Face, use.ClickPosition);
            if (item?.Type.Identifier == "minecraft:fishing_rod") {
                UseFishingRod(player, inventory, item, use.Hand);
                return true;
            }
            if (item is not null && PotionPalette.Drink(item)) {
                player.GetTrait<PlayerHungerTrait>()?.StartEating(usedSlot, item, use.Hand);
                return true;
            }
            if (item?.Type.Identifier == "minecraft:trident") {
                inventory.StartTrident(player, item, use.Hand);
                return true;
            }
            return item is not null && ThrowProjectile(player, usedInventory, item, usedSlot);
        }

        int x = use.Position.X;
        int y = use.Position.Y;
        int z = use.Position.Z;
        string placedHalf = use.Face == 0 || (use.Face != 1 && use.ClickPosition.Y > 0.5f) ? "top" : "bottom";
        string mergedHalf = use.Face == 1 || (use.Face != 0 && use.ClickPosition.Y > 0.5f) ? "top" : "bottom";
        bool mergingSlab = false;
        if (!BlockPalette.Replaceable(clicked)) {
            if (clicked.Identifier == permutation.Identifier &&
                BlockPalette.FindDoubleSlab(permutation.Identifier, mergedHalf) is { } doubleSlab &&
                clicked.State.Values.TryGetValue("minecraft:vertical_half", out object? clickedHalf) &&
                clickedHalf is string clickedHalfName && clickedHalfName != mergedHalf)
            {
                permutation = doubleSlab;
                mergingSlab = true;
            } else {
                switch (use.Face) {
                    case 0: y--; break;
                    case 1: y++; break;
                    case 2: z--; break;
                    case 3: z++; break;
                    case 4: x--; break;
                    case 5: x++; break;
                }
            }
        }

        var chunk = player.Dimension.GetChunk(x >> 4, z >> 4);
        if (y < player.Dimension.MinimumY || y > player.Dimension.MaximumY) {
            player.SendPacket(new TextPacket {
                Type = TextMessageType.SystemMessage,
                Message = "Can not place blocks outside dimension bounds."
            });
            RepairPlacement(player, use);
            usedInventory.UpdateSlot(usedSlot);
            return false;
        }

        if (!player.Abilities.Get(PlayerAbility.Build) ||
            x < -30_000_000 || x >= 30_000_000 || z < -30_000_000 || z >= 30_000_000 ||
            chunk is null || !rendering.Viewing(x >> 4, z >> 4) ||
            permutation.Identifier == "minecraft:air" ||
            (permutation.State.Values.ContainsKey("upper_block_bit") && !BlockPalette.IsDoor(permutation.Identifier)) ||
            permutation.State.Values.ContainsKey("head_piece_bit"))
        {
            RepairPlacement(player, use);
            usedInventory.UpdateSlot(usedSlot);
            return false;
        }

        BlockPermutation existing = chunk.GetPermutation(x & 15, y, z & 15);
        if (!mergingSlab && (!BlockPalette.Replaceable(existing) || existing.Identifier == permutation.Identifier)) {
            RepairPlacement(player, use);
            usedInventory.UpdateSlot(usedSlot);
            return false;
        }

        BlockType? blockType = BlockPalette.FindType(permutation.Identifier);
        bool cornerableStairs = BlockPalette.IsCornerableStairs(permutation.Identifier);
        if (BlockPalette.IsSlab(permutation.Identifier))
            permutation = BlockPalette.Find(permutation.Identifier, permutation.State, "minecraft:vertical_half", placedHalf) ?? permutation;
        if (cornerableStairs) {
            int direction = BlockDirections.StairDirectionByYaw[(int)MathF.Floor((player.Rotation.Y + 45) / 90) & 3];
            bool upsideDown = placedHalf == "top";
            permutation = BlockPalette.Find(permutation.Identifier, permutation.State, "weirdo_direction", direction) ?? permutation;
            permutation = BlockPalette.Find(permutation.Identifier, permutation.State, "upside_down_bit", upsideDown) ?? permutation;
        }

        if (permutation.State.Values.ContainsKey("pillar_axis")) {
            string axis = use.Face is 4 or 5 ? "x" : use.Face is 2 or 3 ? "z" : "y";
            permutation = BlockPalette.Find(permutation.Identifier, permutation.State, "pillar_axis", axis) ?? permutation;
        }
        if (blockType is not null && Array.IndexOf(blockType.States, "minecraft:cardinal_direction") >= 0) {
            int facing = ((int)MathF.Floor((player.Rotation.Y + 45) / 90) & 3);
            permutation = BlockPalette.Find(
                permutation.Identifier,
                permutation.State,
                "minecraft:cardinal_direction",
                BlockDirections.CardinalDirectionByYaw[facing]
            ) ?? permutation;
        }
        if (item?.Type.SeedCropPermutation is null && permutation.State.Values.ContainsKey("facing_direction"))
            permutation = BlockPalette.Find(permutation.Identifier, permutation.State, "facing_direction", (int)use.Face) ?? permutation;

        if (!BlockPalette.OnPlace(permutation.Identifier, player, x, y, z, use.Face, use.ClickPosition, ref permutation)) {
            RepairPlacement(player, use);
            usedInventory.UpdateSlot(usedSlot);
            return false;
        }

        Span<BlockCollisionBox> boxes = stackalloc BlockCollisionBox[5];
        ReadOnlySpan<BlockCollisionBox> shape = boxes[..permutation.GetCollisionBoxes(boxes)];
        if (!shape.IsEmpty) {
            bool collision = Collides(player, shape, x, y, z);
            if (!collision) {
                foreach (Player viewer in player.Dimension.GetChunkViewers(x >> 4, z >> 4)) {
                    if (viewer.Spawned && !viewer.Disposed && viewer != player && Collides(viewer, shape, x, y, z)) {
                        collision = true;
                        break;
                    }
                }
            }
            if (collision) {
                RepairPlacement(player, use);
                usedInventory.UpdateSlot(usedSlot);
                return false;
            }
        }

        if (player.Network.Server.Events.HasSubscribers<PlayerPlaceBlockEvent>()) {
            PlayerPlaceBlockEvent placing = new(player, new BlockPos { X = x, Y = y, Z = z }, permutation, item);
            player.Network.Server.Events.Emit(placing);
            if (player.Disposed) return false;
            if (placing.IsCanceled()) {
                RepairPlacement(player, use);
                if (BlockPalette.IsDoor(permutation.Identifier)) {
                    for (uint layer = 0; layer < 2; layer++)
                        SendBlockUpdate(player, x, y + 1, z, layer, broadcast: false);
                }
                usedInventory.UpdateSlot(usedSlot);
                return false;
            }
        }

        player.Dimension.SetPermutation(x, y, z, permutation);
        BlockPalette.OnPlaced(permutation.Identifier, player.Dimension, x, y, z);
        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>())
            player.Network.Server.Events.Emit(new PlayerItemUseEvent(player, item, PlayerItemUseAction.UseOnBlock, 0));
        BlockPalette.OnNeighborUpdate(player.Dimension, x, y, z);
        Logger.Scoped("Network").Debug($"Player {player.Username} placed {permutation.Identifier} at ({x}, {y}, {z}) in {player.Dimension.Identifier}.");
        try {
            if (!player.Abilities.Get(PlayerAbility.InstantBuild)) {
                item!.DecrementStack();
                if (use.Item.NetIdVariant is int predictedNetId)
                    inventory.RememberClientRequestNetId(usedInventory, usedSlot, predictedNetId, usedInventory.GetItem(usedSlot));
            }
        } finally {
            SendBlockUpdate(player, x, y, z, 0, broadcast: true);
            player.Dimension.UpdateNeighbors(x, y, z);
            if (BlockPalette.IsDoor(permutation.Identifier))
                SendBlockUpdate(player, x, y + 1, z, 0, broadcast: true, playPlaceSound: false);
        }
        player.Dimension.PlaceBlockActor(x, y, z, permutation.Identifier, item, use.Face)?.Update();
        return true;
    }

    private static bool Collides(Player player, ReadOnlySpan<BlockCollisionBox> boxes, int x, int y, int z) {
        bool lowPose = player.Flags.Get(ActorFlag.Swimming) || player.Flags.Get(ActorFlag.Gliding) || player.Flags.Get(ActorFlag.Crawling);
        bool sneaking = player.Flags.Get(ActorFlag.Sneaking);
        float feet = player.Position.Y;
        float height = lowPose ? 0.6f : sneaking ? 1.5f : 1.8f;
        foreach (BlockCollisionBox box in boxes) {
            if (player.Position.X + 0.3f > x + box.MinX && player.Position.X - 0.3f < x + box.MaxX &&
                player.Position.Z + 0.3f > z + box.MinZ && player.Position.Z - 0.3f < z + box.MaxZ &&
                feet + height > y + box.MinY && feet < y + box.MaxY)
                return true;
        }

        return false;
    }

    private static void RepairPlacement(Player player, ItemUseInventoryTransaction use) {
        if (use.Face > 5) return;

        float dx = use.Position.X + 0.5f - player.Position.X;
        float dy = use.Position.Y + 0.5f - (player.Position.Y + player.HeadOffset);
        float dz = use.Position.Z + 0.5f - player.Position.Z;
        if (dx * dx + dy * dy + dz * dz > 8 * 8) return;

        int x = use.Position.X;
        int y = use.Position.Y;
        int z = use.Position.Z;
        for (uint layer = 0; layer < 2; layer++)
            SendBlockUpdate(player, x, y, z, layer, broadcast: false);
        switch (use.Face) {
            case 0: y--; break;
            case 1: y++; break;
            case 2: z--; break;
            case 3: z++; break;
            case 4: x--; break;
            case 5: x++; break;
        }
        for (uint layer = 0; layer < 2; layer++)
            SendBlockUpdate(player, x, y, z, layer, broadcast: false);
    }

    private static void SendBlockUpdate(Player player, int x, int y, int z, uint layer, bool broadcast,
        bool playPlaceSound = true) {
        if (y < player.Dimension.MinimumY || y > player.Dimension.MaximumY || player.Dimension.GetChunk(x >> 4, z >> 4) is not { } chunk ||
            (!broadcast && player.GetTrait<PlayerChunkRenderingTrait>()?.Viewing(x >> 4, z >> 4) != true))
            return;

        UpdateBlockPacket update = blockUpdate ?? new();
        blockUpdate = null;
        try {
            update.Position.X = x;
            update.Position.Y = y;
            update.Position.Z = z;
            BlockPermutation block = chunk.GetPermutation(x & 15, y, z & 15, (int)layer);
            update.BlockRuntimeId = unchecked((uint)block.NetworkId);
            update.Flags = UpdateBlockFlags.Neighbors | UpdateBlockFlags.Network;
            update.Layer = layer;
            if (!broadcast) {
                player.SendPacket(update);
            } else {
                LevelSoundEventPacket? sound = playPlaceSound ? new LevelSoundEventPacket {
                    SoundEvent = "place",
                    Position = new Vec3 { X = x + 0.5f, Y = y + 0.5f, Z = z + 0.5f },
                    Data = block.NetworkId,
                    ActorUniqueId = -1
                } : null;
                player.SendPacket(update);
                if (sound is not null) player.SendPacket(sound);
                player.Dimension.Broadcast(update, x >> 4, z >> 4, player, sound);
            }
        } finally {
            blockUpdate ??= update;
        }
    }
}
