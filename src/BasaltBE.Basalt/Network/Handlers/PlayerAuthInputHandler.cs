using System.Numerics;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.BlockActors.Types;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Effects;
using BasaltBE.Basalt.Entities.Effects.Vanilla;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Basalt.Items.Enchantments.Vanilla;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Basalt.LootTables;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using BasaltBE.Logging;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Network.Handlers;

[Warmup]
internal sealed class PlayerAuthInputHandler {
    private const float MaximumCoordinate = 30_000_000;
    private const ulong BreakToleranceTicks = 5;
    private const uint MaximumBreakDurationTicks = 6000;
    [ThreadStatic]
    private static LevelEventPacket? blockBreakEvent;
    [ThreadStatic]
    private static UpdateBlockPacket? blockUpdate;
    [ThreadStatic]
    private static LevelSoundEventPacket? blockBreakSound;
    [ThreadStatic]
    private static MovePlayerPacket? movementUpdate;
    [ThreadStatic]
    private static CorrectPlayerMovePredictionPacket? movementCorrection;

    public void Handle(NetworkPeer peer, Player? player, PlayerAuthInputPacket packet) {
        if (player is null) throw new InvalidDataException("Player auth input arrived before player login.");
        using Lock.Scope tickSync = player.TickSync.EnterScope();
        if (player.Disposed || !player.Spawned || player.Dead) return;
        EntityMovementTrait? movement = player.GetTrait<EntityMovementTrait>();
        if (movement is null) return;

        if (!float.IsFinite(packet.Position.X) || !float.IsFinite(packet.Position.Y) ||
            !float.IsFinite(packet.Position.Z) || !float.IsFinite(packet.Rotation.X) ||
            !float.IsFinite(packet.Rotation.Y) || !float.IsFinite(packet.HeadRotation) ||
            MathF.Abs(packet.Position.X) > MaximumCoordinate ||
            MathF.Abs(packet.Position.Y) > MaximumCoordinate ||
            MathF.Abs(packet.Position.Z) > MaximumCoordinate) {
            return;
        }
        bool staleInput = movement.InputTick is ulong previousTick && packet.ClientTick.Tick <= previousTick;

        Span<bool> inputs = stackalloc bool[(int)PlayerAuthInputData.SwapOffhand + 1];
        inputs.Clear();
        foreach (PlayerAuthInputData input in packet.InputData) {
            if ((uint)input >= (uint)inputs.Length) return;
            inputs[(int)input] = true;
        }

        if (staleInput) return;

        movement.InputTick = packet.ClientTick.Tick;
        if (packet.InputMode is >= InputMode.Mouse and < InputMode.Count) player.InputMode = packet.InputMode;

        if (player.TransferPendingInput) {
            float transferDeltaX = packet.Position.X - player.Position.X;
            float transferDeltaY = packet.Position.Y - player.HeadOffset - player.Position.Y;
            float transferDeltaZ = packet.Position.Z - player.Position.Z;
            if (transferDeltaX * transferDeltaX + transferDeltaY * transferDeltaY + transferDeltaZ * transferDeltaZ > 4) {
                player.GetTrait<EntityHealthTrait>()?.ResetFallDamage();

                CorrectPlayerMovePredictionPacket correction = movementCorrection ?? new();
                movementCorrection = null;
                try {
                    correction.PredictionType = RewindType.Player;
                    correction.Position.X = player.Position.X;
                    correction.Position.Y = player.Position.Y + player.HeadOffset;
                    correction.Position.Z = player.Position.Z;
                    correction.PositionDelta.X = 0;
                    correction.PositionDelta.Y = 0;
                    correction.PositionDelta.Z = 0;
                    correction.Tick = packet.ClientTick.Tick;
                    correction.OnGround = false;
                    player.SendPacket(correction);
                } finally {
                    movementCorrection ??= correction;
                }
                return;
            }

            player.TransferPendingInput = false;
            player.GetTrait<EntityHealthTrait>()?.ResetFallDamage();
        }

        PlayerInventoryTrait? playerInventory = player.GetTrait<PlayerInventoryTrait>();
        if (packet.ItemUseTransaction is { } interaction &&
            (inputs[(int)PlayerAuthInputData.PerformItemInteraction] ||
             interaction.ItemUseTransaction is {
                 ActionType: ItemUseInventoryTransactionActionType.Place,
                 TriggerType: ItemUseInventoryTransactionTriggerType.SimulationTick
             })) {
            playerInventory?.QueueTransaction(
                interaction.ItemUseTransaction,
                interaction.LegacyRequestId,
                interaction.LegacySetItemSlots
            );
        }

        if (inputs[(int)PlayerAuthInputData.StartUsingItem] &&
            playerInventory is { } foodInventory &&
            foodInventory.Inventory.GetItem(foodInventory.SelectedSlot) is { } food &&
            (food.Type.FoodNutrition > 0 || PotionPalette.Drink(food)))
            player.GetTrait<PlayerHungerTrait>()?.StartEating(foodInventory.SelectedSlot, food);

        if (inputs[(int)PlayerAuthInputData.StartUsingItem] &&
            playerInventory is { } bowInventory &&
            bowInventory.Inventory.GetItem(bowInventory.SelectedSlot) is { Type.Identifier: "minecraft:bow" } bow)
            bowInventory.StartBow(player, bow);

        if (inputs[(int)PlayerAuthInputData.StartUsingItem] &&
            playerInventory is { } tridentInventory &&
            tridentInventory.GetHeldItem(HandSlot.Mainhand) is { Type.Identifier: "minecraft:trident" } trident)
            tridentInventory.StartTrident(player, trident);

        if (inputs[(int)PlayerAuthInputData.StartUsingItem] &&
            playerInventory is { } crossbowInventory &&
            crossbowInventory.Inventory.GetItem(crossbowInventory.SelectedSlot) is { Type.Identifier: "minecraft:crossbow" } crossbow)
            crossbowInventory.StartCrossbow(player, crossbow);

        if (inputs[(int)PlayerAuthInputData.StartUsingItem] &&
            packet.ItemUseTransaction is null &&
            playerInventory is { } projectileInventory)
            InventoryTransactionHandler.QueueProjectileUse(player, projectileInventory);

        float deltaX = packet.Position.X - player.Position.X;
        float feetY = packet.Position.Y - player.HeadOffset;
        float deltaY = feetY - player.Position.Y;
        float deltaZ = packet.Position.Z - player.Position.Z;
        bool moved = deltaX != 0 || deltaY != 0 || deltaZ != 0;
        bool canceled = false;
        bool jumping = inputs[(int)PlayerAuthInputData.Jumping] || inputs[(int)PlayerAuthInputData.StartJumping];
        if (moved && player.Network.Server.Events.HasSubscribers<PlayerMoveEvent>()) {
            PlayerMoveEvent moving = new(player,
                new Vector3(player.Position.X, player.Position.Y, player.Position.Z),
                new Vector3(packet.Position.X, feetY, packet.Position.Z));
            player.Network.Server.Events.Emit(moving);
            canceled = moving.IsCanceled();
        }
        if (!canceled && jumping && !movement.Jumping && player.Network.Server.Events.HasSubscribers<PlayerJumpEvent>()) {
            PlayerJumpEvent jump = new(player);
            player.Network.Server.Events.Emit(jump);
            canceled = jump.IsCanceled();
        }
        if (player.Disposed) return;
        if (canceled) {
            CorrectPlayerMovePredictionPacket correction = movementCorrection ?? new();
            movementCorrection = null;
            try {
                correction.PredictionType = RewindType.Player;
                correction.Position.X = player.Position.X;
                correction.Position.Y = player.Position.Y + player.HeadOffset;
                correction.Position.Z = player.Position.Z;
                correction.PositionDelta.X = movement.Motion.X;
                correction.PositionDelta.Y = movement.Motion.Y;
                correction.PositionDelta.Z = movement.Motion.Z;
                correction.Tick = packet.ClientTick.Tick;
                correction.OnGround = movement.VerticalCollision && movement.Motion.Y <= 0;
                player.SendPacket(correction);
            } finally {
                movementCorrection ??= correction;
            }
            return;
        }

        bool sneaking = player.Flags.Get(ActorFlag.Sneaking);
        if (inputs[(int)PlayerAuthInputData.StartSneaking] != inputs[(int)PlayerAuthInputData.StopSneaking])
            sneaking = inputs[(int)PlayerAuthInputData.StartSneaking];
        if (sneaking != player.Flags.Get(ActorFlag.Sneaking) && player.Network.Server.Events.HasSubscribers<PlayerSneakEvent>()) {
            PlayerSneakEvent sneak = new(player, sneaking);
            player.Network.Server.Events.Emit(sneak);
            if (player.Disposed) return;
            if (sneak.IsCanceled()) {
                sneaking = player.Flags.Get(ActorFlag.Sneaking);
                bool dirty = player.Flags.Dirty;
                try {
                    player.SendPacket(player.Flags.CreateUpdate(player.RuntimeId, packet.ClientTick.Tick));
                } finally {
                    player.Flags.Dirty |= dirty;
                }
            }
        }
        player.SetFlag(ActorFlag.Sneaking, sneaking);
        player.GetTrait<PlayerInventoryTrait>()?.UpdateShield();

        if (player.GetTrait<EntityEffectTrait>()?.GetAmplifier(EffectPalette.Blindness) is not null)
            player.SetFlag(ActorFlag.Sprinting, false);
        else if (inputs[(int)PlayerAuthInputData.StartSprinting] != inputs[(int)PlayerAuthInputData.StopSprinting])
            player.SetFlag(ActorFlag.Sprinting, inputs[(int)PlayerAuthInputData.StartSprinting]);

        if (inputs[(int)PlayerAuthInputData.StartSwimming] || inputs[(int)PlayerAuthInputData.StopSwimming])
            player.SetFlag(ActorFlag.Swimming, !inputs[(int)PlayerAuthInputData.StopSwimming]);
        if (inputs[(int)PlayerAuthInputData.StartGliding] || inputs[(int)PlayerAuthInputData.StopGliding])
            player.SetFlag(ActorFlag.Gliding, !inputs[(int)PlayerAuthInputData.StopGliding]);
        if (inputs[(int)PlayerAuthInputData.StartCrawling] || inputs[(int)PlayerAuthInputData.StopCrawling])
            player.SetFlag(ActorFlag.Crawling, !inputs[(int)PlayerAuthInputData.StopCrawling]);
        player.SetFlag(ActorFlag.Emoting, inputs[(int)PlayerAuthInputData.Emoting]);
        if (!player.Abilities.Get(PlayerAbility.MayFly) || inputs[(int)PlayerAuthInputData.StopFlying])
            player.Abilities.Set(PlayerAbility.Flying, false);
        else if (inputs[(int)PlayerAuthInputData.StartFlying]) player.Abilities.Set(PlayerAbility.Flying, true);

        movement.Jumping = jumping;
        movement.HorizontalCollision = inputs[(int)PlayerAuthInputData.HorizontalCollision];
        movement.VerticalCollision = inputs[(int)PlayerAuthInputData.VerticalCollision];

        float pitch = Math.Clamp(packet.Rotation.X, -90, 90);
        float yaw = packet.Rotation.Y % 360;
        float headYaw = packet.HeadRotation % 360;
        movement.Motion.X = deltaX;
        movement.Motion.Y = deltaY;
        movement.Motion.Z = deltaZ;
        player.Position.X = packet.Position.X;
        player.Position.Y = feetY;
        player.Position.Z = packet.Position.Z;
        player.Rotation.X = pitch;
        player.Rotation.Y = yaw;
        player.HeadRotation = headYaw;
        player.SetFlag(ActorFlag.Moving, moved);

        if (inputs[(int)PlayerAuthInputData.MissedSwing] &&
            playerInventory?.Inventory.GetItem(playerInventory.SelectedSlot) is { } swungItem)
            LungeEnchantment.OnJab(player, swungItem);

        float broadcastX = player.Position.X - movement.BroadcastPosition.X;
        float broadcastY = player.Position.Y - movement.BroadcastPosition.Y;
        float broadcastZ = player.Position.Z - movement.BroadcastPosition.Z;
        bool broadcastPosition = broadcastX * broadcastX + broadcastY * broadcastY + broadcastZ * broadcastZ >=
            EntityMovementTrait.PositionBroadcastThreshold * EntityMovementTrait.PositionBroadcastThreshold;
        bool broadcastRotation = MathF.Abs(pitch - movement.BroadcastRotation.X) >= EntityMovementTrait.RotationBroadcastThreshold ||
            MathF.Abs(MathF.IEEERemainder(yaw - movement.BroadcastRotation.Y, 360)) >= EntityMovementTrait.RotationBroadcastThreshold ||
            MathF.Abs(MathF.IEEERemainder(headYaw - movement.BroadcastHeadRotation, 360)) >= EntityMovementTrait.RotationBroadcastThreshold;
        bool onGround = movement.VerticalCollision && movement.Motion.Y <= 0;
        if (broadcastPosition || broadcastRotation || onGround != movement.BroadcastOnGround) {
            MovePlayerPacket update = movementUpdate ?? new();
            movementUpdate = null;
            try {
                update.PlayerRuntimeId = player.RuntimeId;
                update.Position.X = player.Position.X;
                update.Position.Y = player.Position.Y + player.HeadOffset;
                update.Position.Z = player.Position.Z;
                update.Rotation.X = player.Rotation.X;
                update.Rotation.Y = player.Rotation.Y;
                update.HeadRotation = headYaw;
                update.OnGround = onGround;
                update.Tick = packet.ClientTick.Tick;
                player.Dimension.Broadcast(update, player, exclude: player);
                movement.BroadcastPosition = new Vector3(player.Position.X, player.Position.Y, player.Position.Z);
                movement.BroadcastRotation = new Vector2(pitch, yaw);
                movement.BroadcastHeadRotation = headYaw;
                movement.BroadcastOnGround = onGround;
            } finally {
                movementUpdate ??= update;
            }
        }
        if (moved) player.OnMove();

        int? mineBlockNetId = null;
        if (packet.ItemStackRequest is { } itemStackRequest &&
            player.GetTrait<PlayerInventoryTrait>() is { } inventory) {
            foreach (ItemStackRequestActionData action in itemStackRequest.Actions) {
                if (action is MineBlockActionData mineBlock && (uint)mineBlock.Slot < inventory.Inventory.ContainerSize) {
                    mineBlockNetId = inventory.Inventory.GetItem(mineBlock.Slot)?.NetId ?? 0;
                    break;
                }
            }
        }

        if ((inputs[(int)PlayerAuthInputData.SwapOffhand] ||
             Array.Exists(packet.PlayerBlockActions ?? [], static action => action.PlayerActionType == PlayerActionType.SwapOffhand)) &&
            playerInventory is not null)
            playerInventory.SwapOffhand(player);

        bool blockDestroyed = false;
        if (packet.PlayerBlockActions is { Length: > 0 } blockActions) {
            if (player.BreakingBlock is not null) AdvanceBlockBreak(player);
            foreach (PlayerBlockActionData action in blockActions)
                HandleBlockAction(player, action, ref blockDestroyed);
        }

        if (inputs[(int)PlayerAuthInputData.PerformItemStackRequest] && packet.ItemStackRequest is { } request) {
            ItemStackResponseInfo response = ItemStackRequestHandler.ProcessRequest(
                player,
                request,
                mineBlockNetId,
                blockDestroyed,
                out string? failureReason
            );
            if (response.Result != ItemStackNetResult.Success)
                Logger.Scoped("Network").Warn(
                    $"Rejected item stack request {request.ClientRequestId} from {player.Username}: {response.Result}" +
                    (failureReason is null ? "." : $" ({failureReason}).")
                );
            player.SendPacket(new ItemStackResponsePacket {
                Responses = [response]
            });
        }
    }

    private static void HandleBlockAction(Player player, PlayerBlockActionData action, ref bool blockDestroyed) {
        switch (action.PlayerActionType) {
            case PlayerActionType.StartUsingItem:
                if (player.GetTrait<PlayerInventoryTrait>() is { } inventory &&
                    inventory.GetHeldItem(HandSlot.Mainhand) is { } chargingItem) {
                    if (chargingItem.Type.Identifier == "minecraft:crossbow") inventory.StartCrossbow(player, chargingItem);
                    else if (chargingItem.Type.Identifier == "minecraft:trident") inventory.StartTrident(player, chargingItem);
                }
                break;
            case PlayerActionType.StartDestroyBlock:
            case PlayerActionType.CrackBlock:
                StartBlockBreak(player, action.Position);
                break;
            case PlayerActionType.ContinueDestroyBlock:
                if (player.BreakingBlock is null || !SameBlock(player.BreakingBlock, action.Position))
                    StartBlockBreak(player, action.Position);
                else if (player.BlockBreakCracking) {
                    LevelEventPacket crack = blockBreakEvent ?? new();
                    blockBreakEvent = null;
                    try {
                        crack.Position.X = action.Position.X + 0.5f;
                        crack.Position.Y = action.Position.Y + 0.5f;
                        crack.Position.Z = action.Position.Z + 0.5f;
                        crack.EventId = (int)LevelEvent.UpdateBlockCracking;
                        crack.Data = (int)Math.Max(1U, ushort.MaxValue / player.BlockBreakDurationTicks);
                        player.Dimension.Broadcast(crack, crack.Position);
                    } finally {
                        blockBreakEvent ??= crack;
                    }
                }
                break;
            case PlayerActionType.AbortDestroyBlock:
            case PlayerActionType.StopDestroyBlock:
                StopBlockBreak(player);
                break;
            case PlayerActionType.PredictDestroyBlock:
                PredictBlockBreak(player, action.Position, ref blockDestroyed);
                break;
            case PlayerActionType.CreativeDestroyBlock:
                if (player.Abilities.Get(PlayerAbility.InstantBuild)) {
                    StopBlockBreak(player);
                    blockDestroyed |= DestroyBlock(player, action.Position, dropItems: false);
                }
                break;
        }
    }

    private static void StartBlockBreak(Player player, BlockPos position) {
        bool canMine = player.Abilities.Get(PlayerAbility.Mine);
        bool validTarget = ValidBlockTarget(player, position);
        if (!canMine || !validTarget) {
            StopBlockBreak(player);
            return;
        }

        if (player.BreakingBlock is { } current && SameBlock(current, position)) return;
        StopBlockBreak(player);

        BlockPermutation block = player.Dimension.GetPermutation(position.X, position.Y, position.Z);
        uint duration = GetBlockBreakDuration(player, block);
        if (duration == 0) return;

        player.BreakingBlock = new BlockPos { X = position.X, Y = position.Y, Z = position.Z };
        player.BlockBreakPermutation = block;
        player.BlockBreakTick = player.SimulationAge;
        player.BlockBreakDurationTicks = duration;
        player.BlockBreakCracking = duration > 1;
        if (!player.BlockBreakCracking) return;

        LevelEventPacket crack = blockBreakEvent ?? new();
        blockBreakEvent = null;
        try {
            crack.Position.X = position.X + 0.5f;
            crack.Position.Y = position.Y + 0.5f;
            crack.Position.Z = position.Z + 0.5f;
            crack.EventId = (int)LevelEvent.StartBlockCracking;
            crack.Data = unchecked((int)player.RuntimeId);
            player.Dimension.Broadcast(crack, crack.Position);

            crack.EventId = (int)LevelEvent.UpdateBlockCracking;
            crack.Data = (int)Math.Max(1U, ushort.MaxValue / duration);
            player.Dimension.Broadcast(crack, crack.Position);
        } finally {
            blockBreakEvent ??= crack;
        }
    }

    internal static void AdvanceBlockBreak(Player player) {
        if (player.BreakingBlock is not { } target) return;

        if (player.Dead || !player.Abilities.Get(PlayerAbility.Mine) || !ValidBlockTarget(player, target) ||
            player.BlockBreakPermutation is not { } permutation ||
            player.Dimension.GetPermutation(target.X, target.Y, target.Z) != permutation) {
            StopBlockBreak(player);
            return;
        }

        ulong age = player.SimulationAge;
        ulong elapsed = age - player.BlockBreakTick;
        uint duration = player.BlockBreakDurationTicks;
        player.BlockBreakProgress = Math.Min(1, player.BlockBreakProgress + (double)elapsed / duration);
        player.BlockBreakTick = age;
        player.BlockBreakDurationTicks = GetBlockBreakDuration(player, permutation);
    }

    private static uint GetBlockBreakDuration(Player player, BlockPermutation block) {
        BlockType? type = BlockPalette.FindType(block.Identifier);
        if (type is null || type.Hardness < 0) return 0;

        ItemStack? tool = player.GetTrait<PlayerInventoryTrait>() is { } inventory
            ? inventory.Inventory.GetItem(inventory.SelectedSlot)
            : null;
        bool canHarvest = player.Network.Server.LootTables.CanHarvest(block.Identifier, tool);
        bool effectiveTool = tool is not null && (tool.Type.DiggerBlocks is { } targets
            ? targets.Contains(type)
            : (type.ToolTypes & tool.Type.ToolType) != 0);
        float miningSpeed = effectiveTool
            ? tool!.Type.MiningSpeed
            : 1;
        EnchantMiningContext mining = new(miningSpeed);
        if (tool is not null) EfficiencyEnchantment.OnMineBlock(tool, ref mining);

        if (player.GetTrait<EntityEffectTrait>() is { } effects) {
            int haste = effects.GetAmplifier(EffectPalette.Haste) ?? -1;
            int conduitPower = effects.GetAmplifier(EffectPalette.ConduitPower) ?? -1;
            int speedBoost = Math.Max(haste, conduitPower);
            if (speedBoost >= 0) mining.Speed *= HasteEffect.MiningMultiplier(speedBoost);

            if (effects.GetAmplifier(EffectPalette.MiningFatigue) is int fatigue)
                mining.Speed *= MiningFatigueEffect.MiningMultiplier(fatigue);
        }

        if (player.GetFluidContact().HeadInWater) {
            if (player.GetTrait<EntityArmorTrait>()?.Armor.GetItem((int)ArmorSlot.Head) is { } helmet)
                AquaAffinityEnchantment.OnMineBlock(helmet, ref mining);
            mining.Speed *= mining.SubmergedMultiplier;
        }
        if (player.GetTrait<EntityMovementTrait>() is { } movement &&
            (!movement.VerticalCollision || movement.Motion.Y > 0))
            mining.Speed *= 0.2f;

        return BreakDurationTicks(type.Hardness, mining.Speed, canHarvest);
    }

    private static void PredictBlockBreak(Player player, BlockPos position, ref bool blockDestroyed) {
        BlockPos target = position.X == 0 && position.Y == 0 && position.Z == 0 && player.BreakingBlock is { } active
            ? active
            : position;
        if (!ValidBlockTarget(player, target)) {
            StopBlockBreak(player);
            return;
        }
        if (!player.Abilities.Get(PlayerAbility.Mine)) {
            StopBlockBreak(player);
            SendBlockUpdate(player, target.X, target.Y, target.Z);
            return;
        }
        if (player.Abilities.Get(PlayerAbility.InstantBuild)) {
            StopBlockBreak(player);
            blockDestroyed |= DestroyBlock(player, target, dropItems: false);
            return;
        }

        uint duration = player.BlockBreakDurationTicks;
        bool valid = player.BreakingBlock is { } breaking && SameBlock(breaking, target) && duration > 0 &&
            (duration <= 1 || player.BlockBreakProgress + (double)BreakToleranceTicks / duration >= 1);

        if (valid) {
            StopBlockBreak(player);
            blockDestroyed |= DestroyBlock(player, target);
        } else {
            StopBlockBreak(player);
            SendBlockUpdate(player, target.X, target.Y, target.Z);
        }
    }

    private static bool DestroyBlock(Player player, BlockPos position, bool dropItems = true) {
        if (!ValidBlockTarget(player, position)) {
            SendBlockUpdate(player, position.X, position.Y, position.Z);
            return false;
        }

        BlockPermutation block = player.Dimension.GetPermutation(position.X, position.Y, position.Z);
        if (block == BlockStorage.Air) {
            SendBlockUpdate(player, position.X, position.Y, position.Z);
            return false;
        }

        bool upperDoor = BlockPalette.IsDoor(block.Identifier) &&
            block.State.Values.GetValueOrDefault("upper_block_bit") is true;

        ItemStack? tool = player.GetTrait<PlayerInventoryTrait>() is { } inventory
            ? inventory.Inventory.GetItem(inventory.SelectedSlot)
            : null;
        if (player.Abilities.Get(PlayerAbility.InstantBuild) && tool?.Type.CanDestroyInCreative == false) {
            SendBlockUpdate(player, position.X, position.Y, position.Z);
            return false;
        }
        int durabilityDamage = dropItems ? tool?.Type.BlockDurabilityDamage ?? 0 : 0;
        if (dropItems && player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent itemUse = new(player, tool, PlayerItemUseAction.BreakBlock, durabilityDamage);
            player.Network.Server.Events.Emit(itemUse);
            durabilityDamage = itemUse.DurabilityDamage;
            if (itemUse.IsCanceled()) {
                tool?.DamageDurability(durabilityDamage, DurabilityCause.BreakBlock);
                SendBlockUpdate(player, position.X, position.Y, position.Z);
                return false;
            }
        }

        int x = position.X;
        int y = position.Y;
        int z = position.Z;
        Chunk chunk = player.Dimension.GetChunk(x >> 4, z >> 4)!;
        BlockActor? actor = player.Dimension.GetBlockActor(chunk, x & 15, y, z & 15);
        if (actor is not null && !actor.CanRemove()) {
            SendBlockUpdate(player, x, y, z);
            return false;
        }

        if (player.Network.Server.Events.HasSubscribers<PlayerBreakBlockEvent>()) {
            PlayerBreakBlockEvent breaking = new(player, new BlockPos { X = x, Y = y, Z = z }, block, tool);
            player.Network.Server.Events.Emit(breaking);
            if (player.Disposed) return false;
            if (breaking.IsCanceled()) {
                SendBlockUpdate(player, x, y, z);
                if (BlockPalette.IsDoor(block.Identifier))
                    SendBlockUpdate(player, x, y + (upperDoor ? -1 : 1), z);
                return false;
            }
        }

        ItemStack? actorDrop = null;
        if (actor is not null) {
            actor.OnBreak(player);
            if (dropItems || actor.DropsInCreative) actorDrop = actor.CreateDrop();
        }
        player.Dimension.SetPermutation(x, y, z, BlockStorage.Air);

        LevelEventPacket particles = blockBreakEvent ?? new();
        blockBreakEvent = null;
        try {
            particles.EventId = (int)LevelEvent.ParticlesDestroyBlockNoSound;
            particles.Position.X = x + 0.5f;
            particles.Position.Y = y + 0.5f;
            particles.Position.Z = z + 0.5f;
            particles.Data = block.Hash;
            player.Dimension.Broadcast(particles, particles.Position);
        } finally {
            blockBreakEvent ??= particles;
        }

        UpdateBlockPacket update = blockUpdate ?? new();
        blockUpdate = null;
        try {
            update.Position.X = x;
            update.Position.Y = y;
            update.Position.Z = z;
            update.BlockRuntimeId = unchecked((uint)BlockStorage.Air.Hash);
            update.Flags = UpdateBlockFlags.Neighbors | UpdateBlockFlags.Network;
            update.Layer = 0;

            LevelSoundEventPacket sound = blockBreakSound ?? new();
            blockBreakSound = null;
            try {
                sound.SoundEvent = "break";
                sound.Position.X = x + 0.5f;
                sound.Position.Y = y + 0.5f;
                sound.Position.Z = z + 0.5f;
                sound.Data = block.NetworkId;
                sound.ActorUniqueId = -1;
                player.Dimension.Broadcast(update, x >> 4, z >> 4, additionalPacket: sound);
            } finally {
                blockBreakSound ??= sound;
            }
        } finally {
            blockUpdate ??= update;
        }

        player.Dimension.UpdateNeighbors(x, y, z);

        EnchantBlockBreakContext enchantments = default;
        if (dropItems && !upperDoor && tool is not null) {
            enchantments = new(tool);
            FortuneEnchantment.OnBreakBlock(ref enchantments);
            SilkTouchEnchantment.OnBreakBlock(ref enchantments);
        }

        if (actorDrop is not null) {
            ItemEntity item = new(actorDrop, player, x, y, z);
            item.Spawn(player.Dimension);
        } else if (dropItems && !upperDoor) {
            ReadOnlySpan<BlockDrop> drops = player.Network.Server.LootTables.Get(
                block, tool, enchantments.FortuneLevel, enchantments.SilkTouch);
            foreach (BlockDrop drop in drops) {
                ItemType? itemType = ItemPalette.Find(drop.Identifier);
                if (itemType is null || itemType.NetworkId == 0 || itemType.MaxAmount is <= 0 or > ushort.MaxValue) continue;

                int amount = drop.MinAmount == drop.MaxAmount
                    ? drop.MinAmount
                    : (int)Random.Shared.NextInt64(drop.MinAmount, (long)drop.MaxAmount + 1);
                while (amount > 0) {
                    ushort stackSize = (ushort)Math.Min(itemType.MaxAmount, amount);
                    ItemEntity item = new(new ItemStack(itemType, stackSize), player, x, y, z);
                    item.Spawn(player.Dimension);
                    amount -= stackSize;
                }
            }
        }

        if (dropItems && !upperDoor && !enchantments.SilkTouch &&
            player.Network.Server.LootTables.CanHarvest(block.Identifier, tool)) {
            int experience = player.Network.Server.ExperienceDrops.GetBlockExperience(block.Identifier);
            player.Network.Server.ExperienceDrops.Drop(
                player.Dimension,
                new Vec3 { X = x + 0.5f, Y = y + 0.5f, Z = z + 0.5f },
                experience
            );
        }

        tool?.DamageDurability(durabilityDamage, DurabilityCause.BreakBlock);
        return true;
    }

    internal static void StopBlockBreak(Player player) {
        if (player.BreakingBlock is not { } position) return;

        if (player.BlockBreakCracking) {
            LevelEventPacket stop = blockBreakEvent ?? new();
            blockBreakEvent = null;
            try {
                stop.EventId = (int)LevelEvent.StopBlockCracking;
                stop.Position.X = position.X + 0.5f;
                stop.Position.Y = position.Y + 0.5f;
                stop.Position.Z = position.Z + 0.5f;
                stop.Data = unchecked((int)player.RuntimeId);
                player.Dimension.Broadcast(stop, stop.Position);
            } finally {
                blockBreakEvent ??= stop;
            }
        }

        player.BreakingBlock = null;
        player.BlockBreakPermutation = null;
        player.BlockBreakTick = 0;
        player.BlockBreakDurationTicks = 0;
        player.BlockBreakProgress = 0;
        player.BlockBreakCracking = false;
    }

    private static bool ValidBlockTarget(Player player, BlockPos position) {
        if (position.Y < player.Dimension.MinimumY || position.Y > player.Dimension.MaximumY ||
            player.Dimension.GetChunk(position.X >> 4, position.Z >> 4) is null)
            return false;

        float deltaX = player.Position.X - position.X - 0.5f;
        float deltaY = player.Position.Y + player.HeadOffset - position.Y - 0.5f;
        float deltaZ = player.Position.Z - position.Z - 0.5f;
        return deltaX * deltaX + deltaY * deltaY + deltaZ * deltaZ <= 36;
    }

    private static bool SameBlock(BlockPos left, BlockPos right) =>
        left.X == right.X && left.Y == right.Y && left.Z == right.Z;

    internal static uint BreakDurationTicks(float hardness, float miningSpeed, bool canHarvest) {
        if (!float.IsFinite(hardness) || hardness < 0) return 0;
        if (hardness == 0) return 1;
        if (!float.IsFinite(miningSpeed) || miningSpeed <= 0) miningSpeed = 1;
        float divisor = canHarvest ? 30f : 100f;
        if (hardness >= MaximumBreakDurationTicks * miningSpeed / divisor) return MaximumBreakDurationTicks;
        return Math.Max(1U, (uint)MathF.Ceiling(hardness * divisor / miningSpeed));
    }

    private static void SendBlockUpdate(Player player, int x, int y, int z) {
        if (y < player.Dimension.MinimumY || y > player.Dimension.MaximumY ||
            player.Dimension.GetChunk(x >> 4, z >> 4) is not { } chunk)
            return;

        UpdateBlockPacket update = blockUpdate ?? new();
        blockUpdate = null;
        try {
            update.Position.X = x;
            update.Position.Y = y;
            update.Position.Z = z;
            update.BlockRuntimeId = unchecked((uint)chunk.GetPermutation(x & 15, y, z & 15).Hash);
            update.Flags = UpdateBlockFlags.Neighbors | UpdateBlockFlags.Network;
            update.Layer = 0;
            try {
                player.SendPacket(update);
            } catch (Exception error) when (error is PeerDisconnectedException or ObjectDisposedException) {
            }
        } finally {
            blockUpdate ??= update;
        }
    }
}
