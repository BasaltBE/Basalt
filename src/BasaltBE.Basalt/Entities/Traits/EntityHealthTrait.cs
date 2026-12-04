using System.Numerics;
using BasaltBE.Basalt.Entities.Effects;
using BasaltBE.Basalt.Entities.Effects.Vanilla;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Events.Entities;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Basalt.Items.Enchantments;
using BasaltBE.Basalt.Items.Enchantments.Vanilla;
using BasaltBE.Basalt.LootTables;
using BasaltBE.Basalt.Worlds.Types;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using BasaltBE.Nbt.Types;
using GameRule = BasaltBE.Basalt.Worlds.Types.GameRule;

namespace BasaltBE.Basalt.Entities.Traits;

[EntityTraitAppliesTo(
    Identifiers = ["minecraft:player"],
    Components = ["minecraft:health"]
)]
public sealed class EntityHealthTrait(Entity entity) : EntityTrait(entity) {
    private const float DefaultHealth = 20;
    private const string AttributeName = "minecraft:health";
    private const string AbsorptionAttribute = "minecraft:absorption";
    private const ulong AttackCooldownTicks = 10;
    private const ulong DeathAnimationTicks = 20;
    private const ulong SuffocationDamageInterval = 10;
    private const ulong FallDamageGraceTicks = 40;
    private const float SafeFallDistance = 3;
    private const int FullyFrozenTicks = 140;
    private const float PositionEpsilon = 0.001f;
    private ulong? lastDamageTick;
    private float lastDamageAmount;
    private float healthBoost;
    private float? savedBoostedHealth;
    private float? savedAbsorption;
    private int frozenTicks;
    private float previousY;
    private float highestY;
    private bool falling;
    private ulong fallDamageGraceUntil;
    int fireTicks;
    int fireContactTicks;
    ulong? fireSource;
    int airSupply = 300;
    int maximumAirSupply = 300;
    int airRecovery = 300;
    int drowningInterval = 20;
    int drowningTicks;
    int sentAirSupply = -1;
    bool breathesAir = true;
    bool breathesWater;
    bool breathesLava = true;

    public int AirSupply => airSupply;
    public int MaximumAirSupply => maximumAirSupply;

    public int FireTicks => fireTicks;
    public bool Burning => fireTicks > 0;
    internal float FreezeMovementMultiplier => 1 - 0.5f * frozenTicks / FullyFrozenTicks;

    public float FallDistance { get; private set; }

    public float Current => Entity.Attributes.Get(AttributeName)?.Current ?? 0;
    public float Maximum => Entity.Attributes.Get(AttributeName)?.Maximum ?? 0;

    public override void OnAdd() {
        if (Entity.Type?.Components.Contains("minecraft:fire_immune", StringComparer.Ordinal) == true)
            Entity.SetFlag(ActorFlag.FireImmune, true);
        if (Entity.Type?.PropertiesPayload?.Components.Breathable is { } breathable) {
            double supply = breathable.TotalSupplySnakeCase ?? breathable.TotalSupply ?? 15;
            if (double.IsFinite(supply) && supply > 0) maximumAirSupply = (int)Math.Clamp(supply * 20, 1, short.MaxValue);
            double inhale = breathable.InhaleTime ?? 0;
            airRecovery = double.IsFinite(inhale) && inhale > 0
                ? (int)Math.Clamp(Math.Ceiling(maximumAirSupply / (inhale * 20)), 1, maximumAirSupply)
                : maximumAirSupply;
            double interval = breathable.SuffocateTimeSnakeCase ?? breathable.SuffocateTime ?? 0;
            if (double.IsFinite(interval) && interval > 0) drowningInterval = (int)Math.Clamp(interval * 20, 20, int.MaxValue);
            breathesAir = breathable.BreathesAir ?? true;
            breathesWater = breathable.BreathesWater ?? false;
            breathesLava = breathable.BreathesLava ?? true;
        }
        airSupply = maximumAirSupply;
        Entity.SetFlag(ActorFlag.Breathing, true);
        Entity.Flags.SetAirSupply((short)airSupply, (short)maximumAirSupply);
        var component = Entity.Type?.PropertiesPayload?.Components.Health;
        double maximum = component?.Max
            ?? component?.Value?.Range?.RangeMax
            ?? component?.Value?.Value
            ?? DefaultHealth;
        double current = component?.Value?.Value
            ?? component?.Value?.Range?.RangeMax
            ?? maximum;
        if (!double.IsFinite(maximum) || maximum <= 0 || maximum > float.MaxValue ||
            !double.IsFinite(current)) {
            maximum = DefaultHealth;
            current = DefaultHealth;
        }

        Entity.Attributes.Set(
            AttributeName,
            0,
            (float)maximum,
            (float)Math.Clamp(current, 0, maximum),
            0,
            (float)maximum,
            (float)maximum
        );
    }

    public override void OnSpawn() {
        sentAirSupply = -1;
        ResetFallDamage();
    }

    public override void Read(CompoundTag entityTag) {
        if (entityTag.Get<FloatTag>("Health") is { } health && float.IsFinite(health.Value)) {
            savedBoostedHealth = health.Value > Maximum ? health.Value : null;
            Entity.Attributes.SetCurrent(AttributeName, Math.Clamp(health.Value, 0, Maximum));
        }

        savedAbsorption = entityTag.Get<FloatTag>("AbsorptionAmount") is { } absorption && float.IsFinite(absorption.Value)
            ? Math.Max(0, absorption.Value)
            : null;

        airSupply = Math.Clamp(entityTag.Get<ShortTag>("Air")?.Value ?? maximumAirSupply, 0, maximumAirSupply);
        drowningTicks = 0;
        sentAirSupply = -1;
        Entity.Flags.SetAirSupply((short)airSupply, (short)maximumAirSupply);
        Extinguish();
        if (entityTag.Get<ShortTag>("Fire") is { Value: > 0 } fire &&
            !Entity.Flags.Get(ActorFlag.FireImmune) &&
            !(Entity is Player player && player.Abilities.Get(PlayerAbility.Invulnerable))) {
            fireTicks = fire.Value;
            Entity.SetFlag(ActorFlag.OnFire, true);
        }
    }

    public override void Write(CompoundTag entityTag) {
        EntityEffectTrait? effects = Entity.GetTrait<EntityEffectTrait>();
        float current = effects?.GetAmplifier(EffectPalette.HealthBoost) is not null
            ? savedBoostedHealth ?? Current
            : Current;
        entityTag.Add("Health", new FloatTag { Value = current });

        float? absorption = savedAbsorption ?? Entity.Attributes.Get(AbsorptionAttribute)?.Current;
        if (absorption is float amount && effects?.GetAmplifier(EffectPalette.Absorption) is not null)
            entityTag.Add("AbsorptionAmount", new FloatTag { Value = amount });

        entityTag.Add("Fire", new ShortTag { Value = checked((short)fireTicks) });
        entityTag.Add("Air", new ShortTag { Value = checked((short)airSupply) });
    }

    public override void OnRespawn() {
        savedBoostedHealth = null;
        savedAbsorption = null;
        frozenTicks = 0;
        Entity.Flags.FreezingEffectStrength = 0;
        Entity.Flags.Dirty = true;

        sentAirSupply = -1;
        Extinguish();
        airSupply = maximumAirSupply;
        drowningTicks = 0;
        Entity.SetFlag(ActorFlag.Breathing, true);
        Entity.Flags.SetAirSupply((short)airSupply, (short)maximumAirSupply);
        ResetFallDamage();
    }

    public bool Ignite(int ticks, Entity? source = null) {
        Entity.SpawnedDimension?.World?.CheckOwnership();
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);
        if (Entity.Dead || Entity.Flags.Get(ActorFlag.FireImmune) ||
            Entity is Player player && player.Abilities.Get(PlayerAbility.Invulnerable))
            return false;
        ticks = Math.Min(ticks, short.MaxValue);
        if (Entity.GetTrait<EntityArmorTrait>() is { } armor)
            ticks = FireProtectionEnchantment.OnIgnite(armor.Armor, ticks);
        if (ticks <= fireTicks) return false;
        fireTicks = ticks;
        fireSource = source is not null && ReferenceEquals(source.SpawnedDimension, Entity.SpawnedDimension) ? source.RuntimeId : null;
        Entity.SetFlag(ActorFlag.OnFire, true);
        return true;
    }

    public void Extinguish() {
        Entity.SpawnedDimension?.World?.CheckOwnership();
        fireTicks = 0;
        fireContactTicks = 0;
        fireSource = null;
        Entity.SetFlag(ActorFlag.OnFire, false);
    }

    public override void Tick() {
        if (Entity.Dead || (Entity is Player currentPlayer ? currentPlayer.Dimension : Entity.SpawnedDimension) is not { } dimension)
            return;

        EntityEffectTrait? activeEffects = Entity.GetTrait<EntityEffectTrait>();
        bool freezing = activeEffects?.GetAmplifier(EffectPalette.Freezing) is not null;
        if (freezing || frozenTicks > 0) {
            bool protectedFromFreezing = Burning;
            if (!protectedFromFreezing && Entity.GetTrait<EntityArmorTrait>() is { } armor) {
                for (int slot = 0; slot < armor.Armor.ContainerSize; slot++) {
                    if (armor.Armor.GetItem(slot)?.Type.Identifier.StartsWith("minecraft:leather_", StringComparison.Ordinal) != true)
                        continue;

                    protectedFromFreezing = true;
                    break;
                }
            }

            int previous = frozenTicks;
            frozenTicks = freezing && !protectedFromFreezing
                ? Math.Min(FullyFrozenTicks, frozenTicks + 1)
                : Math.Max(0, frozenTicks - 2);
            if (previous != frozenTicks) {
                Entity.Flags.FreezingEffectStrength = (float)frozenTicks / FullyFrozenTicks;
                Entity.Flags.Dirty = true;
            }

            if (frozenTicks == FullyFrozenTicks && Entity.SimulationAge % 40 == 0) {
                bool vulnerable = Entity.Type?.Identifier is "minecraft:blaze" or "minecraft:magma_cube" or "minecraft:strider";
                ApplyDamage(vulnerable ? 7.5f : 1.5f, EntityDamageCause.Freezing);
                if (Entity.Dead) return;
            }
        }

        FluidContact contact = Entity.GetFluidContact();
        bool invulnerable = Entity is Player protectedPlayer && protectedPlayer.Abilities.Get(PlayerAbility.Invulnerable);

        EntityEffectTrait? effects = invulnerable || !contact.HeadInWater ? null : activeEffects;
        bool breathing = invulnerable || (contact.HeadInLava ? breathesLava : breathesAir);
        if (!invulnerable && contact.HeadInWater) {
            breathing = breathesWater ||
                effects?.GetAmplifier(EffectPalette.WaterBreathing) is not null ||
                effects?.GetAmplifier(EffectPalette.ConduitPower) is not null;
        }

        bool airPaused = !breathing && effects?.GetAmplifier(EffectPalette.BreathOfTheNautilus) is not null;
        Entity.SetFlag(ActorFlag.Breathing, breathing || airPaused);

        if (breathing) {
            airSupply = Math.Min(maximumAirSupply, airSupply + airRecovery);
            drowningTicks = 0;
        } else if (airPaused) {
            drowningTicks = 0;
        } else if (!contact.HeadInWater ||
            Entity.GetTrait<EntityArmorTrait>()?.Armor.GetItem((int)ArmorSlot.Head) is not { } helmet ||
            RespirationEnchantment.OnAirLoss(helmet)) {
            if (airSupply > 0) airSupply--;
            else if (++drowningTicks >= drowningInterval) {
                drowningTicks = 0;
                ApplyDamage(2, EntityDamageCause.Drowning);
            }
        }
        if (sentAirSupply < 0 || airSupply != sentAirSupply &&
            (airSupply == 0 || airSupply == maximumAirSupply || Entity.SimulationAge % 10 == 0)) {
            sentAirSupply = airSupply;
            Entity.Flags.SetAirSupply((short)airSupply, (short)maximumAirSupply);
        }
        if (Entity.Dead) return;

        if (!invulnerable && Entity.SimulationAge % 10 == 0 && !Entity.Flags.Get(ActorFlag.Sneaking) &&
            Entity.GetTrait<EntityMovementTrait>() is { } movement &&
            (Entity is Player ? movement.VerticalCollision && movement.Motion.Y <= 0 : movement.Grounded) &&
            dimension.GetLoadedPermutation(
                (int)MathF.Floor(Entity.Position.X), (int)MathF.Floor(Entity.Position.Y - 0.001f), (int)MathF.Floor(Entity.Position.Z)
            ) is { Identifier: "minecraft:magma" })
            ApplyDamage(1, EntityDamageCause.Magma);
        if (Entity.Dead) return;

        if (Entity.Flags.Get(ActorFlag.FireImmune) || invulnerable) {
            if (Burning) Extinguish();
        } else {
            bool water = contact.WaterDepth > 0;
            bool lava = contact.LavaDepth > 0;
            bool fire = contact.Fire;
            bool soulFire = contact.SoulFire;
            if (water) {
                Extinguish();
            } else {
                if (lava || fire) {
                    Ignite(lava ? 300 : 160);
                    if (fireContactTicks == 0) {
                        ApplyDamage(lava ? 4 : soulFire ? 2 : 1, lava ? EntityDamageCause.Lava : EntityDamageCause.Fire);
                        fireContactTicks = 10;
                    }
                    fireContactTicks--;
                } else {
                    fireContactTicks = 0;
                }
                if (fireTicks > 0) {
                    fireTicks--;
                    if (fireTicks == 0) Extinguish();
                    else if (!lava && !fire && fireTicks % 20 == 0)
                        ApplyDamage(1, EntityDamageCause.FireTick, fireSource is ulong id ? dimension.GetEntity(id) : null);
                }
            }
        }
        if (Entity is not Player player || !player.Spawned || player.Disposed || player.Dead ||
            player.GameType is not (GameType.Survival or GameType.Adventure) ||
            player.Abilities.Get(PlayerAbility.Flying) || Entity.SimulationAge % SuffocationDamageInterval != 0)
            return;

        int blockX = (int)MathF.Floor(Entity.Position.X);
        float headY = Entity.Position.Y + Entity.GetEyeHeight();
        int blockY = (int)MathF.Floor(headY);
        int blockZ = (int)MathF.Floor(Entity.Position.Z);
        if (player.Dimension.GetChunk(blockX >> 4, blockZ >> 4) is null) return;

        Span<BlockCollisionBox> boxes = stackalloc BlockCollisionBox[5];
        int count = player.Dimension.GetPermutation(blockX, blockY, blockZ).GetCollisionBoxes(boxes);
        float localX = Entity.Position.X - blockX;
        float localY = headY - blockY;
        float localZ = Entity.Position.Z - blockZ;
        for (int i = 0; i < count; i++) {
            BlockCollisionBox box = boxes[i];
            if (localX > box.MinX && localX < box.MaxX && localY > box.MinY && localY < box.MaxY &&
                localZ > box.MinZ && localZ < box.MaxZ) {
                ApplyDamage(1, EntityDamageCause.Suffocation);
                break;
            }
        }
    }

    public override void OnMove() {
        if (Entity is not Player player || player.Dead || player.Position.Y < player.Dimension.MinimumY ||
            Entity.GetFluidContact().WaterDepth > 0) {
            ResetFallDamage();
            return;
        }

        EntityEffectTrait? effects = Entity.GetTrait<EntityEffectTrait>();
        if (Entity.SimulationAge < fallDamageGraceUntil ||
            effects?.GetAmplifier(EffectPalette.SlowFalling) is not null ||
            effects?.GetAmplifier(EffectPalette.Levitation) is not null) {
            ResetFallDamage();
            return;
        }

        float currentY = Entity.Position.Y;
        float deltaY = currentY - previousY;
        if (deltaY > PositionEpsilon) {
            if (!falling || currentY > highestY) highestY = currentY;
            falling = false;
            FallDistance = 0;
        } else if (deltaY < -PositionEpsilon) {
            if (!falling) {
                highestY = previousY;
                falling = true;
            }
            FallDistance = Math.Max(0, highestY - currentY);
        }

        previousY = currentY;
        if (falling && Entity.GetTrait<EntityMovementTrait>()?.VerticalCollision == true && deltaY <= 0) Land(player);
    }

    public bool ApplyDamage(float amount, EntityDamageCause cause, Entity? source = null, int ignitionTicks = 0) =>
        ApplyDamage(amount, cause, source, ignitionTicks, null);

    internal bool ApplyDamage(
        float amount,
        EntityDamageCause cause,
        Entity? source,
        int ignitionTicks,
        Vector3? projectileMotion,
        int extraKnockback = 0,
        int breachLevel = 0,
        bool bypassShield = false
    ) {
        Entity.SpawnedDimension?.World?.CheckOwnership();
        ArgumentOutOfRangeException.ThrowIfNegative(ignitionTicks);
        if (!float.IsFinite(amount) || amount <= 0 || Entity.Dead ||
            Entity.Attributes.Get(AttributeName) is not { } health)
            return false;
        if (Entity.Invulnerable && cause != EntityDamageCause.Void && source is not Player { GameType: GameType.Creative })
            return false;

        if (Entity is Player invulnerablePlayer && invulnerablePlayer.Abilities.Get(PlayerAbility.Invulnerable) &&
            cause != EntityDamageCause.Void)
            return false;

        EntityEffectTrait? effects = Entity.GetTrait<EntityEffectTrait>();
        if (cause is EntityDamageCause.Fire or EntityDamageCause.FireTick or EntityDamageCause.Lava or EntityDamageCause.Magma &&
            (Entity.Flags.Get(ActorFlag.FireImmune) || effects?.GetAmplifier(EffectPalette.FireResistance) is not null))
            return false;
        if (cause == EntityDamageCause.Magma &&
            Entity.GetTrait<EntityArmorTrait>()?.Armor.GetItem((int)ArmorSlot.Feet) is { } boots &&
            FrostWalkerEnchantment.PreventsMagmaDamage(boots))
            return false;

        bool entityHit = cause is EntityDamageCause.Entity or EntityDamageCause.Projectile;
        if (entityHit && !bypassShield && Entity.GetTrait<PlayerInventoryTrait>() is { } shieldInventory) {
            float sourceX = source is null ? 0 : source.Position.X - Entity.Position.X;
            float sourceZ = source is null ? 0 : source.Position.Z - Entity.Position.Z;
            if (cause == EntityDamageCause.Projectile && projectileMotion is { } incoming) {
                sourceX = -incoming.X;
                sourceZ = -incoming.Z;
            }
            if (shieldInventory.BlockDamage(amount, sourceX, sourceZ)) {
                if (cause == EntityDamageCause.Entity)
                    source?.GetTrait<EntityHealthTrait>()?.ApplyKnockback(Entity, null, 0);

                return false;
            }
        }

        ulong currentTick = Entity.SimulationAge;
        bool usesDamageCooldown = entityHit ||
            cause is EntityDamageCause.Poison or EntityDamageCause.Wither or EntityDamageCause.Magic;
        bool inDamageCooldown = usesDamageCooldown && lastDamageTick is ulong previousTick &&
            currentTick >= previousTick && currentTick - previousTick < AttackCooldownTicks;
        if (inDamageCooldown && amount <= lastDamageAmount) return false;

        float baseDamage = inDamageCooldown ? amount - lastDamageAmount : amount;
        float damage = Entity.GetTrait<EntityArmorTrait>()?.ReduceDamage(baseDamage, cause, breachLevel) ?? baseDamage;

        if (cause is not (EntityDamageCause.Void or EntityDamageCause.Starvation) &&
            effects?.GetAmplifier(EffectPalette.Resistance) is int resistance)
            damage *= ResistanceEffect.DamageMultiplier(resistance);

        float absorption = cause == EntityDamageCause.Void ? 0 : Entity.Attributes.Get(AbsorptionAttribute)?.Current ?? 0;
        damage = Math.Min(damage, health.Current - health.Minimum + absorption);
        if (damage <= 0) return false;

        EntityHurtEvent hurt = new(Entity, source, damage, cause);
        if (Entity.SpawnedDimension?.Events is { } events && events.HasSubscribers<EntityHurtEvent>()) events.Emit(hurt);
        if (hurt.IsCanceled()) return false;

        float absorbed = Math.Min(absorption, damage);
        float current = health.Current - (damage - absorbed);
        EntityDeathEvent? death = null;
        if (current <= health.Minimum) {
            death = new EntityDeathEvent(Entity, source, cause);
            if (Entity.SpawnedDimension?.Events is { } deathEvents && deathEvents.HasSubscribers<EntityDeathEvent>())
                deathEvents.Emit(death);
            if (death.IsCanceled()) return false;
        }

        bool survived = death is not null && Entity is not Player && Entity.ConsumeExtraLife();
        if (ignitionTicks > 0) Ignite(ignitionTicks, source);

        if (absorbed > 0) Entity.Attributes.SetCurrent(AbsorptionAttribute, absorption - absorbed);
        Entity.Attributes.SetCurrent(AttributeName, survived ? health.Maximum : current);
        Entity.PanicUntil = Entity.SimulationAge + 100;
        Entity.PanicCause = cause is EntityDamageCause.Fire or EntityDamageCause.FireTick &&
            Entity.SpawnedDimension?.GetPermutation(
                (int)MathF.Floor(Entity.Position.X),
                (int)MathF.Floor(Entity.Position.Y - 0.001f),
                (int)MathF.Floor(Entity.Position.Z)
            ).Identifier == "minecraft:magma"
                ? "magma"
                : cause switch {
                    EntityDamageCause.FireTick => "fire_tick",
                    EntityDamageCause.Entity => "entity_attack",
                    EntityDamageCause.Projectile => "projectile",
                    _ => cause.ToString().ToLowerInvariant()
                };
        if (Entity is Player) Entity.GetTrait<PlayerHungerTrait>()?.AddExhaustion(damage * 0.1f);
        if (usesDamageCooldown) {
            lastDamageAmount = amount;
            if (!inDamageCooldown) lastDamageTick = currentTick;
        }
        Entity.OnHurt(hurt);
        if (Entity.SpawnedDimension is { } dimension) {
            dimension.Broadcast(new ActorEventPacket {
                TargetRuntimeId = Entity.RuntimeId,
                Event = ActorEvent.Hurt,
                Data = (int)(entityHit
                    ? ActorDamageCause.EntityAttack
                    : ActorDamageCause.None)
            }, Entity);
            dimension.Broadcast(new LevelSoundEventPacket {
                SoundEvent = death is not null && !survived && Entity is not Player ? "death" : "hurt",
                Position = Entity.Position,
                ActorIdentifier = Entity.Type?.Identifier ?? string.Empty,
                IsBaby = Entity.Flags.Get(ActorFlag.Baby),
                ActorUniqueId = Entity.UniqueId
            }, Entity);
            if (entityHit && source is not null) {
                dimension.Broadcast(new LevelSoundEventPacket {
                    SoundEvent = "attack",
                    Position = source.Position,
                    ActorIdentifier = source.Type?.Identifier ?? string.Empty,
                    ActorUniqueId = unchecked((long)source.RuntimeId)
                }, source);
            }
        }

        if (death is not null) {
            if (!survived) {
                Entity.Dead = true;
                Entity.OnDeath(death);
            }
            if (!survived && death.Message is { Length: > 0 } message && Entity.SpawnedDimension is { } deathDimension &&
                deathDimension.World?.GameRules.Get(GameRule.ShowDeathMessages) != false) {
                Server? server = (Entity as Player)?.Network.Server ?? deathDimension.World?.Server;
                server?.Broadcast(new TextPacket {
                    Type = death.LocalizeMessage ? TextMessageType.Translate : TextMessageType.Raw,
                    Localize = death.LocalizeMessage,
                    Message = message,
                    Parameters = death.MessageParameters
                });
            }

            if (Entity is Player player && Entity.SpawnedDimension is { } playerDimension) {
                playerDimension.Broadcast(new ActorEventPacket {
                    TargetRuntimeId = Entity.RuntimeId,
                    Event = ActorEvent.Death
                }, Entity);
                foreach (Player viewer in playerDimension.GetPlayers())
                    viewer.GetTrait<PlayerChunkRenderingTrait>()?.RemoveEntity(Entity);
                player.SendPacket(new RespawnPacket {
                    Position = playerDimension.SpawnPosition,
                    State = PlayerRespawnState.SearchingForSpawn,
                    RuntimeId = player.RuntimeId
                });

                if (player.GameType is GameType.Survival or GameType.Adventure &&
                    playerDimension.World?.GameRules.Get(GameRule.KeepInventory) != true) {
                    player.OpenedContainer?.Close(player);
                    if (player.GetTrait<PlayerInventoryTrait>() is { } inventory) {
                        Container[] containers = [inventory.Inventory, inventory.Offhand, inventory.CraftingGrid, inventory.Cursor];
                        if (player.GetTrait<EntityArmorTrait>() is { } armor) containers = [.. containers, armor.Armor];

                        foreach (Container container in containers) {
                            for (int slot = 0; slot < container.ContainerSize; slot++) {
                                if (container.GetItem(slot) is { } item &&
                                    container.TakeItem(slot, item.StackSize) is { } dropped &&
                                    !VanishingEnchantment.PreventsDeathDrop(dropped))
                                    new ItemEntity(dropped, player).Spawn(playerDimension);
                            }
                        }
                    }

                    if (player.GetTrait<PlayerExperienceTrait>() is { } experience) {
                        int droppedExperience = Math.Min(100, experience.Level * 7);
                        if (droppedExperience > 0)
                            playerDimension.World?.Server?.ExperienceDrops.Drop(
                                playerDimension,
                                player.Position,
                                droppedExperience
                            );
                        experience.TotalExperience = 0;
                        experience.SetLevels(0);
                        experience.SetPoints(0);
                    }
                }
            }
            if (Entity is not Player && Entity.SpawnedDimension is { } dropDimension &&
                dropDimension.World is { } dropWorld && Entity.Type is { } entityType) {
                ItemStack? killerItem = source is Player killer &&
                    killer.GetTrait<PlayerInventoryTrait>() is { } killerInventory
                    ? killerInventory.Inventory.GetItem(killerInventory.SelectedSlot)
                    : null;
                int lootingLevel = LootingEnchantment.OnKill(killerItem);
                int fireAspectLevel = Burning
                    ? Math.Clamp(Math.Max(1, killerItem?.GetEnchantmentLevel(EnchantmentPalette.FireAspect) ?? 0), 1, 2)
                    : 0;
                foreach (EntityDrop drop in dropWorld.LootTables.GetEntityDrops(
                    entityType.Identifier,
                    lootingLevel: lootingLevel,
                    fireAspectLevel: fireAspectLevel
                )) {
                    ItemType? itemType = ItemPalette.Find(drop.Identifier);
                    if (itemType is null || itemType.NetworkId == 0 || itemType.MaxAmount is <= 0 or > ushort.MaxValue) continue;

                    int dropAmount = drop.MinAmount == drop.MaxAmount
                        ? drop.MinAmount
                        : (int)Random.Shared.NextInt64(drop.MinAmount, (long)drop.MaxAmount + 1);
                    while (dropAmount > 0) {
                        ushort stackSize = (ushort)Math.Min(itemType.MaxAmount, dropAmount);
                        ItemEntity item = new(new ItemStack(itemType, stackSize), Entity);
                        item.Spawn(dropDimension);
                        dropAmount -= stackSize;
                    }
                }

                if (source is Player && dropWorld.Server is { } server) {
                    int experience = server.ExperienceDrops.GetEntityExperience(entityType.Identifier);
                    server.ExperienceDrops.Drop(dropDimension, Entity.Position, experience);
                }
            }

            if (!survived && Entity is not Player && Entity.SpawnedDimension is { } deadDimension) {
                deadDimension.Broadcast(new ActorEventPacket {
                    TargetRuntimeId = Entity.RuntimeId,
                    Event = ActorEvent.Death
                }, Entity);
                if (deadDimension.World is not null) Entity.DeathDespawnTick = Entity.SimulationAge + DeathAnimationTicks;
                else deadDimension.RemoveEntity(Entity);
            }
        } else if (entityHit && !inDamageCooldown && source is not null) {
            if (cause == EntityDamageCause.Projectile && source.GetTrait<ProjectileTrait>() is not null)
                projectileMotion = null;

            ApplyKnockback(source, projectileMotion, extraKnockback);
        }

        return true;
    }

    internal void SetHealthBoost(float bonus) {
        if (Entity.Attributes.Get(AttributeName) is not { } health) return;

        float maximum = health.Maximum - healthBoost + bonus;
        float current = bonus > 0 ? savedBoostedHealth ?? health.Current : health.Current;
        Entity.Attributes.Set(
            AttributeName, health.Minimum, maximum, current,
            health.DefaultMinimum, health.DefaultMaximum, health.Default, health.Modifiers
        );

        healthBoost = bonus;
        savedBoostedHealth = null;
    }

    internal void SetAbsorption(float capacity) {
        float amount = capacity > 0 ? savedAbsorption ?? capacity : 0;
        Entity.Attributes.Set(AbsorptionAttribute, 0, capacity, amount, 0, capacity, 0);
        savedAbsorption = null;
    }

    internal void SuspendEffectHealth(bool boosted, bool absorbing) {
        if (boosted) {
            float current = Current;
            SetHealthBoost(0);
            savedBoostedHealth = current;
        }

        if (absorbing) {
            float? amount = Entity.Attributes.Get(AbsorptionAttribute)?.Current;
            SetAbsorption(0);
            savedAbsorption = amount;
        }
    }

    public bool Heal(float amount) {
        if (!float.IsFinite(amount) || amount <= 0 || Entity.Dead ||
            Entity.Attributes.Get(AttributeName) is not { } health ||
            health.Current >= health.Maximum)
            return false;

        return Entity.Attributes.SetCurrent(AttributeName, health.Current + amount);
    }

    internal bool Respawn() {
        if (Entity is not Player || !Entity.Dead || Entity.Attributes.Get(AttributeName) is not { } health) return false;

        Entity.Dead = false;
        Entity.Attributes.SetCurrent(AttributeName, health.Maximum);
        return true;
    }

    private void ApplyKnockback(Entity source, Vector3? projectileMotion, int extraKnockback) {
        if (Entity.SpawnedDimension is not { } dimension ||
            !ReferenceEquals(source.SpawnedDimension, dimension) ||
            Entity.GetTrait<EntityMovementTrait>() is not { } movement)
            return;

        SetActorMotionPacket packet = new() {
            TargetRuntimeId = Entity.RuntimeId
        };
        if (!movement.CalculateKnockback(source, packet.Motion, projectileMotion, extraKnockback)) return;

        if (Entity is not Player) movement.KnockbackUntilTick = Entity.SimulationAge + AttackCooldownTicks;
        movement.ApplyCombatMotion(dimension, packet);
    }

    private void Land(Player player) {
        EntityMovementTrait? movement = Entity.GetTrait<EntityMovementTrait>();
        float damageMultiplier = GetLandingDamageMultiplier(player);
        int jumpBoostLevel = (Entity.GetTrait<EntityEffectTrait>()?.GetAmplifier(EffectPalette.JumpBoost) ?? -1) + 1;
        float safeDistance = SafeFallDistance + jumpBoostLevel;

        if ((player.GameType is GameType.Survival or GameType.Adventure) &&
            player.Dimension.World?.GameRules.Get(GameRule.FallDamage) != false &&
            movement?.VerticalCollision == true &&
            !player.Abilities.Get(PlayerAbility.Flying) &&
            !player.Flags.Get(ActorFlag.Swimming) &&
            damageMultiplier > 0 && FallDistance > safeDistance) {
            float damage = MathF.Floor((FallDistance - safeDistance) * damageMultiplier);
            if (damage > 0) ApplyDamage(damage, EntityDamageCause.Fall);
        }

        FallDistance = 0;
        falling = false;
        highestY = Entity.Position.Y;
    }

    private static float GetLandingDamageMultiplier(Player player) {
        int x = (int)MathF.Floor(player.Position.X);
        int y = (int)MathF.Floor(player.Position.Y - PositionEpsilon);
        int z = (int)MathF.Floor(player.Position.Z);
        if (player.Dimension.GetChunk(x >> 4, z >> 4) is null) return 1;

        BlockType? block = BlockPalette.FindType(player.Dimension.GetPermutation(x, y, z).Identifier);
        if (block?.Liquid == true) return 0;

        string? identifier = block?.Identifier;
        if (identifier is "minecraft:slime_block" or "minecraft:powder_snow") return 0;
        if (identifier == "minecraft:hay_block") return 0.2f;
        return identifier?.EndsWith("_bed", StringComparison.Ordinal) == true ? 0.5f : 1;
    }

    internal void ResetFallDamage() {
        previousY = Entity.Position.Y;
        highestY = previousY;
        FallDistance = 0;
        falling = false;
    }

    internal void GrantFallDamageGrace() {
        fallDamageGraceUntil = Entity.SimulationAge + FallDamageGraceTicks;
        ResetFallDamage();
    }
}
