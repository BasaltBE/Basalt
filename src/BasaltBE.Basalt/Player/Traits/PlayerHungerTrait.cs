using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Effects;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Nbt.Types;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(Identifiers = ["minecraft:player"])]
public sealed class PlayerHungerTrait(Entity entity) : EntityTrait(entity) {
    private const int DrinkDurationTicks = 32;
    private const string HungerAttribute = "minecraft:player.hunger";
    private const string SaturationAttribute = "minecraft:player.saturation";
    private const string ExhaustionAttribute = "minecraft:player.exhaustion";
    private const float Maximum = 20;
    private const float ExhaustionPerBlockSprinted = 0.1f;
    private const float ExhaustionPerBlockSwum = 0.01f;
    private const float ExhaustionPerJump = 0.05f;
    private const float ExhaustionForSprintJump = 0.2f;
    private const float ExhaustionPerDamage = 0.1f;
    private const float ExhaustionThreshold = 4;
    private const float NaturalHealingExhaustion = 6;
    private const ulong EffectInterval = 80;

    private float saturation;
    private float exhaustion;
    private float previousX;
    private float previousY;
    private float previousZ;
    private bool jumping;
    private int pendingFoodSlot = -1;
    private HandSlot pendingFoodHand;
    private int pendingFoodNetId;
    private ulong pendingFoodFinishAge;
    private ulong pendingFoodSoundAge;
    private bool restored;

    public float Hunger => Entity.Attributes.Get(HungerAttribute)?.Current ?? Maximum;
    public float Saturation => saturation;
    public float Exhaustion => exhaustion;

    public override void OnAdd() {
        Entity.Attributes.Set(HungerAttribute, 0, Maximum, Maximum, 0, Maximum, Maximum);
        Entity.Attributes.Set(SaturationAttribute, 0, Maximum, 0, 0, Maximum, 0);
        Entity.Attributes.Set(ExhaustionAttribute, 0, ExhaustionThreshold, 0, 0, ExhaustionThreshold, 0);
    }

    public override void OnSpawn() {
        if (!restored) Reset();
        restored = false;
        RememberPosition();
    }

    public override void OnRespawn() {
        Reset();
        RememberPosition();
    }

    public override void Read(CompoundTag entityTag) {
        if (entityTag.Get<FloatTag>("Hunger") is not { } hunger ||
            entityTag.Get<FloatTag>("Saturation") is not { } savedSaturation ||
            entityTag.Get<FloatTag>("Exhaustion") is not { } savedExhaustion)
            return;

        if (!float.IsFinite(hunger.Value) || !float.IsFinite(savedSaturation.Value) || !float.IsFinite(savedExhaustion.Value))
            return;

        Entity.Attributes.SetCurrent(HungerAttribute, Math.Clamp(hunger.Value, 0, Maximum));
        saturation = Math.Clamp(savedSaturation.Value, 0, Maximum);
        exhaustion = Math.Clamp(savedExhaustion.Value, 0, 40);
        Entity.Attributes.SetCurrent(SaturationAttribute, saturation);
        Entity.Attributes.SetCurrent(ExhaustionAttribute, Math.Min(exhaustion, ExhaustionThreshold));
        restored = true;
    }

    public override void Write(CompoundTag entityTag) {
        entityTag.Add("Hunger", new FloatTag { Value = Hunger });
        entityTag.Add("Saturation", new FloatTag { Value = saturation });
        entityTag.Add("Exhaustion", new FloatTag { Value = exhaustion });
    }

    public override void OnMove() {
        if (Entity is not Player player || player.Dead) return;

        float deltaX = Entity.Position.X - previousX;
        float deltaY = Entity.Position.Y - previousY;
        float deltaZ = Entity.Position.Z - previousZ;
        bool nowJumping = Entity.GetTrait<EntityMovementTrait>()?.Jumping ?? false;
        if (player.GameType is GameType.Survival or GameType.Adventure) {
            if (Entity.Flags.Get(ActorFlag.Swimming))
                AddExhaustion(MathF.Sqrt(deltaX * deltaX + deltaY * deltaY + deltaZ * deltaZ) * ExhaustionPerBlockSwum);
            else if (Entity.Flags.Get(ActorFlag.Sprinting))
                AddExhaustion(MathF.Sqrt(deltaX * deltaX + deltaZ * deltaZ) * ExhaustionPerBlockSprinted);

            if (nowJumping && !jumping)
                AddExhaustion(ExhaustionPerJump + (Entity.Flags.Get(ActorFlag.Sprinting) ? ExhaustionForSprintJump : 0));
        }

        jumping = nowJumping;
        RememberPosition();
    }

    public override void Tick() {
        if (Entity is not Player player || !player.Spawned || player.Disposed || player.Dead) return;

        TickEating(player);
        if (player.GameType is not (GameType.Survival or GameType.Adventure)) return;

        bool peaceful = player.Dimension.Difficulty == Difficulty.Peaceful;
        if (!peaceful) {
            while (exhaustion >= ExhaustionThreshold) {
                exhaustion -= ExhaustionThreshold;
                if (saturation > 0) saturation = Math.Max(0, saturation - 1);
                else Entity.Attributes.SetCurrent(HungerAttribute, Math.Max(0, Hunger - 1));
            }
        }
        Entity.Attributes.SetCurrent(ExhaustionAttribute, exhaustion);
        Entity.Attributes.SetCurrent(SaturationAttribute, saturation);

        if (Entity.SimulationAge % (peaceful ? 20 : EffectInterval) != 0) return;

        if (peaceful) {
            Entity.GetTrait<EntityHealthTrait>()?.Heal(1);
            return;
        }

        if (Hunger >= 18 && Entity.GetTrait<EntityHealthTrait>() is { } health && health.Current < health.Maximum) {
            health.Heal(1);
            AddExhaustion(NaturalHealingExhaustion);
        } else if (Hunger <= 0 && Entity.GetTrait<EntityHealthTrait>() is { } starvingHealth) {
            float minimum = player.Dimension.Difficulty switch {
                Difficulty.Easy => 10,
                Difficulty.Normal => 1,
                Difficulty.Hard => 0,
                _ => starvingHealth.Current
            };
            if (starvingHealth.Current > minimum)
                starvingHealth.ApplyDamage(Math.Min(1, starvingHealth.Current - minimum), EntityDamageCause.Starvation);
        }
    }

    public bool Eat(ItemStack item) {
        ArgumentNullException.ThrowIfNull(item);
        if (Entity is not Player player || player.Dead || item.Type.FoodNutrition <= 0 ||
            player.GetTrait<PlayerInventoryTrait>() is not { } inventory ||
            item.Container is not { } container ||
            (!ReferenceEquals(container, inventory.Offhand) &&
             (!ReferenceEquals(container, inventory.Inventory) || item.Slot != inventory.SelectedSlot)) ||
            Hunger >= Maximum && !item.Type.FoodCanAlwaysEat)
            return false;

        int slot = item.Slot;
        bool offhand = ReferenceEquals(container, inventory.Offhand);
        PlayerEatEvent eat = new(player, item, item.Type.FoodNutrition,
            item.Type.FoodNutrition * item.Type.FoodSaturationModifier * 2);
        if (player.Network.Server.Events.HasSubscribers<PlayerEatEvent>()) player.Network.Server.Events.Emit(eat);
        if (eat.IsCanceled() || player.Dead || player.Disposed ||
            !ReferenceEquals(container.GetItem(slot), item) ||
            ReferenceEquals(container, inventory.Inventory) && inventory.SelectedSlot != slot)
            return false;

        ItemStack? consumed = container.TakeItem(slot);
        if (consumed is null) return false;

        if (item.Type.FoodConvertsTo is { } conversion && ItemPalette.Find(conversion) is { } result) {
            ItemStack remainder = new(result);
            if (offhand && inventory.Offhand.GetItem(0) is null)
                inventory.Offhand.SetItem(0, remainder);
            else if (inventory.Inventory.AddItem(remainder) is { } remaining)
                new ItemEntity(remaining, player, randomly: false).Spawn(player.Dimension);
        }

        RestoreFood(Math.Max(0, eat.Nutrition), Math.Max(0, eat.Saturation));
        if (item.Type.FoodEffects.Length != 0 && player.GetTrait<EntityEffectTrait>() is { } effects) {
            foreach ((int id, int duration, int amplifier, float chance) in item.Type.FoodEffects) {
                if ((chance >= 1 || Random.Shared.NextSingle() < chance) && EffectPalette.Find(id) is { } effect)
                    effects.Apply(effect, duration, amplifier);
            }
        }

        return true;
    }

    internal bool RestoreFood(float nutrition, float saturationAmount) {
        float previousHunger = Hunger;
        Entity.Attributes.SetCurrent(HungerAttribute, previousHunger + nutrition);
        float nextSaturation = Math.Clamp(saturation + saturationAmount, 0, Hunger);
        bool changed = Hunger != previousHunger || nextSaturation != saturation;

        saturation = nextSaturation;
        Entity.Attributes.SetCurrent(SaturationAttribute, saturation);

        return changed;
    }

    internal void StartEating(int slot, ItemStack item, HandSlot hand = HandSlot.Mainhand) {
        ArgumentNullException.ThrowIfNull(item);
        bool drink = PotionPalette.Drink(item);
        if (Entity is not Player player || player.Dead || !player.Spawned || player.Disposed ||
            player.GameType is not (GameType.Survival or GameType.Adventure) &&
                (!drink || player.GameType != GameType.Creative) ||
            !drink && item.Type.FoodNutrition <= 0 ||
            player.GetTrait<PlayerInventoryTrait>() is not { } inventory ||
            (hand == HandSlot.Offhand ? slot != 0 : inventory.SelectedSlot != slot) ||
            !ReferenceEquals(inventory.GetHeldItem(hand), item) ||
            !drink && Hunger >= Maximum && !item.Type.FoodCanAlwaysEat) {
            CancelEating();
            return;
        }

        if (pendingFoodSlot == slot && pendingFoodHand == hand && pendingFoodNetId == item.NetId) return;

        pendingFoodSlot = slot;
        pendingFoodHand = hand;
        pendingFoodNetId = item.NetId;
        pendingFoodFinishAge = Entity.SimulationAge + (ulong)(drink ? DrinkDurationTicks : item.Type.FoodUseDurationTicks);
        pendingFoodSoundAge = Entity.SimulationAge + 4;
        player.SetFlag(ActorFlag.UsingItem, true);
    }

    internal void ReleaseFood(HandSlot hand, ItemStack item) {
        if (pendingFoodSlot >= 0 && pendingFoodHand == hand && pendingFoodNetId == item.NetId) CancelEating();
    }

    internal void ReleaseDrink(HandSlot hand, ItemStack item, ItemReleaseInventoryTransactionActionType action) {
        if (pendingFoodSlot < 0 || pendingFoodHand != hand || pendingFoodNetId != item.NetId) return;

        if (Entity is Player player && Entity.SimulationAge + 1 >= pendingFoodFinishAge) {
            pendingFoodFinishAge = Entity.SimulationAge;
            TickEating(player);
        } else if (action == ItemReleaseInventoryTransactionActionType.Release) {
            CancelEating();
        }
    }

    internal void CancelEating() {
        pendingFoodSlot = -1;
        pendingFoodNetId = 0;
        pendingFoodFinishAge = 0;
        pendingFoodSoundAge = 0;
        if (Entity is Player player) player.SetFlag(ActorFlag.UsingItem, false);
    }

    internal void AddExhaustion(float amount) {
        if (Entity is not Player player || player.GameType is not (GameType.Survival or GameType.Adventure) ||
            !float.IsFinite(amount) || amount <= 0)
            return;

        exhaustion = Math.Min(40, exhaustion + amount);
        Entity.Attributes.SetCurrent(ExhaustionAttribute, Math.Min(exhaustion, ExhaustionThreshold));
    }

    internal void Reset() {
        CancelEating();
        saturation = 0;
        exhaustion = 0;
        Entity.Attributes.SetCurrent(HungerAttribute, Maximum);
        Entity.Attributes.SetCurrent(SaturationAttribute, 0);
        Entity.Attributes.SetCurrent(ExhaustionAttribute, 0);
    }

    private void RememberPosition() {
        previousX = Entity.Position.X;
        previousY = Entity.Position.Y;
        previousZ = Entity.Position.Z;
    }

    private void TickEating(Player player) {
        if (pendingFoodSlot < 0) return;

        PlayerInventoryTrait? inventory = player.GetTrait<PlayerInventoryTrait>();
        ItemStack? item = inventory?.GetHeldItem(pendingFoodHand);
        if (inventory is null || pendingFoodHand == HandSlot.Mainhand && inventory.SelectedSlot != pendingFoodSlot ||
            item is null || item.NetId != pendingFoodNetId || player.GameType == GameType.Spectator) {
            CancelEating();
            return;
        }

        bool drink = PotionPalette.Drink(item);
        if (!drink && item.Type.FoodNutrition <= 0 ||
            player.GameType is not (GameType.Survival or GameType.Adventure) &&
                (!drink || player.GameType != GameType.Creative)) {
            CancelEating();
            return;
        }

        if (Entity.SimulationAge >= pendingFoodSoundAge && Entity.SimulationAge < pendingFoodFinishAge) {
            if (drink) {
                player.SpawnedDimension?.Broadcast(new PlaySoundPacket {
                    Name = "random.drink", Position = player.Position, Volume = 0.5f, Pitch = 1
                }, player.Position);
            } else {
                player.SpawnedDimension?.Broadcast(new LevelSoundEventPacket {
                    SoundEvent = "eat",
                    Position = player.Position,
                    ActorIdentifier = player.Type?.Identifier ?? string.Empty,
                    ActorUniqueId = unchecked((long)player.RuntimeId)
                }, player.Position);
            }

            pendingFoodSoundAge += 4;
        }

        if (Entity.SimulationAge < pendingFoodFinishAge) return;

        CancelEating();
        if (drink) FinishDrink(player, inventory, item);
        else if (Eat(item)) {
            player.SpawnedDimension?.Broadcast(new LevelSoundEventPacket {
                SoundEvent = "burp",
                Position = player.Position
            }, player.Position);
        }
    }

    private static void FinishDrink(Player player, PlayerInventoryTrait inventory, ItemStack item) {
        if (item.Container is not { } container) return;

        int slot = item.Slot;
        bool offhand = ReferenceEquals(container, inventory.Offhand);
        bool milk = item.Type.Identifier == "minecraft:milk_bucket";
        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent use = new(player, item, PlayerItemUseAction.Use, 0);
            player.Network.Server.Events.Emit(use);
            if (use.IsCanceled() || player.Dead || player.Disposed ||
                !ReferenceEquals(container.GetItem(slot), item) || !offhand && inventory.SelectedSlot != slot)
                return;
        }

        if (!player.Abilities.Get(PlayerAbility.InstantBuild)) {
            if (container.TakeItem(slot) is null) return;
            if (ItemPalette.Find(milk ? "minecraft:bucket" : "minecraft:glass_bottle") is { } empty) {
                ItemStack remainder = new(empty);
                if (container.GetItem(slot) is null) container.SetItem(slot, remainder);
                else if (inventory.Inventory.AddItem(remainder) is { } remaining)
                    new ItemEntity(remaining, player, randomly: false).Spawn(player.Dimension);
            }
        }

        if (milk) {
            player.GetTrait<EntityEffectTrait>()?.Clear();
        } else {
            PotionPalette.Find(item.Metadata).Apply(player, 1, 1);
            player.SpawnedDimension?.Broadcast(new PlaySoundPacket {
                Name = "bottle.empty", Position = player.Position, Volume = 1, Pitch = 1
            }, player.Position);
        }
    }
}
