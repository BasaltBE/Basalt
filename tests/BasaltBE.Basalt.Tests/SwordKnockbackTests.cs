using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Network.Handlers;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Types;
using Xunit;
using Xunit.Abstractions;

namespace BasaltBE.Basalt.Tests;

public sealed class SwordKnockbackTests(ITestOutputHelper output) {
    [Fact]
    public void DiamondSwordComboMatchesPocketMineMotion() {
        using MultiplayerFixture fixture = new();
        Player attacker = fixture.CreatePlayer();
        attacker.Position.Y = 1;
        PlayerInventoryTrait inventory = new(attacker);
        attacker.AddTrait(inventory);
        inventory.Inventory.SetItem(0, new ItemStack("minecraft:diamond_sword"));

        Entity victim = new("minecraft:zombie");
        victim.Position.X = attacker.Position.X + 2;
        victim.Position.Y = attacker.Position.Y;
        victim.Position.Z = attacker.Position.Z;
        EntityMovementTrait movement = new(victim);
        EntityHealthTrait health = new(victim);
        victim.AddTrait(movement);
        victim.AddTrait(health);
        victim.Attributes.Set("minecraft:health", 0, 100, 100, 0, 100, 100);
        victim.Spawn(fixture.Dimension);
        fixture.World.AddPlayer(attacker);

        for (ulong tick = 0; tick <= 20; tick++) {
            victim.SimulationAge = tick;
            movement.Motion.X = tick == 0 ? 0 : 0.2f;
            movement.Motion.Y = tick == 0 ? 0 : -0.2f;
            movement.Motion.Z = tick == 0 ? 0 : 0.1f;

            ItemStack sword = inventory.Inventory.GetItem(0)!;
            InventoryTransactionHandler.ProcessTransaction(attacker, new ItemUseOnActorInventoryTransaction {
                RuntimeId = victim.RuntimeId,
                ActionType = ItemUseOnActorInventoryTransactionActionType.Attack,
                Slot = 0,
                Hand = HandSlot.Mainhand,
                Item = new NetworkItemStackDescriptor {
                    Id = checked((short)sword.Type.NetworkId),
                    StackSize = sword.StackSize,
                    AuxValue = sword.Metadata,
                    NetIdVariant = sword.NetId
                },
                FromPosition = attacker.GetHeadPosition()
            }, 0, null);

            output.WriteLine(FormattableString.Invariant(
                $"SWORD,{tick},{health.Current:F6},{movement.Motion.X:F6},{movement.Motion.Y:F6},{movement.Motion.Z:F6}"
            ));
            bool cold = tick % 10 == 0;
            Assert.Equal(tick == 0 ? 0.4f : cold ? 0.5f : 0.2f, movement.Motion.X, 6);
            Assert.Equal(tick == 0 ? 0.4f : cold ? 0.3f : -0.2f, movement.Motion.Y, 6);
            Assert.Equal(tick == 0 ? 0 : cold ? 0.05f : 0.1f, movement.Motion.Z, 6);
        }
    }
}
