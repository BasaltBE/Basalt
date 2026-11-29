using System.Collections.Concurrent;
using System.Reflection;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Experience;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Enchantments;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Basalt.Network;
using BasaltBE.Basalt.Network.Handlers;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using Xunit;
using BinaryReader = Basalt.Binary.BinaryReader;

namespace BasaltBE.Basalt.Tests;

public sealed class MeleeCombatTests {
    [Theory]
    [InlineData(null, 1f)]
    [InlineData("minecraft:wooden_sword", 5f)]
    [InlineData("minecraft:golden_sword", 5f)]
    [InlineData("minecraft:stone_sword", 6f)]
    [InlineData("minecraft:copper_sword", 6f)]
    [InlineData("minecraft:iron_sword", 7f)]
    [InlineData("minecraft:diamond_sword", 8f)]
    [InlineData("minecraft:netherite_sword", 9f)]
    [InlineData("minecraft:iron_axe", 6f)]
    [InlineData("minecraft:diamond_pickaxe", 6f)]
    [InlineData("minecraft:diamond_hoe", 6f)]
    [InlineData("minecraft:diamond_shovel", 5f)]
    [InlineData("minecraft:trident", 9f)]
    [InlineData("minecraft:mace", 6f)]
    [InlineData("minecraft:diamond_spear", 5f)]
    public void MeleeDamageMatchesBedrockToolAndWeaponValues(string? weaponIdentifier, float expectedDamage) {
        using MultiplayerFixture fixture = new();
        (Player attacker, PlayerInventoryTrait inventory, _, _) = CreateAttacker(fixture);
        if (weaponIdentifier is not null) inventory.Inventory.SetItem(0, new ItemStack(weaponIdentifier));

        (Entity victim, EntityHealthTrait health, _) = CreateTarget(fixture, "minecraft:pig", attacker.Position.X + 2);
        Attack(attacker, inventory, victim);

        Assert.Equal(100f - expectedDamage, health.Current, 4);
    }

    [Fact]
    public void SharpnessAddsBedrockBonusAndScalesWithCriticalHitsAndBroadcastsParticles() {
        using MultiplayerFixture fixture = new();
        (Player attacker, PlayerInventoryTrait inventory, EntityMovementTrait attackerMovement, _) = CreateAttacker(fixture, registerNetwork: true);
        ItemStack sword = new("minecraft:diamond_sword");
        sword.AddEnchantment(EnchantmentPalette.Sharpness, 5);
        inventory.Inventory.SetItem(0, sword);

        (Entity victim, EntityHealthTrait health, _) = CreateTarget(fixture, "minecraft:pig", attacker.Position.X + 2, attacker.Position.Z);
        PlayerChunkRenderingTrait rendering = new(attacker);
        attacker.AddTrait(rendering);
        MultiplayerFixture.LoadedChunks(rendering).Add(0);
        rendering.UpdateEntities([victim], _ => { });

        // Normal hit: (1 + 7 + 5 * 1.25) = 14.25
        attackerMovement.VerticalCollision = true;
        Attack(attacker, inventory, victim);
        Assert.Equal(100f - 14.25f, health.Current, 4);
        List<AnimateAction> normalActions = DrainAnimateActions(fixture.Server.Network, attacker.Peer);
        Assert.DoesNotContain(AnimateAction.CriticalHit, normalActions);
        Assert.Contains(AnimateAction.MagicCriticalHit, normalActions);

        // Critical hit after cooldown: (8 + 6.25) * 1.5 = 21.375
        victim.SimulationAge = 10;
        attackerMovement.VerticalCollision = false;
        attackerMovement.Motion.Y = -0.2f;
        Attack(attacker, inventory, victim);
        Assert.Equal(100f - 14.25f - 21.375f, health.Current, 4);
        List<AnimateAction> critActions = DrainAnimateActions(fixture.Server.Network, attacker.Peer);
        Assert.Contains(AnimateAction.CriticalHit, critActions);
        Assert.Contains(AnimateAction.MagicCriticalHit, critActions);
    }

    [Fact]
    public void SmiteAndBaneOfArthropodsOnlyAffectMatchingFamiliesAndDoNotScaleWithCriticalHits() {
        using MultiplayerFixture fixture = new();
        (Player attacker, PlayerInventoryTrait inventory, EntityMovementTrait attackerMovement, _) = CreateAttacker(fixture);

        ItemStack smiteSword = new("minecraft:diamond_sword");
        smiteSword.AddEnchantment(EnchantmentPalette.Smite, 4);
        inventory.Inventory.SetItem(0, smiteSword);

        (Entity zombie, EntityHealthTrait zombieHealth, _) = CreateTarget(fixture, "minecraft:zombie", attacker.Position.X + 2, attacker.Position.Z);
        (Entity pig, EntityHealthTrait pigHealth, _) = CreateTarget(fixture, "minecraft:pig", attacker.Position.X + 2, attacker.Position.Z);

        // Normal Smite IV: +10 on zombie (18 total), +0 on pig (8 total)
        attackerMovement.VerticalCollision = true;
        Attack(attacker, inventory, zombie);
        Attack(attacker, inventory, pig);
        Assert.Equal(100f - 18f, zombieHealth.Current, 4);
        Assert.Equal(100f - 8f, pigHealth.Current, 4);

        // Critical Smite IV: 8 * 1.5 + 10 = 22 on zombie
        zombie.SimulationAge = 10;
        attackerMovement.VerticalCollision = false;
        attackerMovement.Motion.Y = -0.15f;
        Attack(attacker, inventory, zombie);
        Assert.Equal(100f - 18f - 22f, zombieHealth.Current, 4);

        ItemStack baneSword = new("minecraft:diamond_sword");
        baneSword.AddEnchantment(EnchantmentPalette.BaneOfArthropods, 3);
        inventory.Inventory.SetItem(0, baneSword);

        (Entity spider, EntityHealthTrait spiderHealth, _) = CreateTarget(fixture, "minecraft:spider", attacker.Position.X + 2, attacker.Position.Z);
        attackerMovement.VerticalCollision = true;
        zombie.SimulationAge = 20;
        Attack(attacker, inventory, spider);
        Attack(attacker, inventory, zombie);
        Assert.Equal(100f - 15.5f, spiderHealth.Current, 4);
        Assert.Equal(100f - 18f - 22f - 8f, zombieHealth.Current, 4);
    }

    [Fact]
    public void ImpalingAddsBonusAgainstTargetsInWater() {
        using MultiplayerFixture fixture = new();
        (Player attacker, PlayerInventoryTrait inventory, EntityMovementTrait attackerMovement, _) = CreateAttacker(fixture);
        attackerMovement.VerticalCollision = true;

        ItemStack trident = new("minecraft:trident");
        trident.AddEnchantment(EnchantmentPalette.Impaling, 3);
        inventory.Inventory.SetItem(0, trident);

        (Entity dryTarget, EntityHealthTrait dryHealth, _) = CreateTarget(fixture, "minecraft:pig", attacker.Position.X + 2, attacker.Position.Z);
        Attack(attacker, inventory, dryTarget);
        Assert.Equal(100f - 9f, dryHealth.Current, 4);

        Chunk chunk = fixture.Dimension.GetOrCreateChunk(0, 0);
        chunk.SetPermutation(2, 1, 0, BlockPalette.FindDefaultPermutation("minecraft:water")!);
        (Entity wetTarget, EntityHealthTrait wetHealth, _) = CreateTarget(fixture, "minecraft:pig", 2.5f, 0.5f);
        Attack(attacker, inventory, wetTarget);
        Assert.Equal(100f - 16.5f, wetHealth.Current, 4);
    }

    [Fact]
    public void CriticalHitRequiresFallingAndAllowsSprintCritInBedrock() {
        using MultiplayerFixture fixture = new();
        (Player attacker, PlayerInventoryTrait inventory, EntityMovementTrait attackerMovement, _) = CreateAttacker(fixture);
        inventory.Inventory.SetItem(0, new ItemStack("minecraft:diamond_sword"));

        (Entity victim, EntityHealthTrait health, _) = CreateTarget(fixture, "minecraft:pig", attacker.Position.X + 2, attacker.Position.Z);

        // Rising does not crit
        attackerMovement.VerticalCollision = false;
        attackerMovement.Motion.Y = 0.3f;
        Attack(attacker, inventory, victim);
        Assert.Equal(92f, health.Current, 4);

        // Flying while moving down does not crit
        victim.SimulationAge = 10;
        attackerMovement.Motion.Y = -0.3f;
        attacker.Abilities.Set(PlayerAbility.Flying, true);
        Attack(attacker, inventory, victim);
        Assert.Equal(84f, health.Current, 4);
        attacker.Abilities.Set(PlayerAbility.Flying, false);

        // Climbing a ladder does not crit
        victim.SimulationAge = 20;
        Chunk chunk = fixture.Dimension.GetOrCreateChunk(0, 0);
        chunk.SetPermutation(0, 1, 0, BlockPalette.FindDefaultPermutation("minecraft:ladder")!);
        Attack(attacker, inventory, victim);
        Assert.Equal(76f, health.Current, 4);
        chunk.SetPermutation(0, 1, 0, BlockStorage.Air);

        // Sprinting + falling DOES crit in Bedrock Edition (8 * 1.5 = 12)
        victim.SimulationAge = 30;
        attacker.SetFlag(ActorFlag.Sprinting, true);
        Attack(attacker, inventory, victim);
        Assert.Equal(64f, health.Current, 4);
    }

    [Fact]
    public void KnockbackEnchantmentAndSprintKnockbackStackAndResetSprint() {
        using MultiplayerFixture fixture = new();
        (Player attacker, PlayerInventoryTrait inventory, EntityMovementTrait attackerMovement, _) = CreateAttacker(fixture);
        attacker.Rotation.Y = -90f; // Looking along +X

        (Entity victim, _, EntityMovementTrait victimMovement) = CreateTarget(fixture, "minecraft:zombie", attacker.Position.X + 2, attacker.Position.Z);

        // Knockback I: base (0.4, 0.4, 0) + extra (0.5, 0.1, 0) = (0.9, 0.5, 0)
        ItemStack kb1 = new("minecraft:diamond_sword");
        kb1.AddEnchantment(EnchantmentPalette.Knockback, 1);
        inventory.Inventory.SetItem(0, kb1);
        Attack(attacker, inventory, victim);
        Assert.Equal(0.9f, victimMovement.Motion.X, 4);
        Assert.Equal(0.5f, victimMovement.Motion.Y, 4);
        Assert.Equal(0f, victimMovement.Motion.Z, 4);

        // Knockback II + Sprinting (extra = 3): base (0.4, 0.4, 0) + extra (1.5, 0.1, 0) = (1.9, 0.5, 0)
        victim.SimulationAge = 10;
        victimMovement.Motion.X = victimMovement.Motion.Y = victimMovement.Motion.Z = 0;
        ItemStack kb2 = new("minecraft:diamond_sword");
        kb2.AddEnchantment(EnchantmentPalette.Knockback, 2);
        inventory.Inventory.SetItem(0, kb2);
        attacker.SetFlag(ActorFlag.Sprinting, true);
        attackerMovement.Motion.X = 0.5f;
        attackerMovement.Motion.Z = 0.25f;
        Attack(attacker, inventory, victim);

        Assert.Equal(1.9f, victimMovement.Motion.X, 4);
        Assert.Equal(0.5f, victimMovement.Motion.Y, 4);
        Assert.Equal(0f, victimMovement.Motion.Z, 4);
        Assert.False(attacker.Flags.Get(ActorFlag.Sprinting));
        Assert.Equal(0.3f, attackerMovement.Motion.X, 4);
        Assert.Equal(0.15f, attackerMovement.Motion.Z, 4);

        // Knockback resistance = 1 blocks both base and extra knockback
        victim.SimulationAge = 20;
        victimMovement.Motion.X = victimMovement.Motion.Y = victimMovement.Motion.Z = 0;
        victim.Attributes.Set("minecraft:knockback_resistance", 0, 1, 1, 0, 1, 1);
        Attack(attacker, inventory, victim);
        Assert.Equal(0f, victimMovement.Motion.X, 4);
        Assert.Equal(0f, victimMovement.Motion.Y, 4);
        Assert.Equal(0f, victimMovement.Motion.Z, 4);
    }

    [Fact]
    public void HigherDamageFollowUpDuringCooldownDealsDeltaWithoutExtraKnockback() {
        using MultiplayerFixture fixture = new();
        (Player attacker, PlayerInventoryTrait inventory, EntityMovementTrait attackerMovement, _) = CreateAttacker(fixture);
        inventory.Inventory.SetItem(0, new ItemStack("minecraft:diamond_sword"));

        (Entity victim, EntityHealthTrait health, EntityMovementTrait victimMovement) = CreateTarget(fixture, "minecraft:zombie", attacker.Position.X + 2, attacker.Position.Z);

        // Tick 0: normal hit = 8 damage + knockback
        attackerMovement.VerticalCollision = true;
        Attack(attacker, inventory, victim);
        Assert.Equal(92f, health.Current, 4);
        Assert.Equal(0.4f, victimMovement.Motion.X, 4);

        // Tick 3 (in cooldown): critical hit = 12 damage -> deals 4 delta, does NOT re-apply knockback
        victim.SimulationAge = 3;
        victimMovement.Motion.X = victimMovement.Motion.Y = victimMovement.Motion.Z = 0;
        attackerMovement.VerticalCollision = false;
        attackerMovement.Motion.Y = -0.2f;
        Attack(attacker, inventory, victim);
        Assert.Equal(88f, health.Current, 4);
        Assert.Equal(0f, victimMovement.Motion.X, 4);
        Assert.Equal(0f, victimMovement.Motion.Y, 4);

        // Tick 5 (in cooldown): another 12 damage hit is ignored
        victim.SimulationAge = 5;
        Attack(attacker, inventory, victim);
        Assert.Equal(88f, health.Current, 4);
    }

    [Fact]
    public void MaceSmashDensityAndBreachMatchBedrockFormulas() {
        using MultiplayerFixture fixture = new();
        (Player attacker, PlayerInventoryTrait inventory, EntityMovementTrait attackerMovement, EntityHealthTrait attackerHealth) = CreateAttacker(fixture);

        ItemStack mace = new("minecraft:mace");
        mace.AddEnchantment(EnchantmentPalette.Density, 2);
        inventory.Inventory.SetItem(0, mace);

        // Simulate a 10-block fall past the 40-tick spawn grace period
        attacker.SimulationAge = 100;
        attacker.Position.Y = 11;
        attacker.OnMove();
        attacker.Position.Y = 1;
        attackerMovement.VerticalCollision = false;
        attackerMovement.Motion.Y = -0.5f;
        attacker.OnMove();
        Assert.Equal(10f, attackerHealth.FallDistance, 4);

        (Entity victim, EntityHealthTrait victimHealth, _) = CreateTarget(fixture, "minecraft:pig", attacker.Position.X + 2, attacker.Position.Z);
        Attack(attacker, inventory, victim);

        // Base 6 + smash (3*4 + 5*2 + 2*1 = 24) + Density II (2 * 0.5 * 10 = 10) = 40; crit x1.5 = 60
        Assert.Equal(100f - 60f, victimHealth.Current, 4);
        Assert.Equal(0f, attackerHealth.FallDistance, 4);

        // Breach IV reduces full diamond armor (80% reduction) by 60% -> 20% reduction (80% damage taken)
        Player armoredTarget = fixture.CreatePlayer();
        armoredTarget.Position.X = attacker.Position.X + 2;
        armoredTarget.Position.Y = attacker.Position.Y;
        armoredTarget.Position.Z = attacker.Position.Z;
        EntityHealthTrait armoredHealth = new(armoredTarget);
        EntityArmorTrait armor = new(armoredTarget);
        armoredTarget.AddTrait(armoredHealth);
        armoredTarget.AddTrait(armor);
        armor.Armor.SetItem((int)ArmorSlot.Head, new ItemStack("minecraft:diamond_helmet"));
        armor.Armor.SetItem((int)ArmorSlot.Chest, new ItemStack("minecraft:diamond_chestplate"));
        armor.Armor.SetItem((int)ArmorSlot.Legs, new ItemStack("minecraft:diamond_leggings"));
        armor.Armor.SetItem((int)ArmorSlot.Feet, new ItemStack("minecraft:diamond_boots"));
        fixture.Server.Network.AddPlayer(armoredTarget);

        ItemStack breachMace = new("minecraft:mace");
        breachMace.AddEnchantment(EnchantmentPalette.Breach, 4);
        inventory.Inventory.SetItem(0, breachMace);
        attackerMovement.VerticalCollision = true;
        attackerMovement.Motion.Y = 0;

        Attack(attacker, inventory, armoredTarget);
        // Base 6 * (1 - (0.80 - 0.60)) = 6 * 0.80 = 4.8
        Assert.Equal(20f - 4.8f, armoredHealth.Current, 4);
    }

    [Fact]
    public void MeleeAttackAddsExhaustionBlocksSpectatorAndAppliesLootingAndFireAspectDrops() {
        using MultiplayerFixture fixture = new();
        fixture.Server.ExperienceDrops.Unregister(ExpDropType.Entity, "minecraft:cow");
        (Player attacker, PlayerInventoryTrait inventory, EntityMovementTrait attackerMovement, _) = CreateAttacker(fixture);
        PlayerHungerTrait hunger = new(attacker);
        attacker.AddTrait(hunger);
        hunger.OnSpawn();
        attackerMovement.VerticalCollision = true;

        // Spectator cannot attack
        attacker.GameType = GameType.Spectator;
        (Entity spectatorTarget, EntityHealthTrait spectatorHealth, _) = CreateTarget(fixture, "minecraft:cow", attacker.Position.X + 2, attacker.Position.Z, maxHealth: 5);
        Attack(attacker, inventory, spectatorTarget);
        Assert.Equal(5f, spectatorHealth.Current, 4);
        Assert.Equal(0f, hunger.Exhaustion, 4);

        // Survival attack with Looting III + Fire Aspect II kills cows, adds 0.1 exhaustion per hit, cooks beef, and exceeds base max drop
        attacker.GameType = GameType.Survival;
        ItemStack sword = new("minecraft:diamond_sword");
        sword.AddEnchantment(EnchantmentPalette.Looting, 3);
        sword.AddEnchantment(EnchantmentPalette.FireAspect, 2);
        inventory.Inventory.SetItem(0, sword);

        int maxBeefWithoutLooting = 0;
        foreach (var drop in fixture.Server.LootTables.GetEntityDrops("minecraft:cow", lootingLevel: 0, fireAspectLevel: 2)) {
            if (drop.Identifier == "minecraft:cooked_beef") maxBeefWithoutLooting = drop.MaxAmount;
        }
        int maxBeefWithLooting = 0;
        foreach (var drop in fixture.Server.LootTables.GetEntityDrops("minecraft:cow", lootingLevel: 3, fireAspectLevel: 2)) {
            if (drop.Identifier == "minecraft:cooked_beef") maxBeefWithLooting = drop.MaxAmount;
        }
        Assert.True(maxBeefWithLooting > maxBeefWithoutLooting);

        Attack(attacker, inventory, spectatorTarget);
        Assert.True(spectatorTarget.Dead);
        Assert.Equal(0.1f, hunger.Exhaustion, 4);

        bool sawLootingBonus = false;
        for (int attempt = 0; attempt < 40 && !sawLootingBonus; attempt++) {
            List<ItemEntity> previousDrops = [];
            foreach (Entity entity in fixture.Dimension.GetEntities()) {
                if (entity is ItemEntity itemEntity) previousDrops.Add(itemEntity);
            }
            int beefDropped = 0;
            foreach (ItemEntity drop in previousDrops) {
                Assert.NotEqual("minecraft:beef", drop.Item.Type.Identifier);
                if (drop.Item.Type.Identifier == "minecraft:cooked_beef") beefDropped += drop.Item.StackSize;
                fixture.Dimension.RemoveEntity(drop);
            }
            if (beefDropped > maxBeefWithoutLooting) {
                sawLootingBonus = true;
                break;
            }
            (Entity cow, _, _) = CreateTarget(fixture, "minecraft:cow", attacker.Position.X + 2, attacker.Position.Z, maxHealth: 5);
            Attack(attacker, inventory, cow);
        }
        Assert.True(sawLootingBonus);
    }

    private static (Player Player, PlayerInventoryTrait Inventory, EntityMovementTrait Movement, EntityHealthTrait Health) CreateAttacker(
        MultiplayerFixture fixture,
        bool registerNetwork = false
    ) {
        Player attacker = fixture.CreatePlayer();
        attacker.Position.Y = 1;
        PlayerInventoryTrait inventory = new(attacker);
        EntityMovementTrait movement = new(attacker);
        EntityHealthTrait health = new(attacker);
        attacker.AddTrait(inventory);
        attacker.AddTrait(movement);
        attacker.AddTrait(health);
        if (registerNetwork) fixture.Server.Network.AddPlayer(attacker);
        else fixture.World.AddPlayer(attacker);
        return (attacker, inventory, movement, health);
    }

    private static (Entity Target, EntityHealthTrait Health, EntityMovementTrait Movement) CreateTarget(
        MultiplayerFixture fixture,
        string identifier,
        float x,
        float z = 0.5f,
        float maxHealth = 100
    ) {
        Entity victim = new(identifier);
        victim.Position.X = x;
        victim.Position.Y = 1;
        victim.Position.Z = z;
        EntityMovementTrait movement = new(victim);
        EntityHealthTrait health = new(victim);
        victim.AddTrait(movement);
        victim.AddTrait(health);
        victim.Attributes.Set("minecraft:health", 0, maxHealth, maxHealth, 0, maxHealth, maxHealth);
        victim.Spawn(fixture.Dimension);
        return (victim, health, movement);
    }

    private static void Attack(Player attacker, PlayerInventoryTrait inventory, Entity target) {
        ItemStack? held = inventory.Inventory.GetItem(inventory.SelectedSlot);
        InventoryTransactionHandler.ProcessTransaction(attacker, new ItemUseOnActorInventoryTransaction {
            RuntimeId = target.RuntimeId,
            ActionType = ItemUseOnActorInventoryTransactionActionType.Attack,
            Slot = inventory.SelectedSlot,
            Hand = HandSlot.Mainhand,
            Item = held is null
                ? new NetworkItemStackDescriptor()
                : new NetworkItemStackDescriptor {
                    Id = checked((short)held.Type.NetworkId),
                    StackSize = held.StackSize,
                    AuxValue = held.Metadata,
                    NetIdVariant = held.NetId
                },
            FromPosition = attacker.GetHeadPosition()
        }, 0, null);
    }

    private static List<AnimateAction> DrainAnimateActions(NetworkManager network, NetworkPeer peer) {
        List<AnimateAction> actions = [];
        FieldInfo field = typeof(NetworkManager).GetField("outgoingPackets", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object queues = field.GetValue(network)!;
        MethodInfo tryGet = queues.GetType().GetMethod("TryGetValue")!;
        object?[] args = [peer, null];
        if ((bool)tryGet.Invoke(queues, args)! && args[1] is not null) {
            object queue = args[1]!;
            FieldInfo reliableField = queue.GetType().GetField("Reliable", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
            object reliable = reliableField.GetValue(queue)!;
            PropertyInfo writtenMemory = reliable.GetType().GetProperty("WrittenMemory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
            MethodInfo clear = reliable.GetType().GetMethod("Clear", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
            ReadOnlyMemory<byte> payload = (ReadOnlyMemory<byte>)writtenMemory.GetValue(reliable)!;
            int offset = 0;
            BinaryReader reader = new(payload.Span, ref offset);
            while (reader.Remaining > 0) {
                uint length = reader.ReadVarUInt();
                int end = offset + (int)length;
                uint packetId = reader.ReadVarUInt();
                if (packetId == 44) {
                    AnimatePacket animate = new();
                    animate.Deserialize(ref reader);
                    actions.Add(animate.Action);
                }
                offset = end;
            }
            clear.Invoke(reliable, null);
        }
        return actions;
    }
}
