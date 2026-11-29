using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Types;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class ProjectileTests {
    [Theory]
    [InlineData(0, 0.4f, 0.4f)]
    [InlineData(1, 1f, 0.5f)]
    [InlineData(2, 1.6f, 0.5f)]
    public void ArrowKnockbackFollowsFlightDirection(int punch, float horizontal, float vertical) {
        using MultiplayerFixture fixture = new();
        fixture.Dimension.GetOrCreateChunk(0, 0);

        Entity shooter = new("minecraft:zombie");
        shooter.Position.X = 2.5f;
        shooter.Position.Y = 1;
        shooter.Position.Z = 4.5f;
        shooter.Spawn(fixture.Dimension);

        Entity victim = new("minecraft:zombie");
        victim.Position.X = 2.5f;
        victim.Position.Y = 1;
        victim.Position.Z = 0.5f;
        EntityMovementTrait movement = new(victim);
        victim.AddTrait(movement);
        victim.AddTrait(new EntityHealthTrait(victim));
        victim.Spawn(fixture.Dimension);

        Entity arrow = new("minecraft:arrow");
        ProjectileTrait projectile = new(arrow);
        arrow.AddTrait(projectile);
        arrow.Position.X = 0.5f;
        arrow.Position.Y = 1.5f;
        arrow.Position.Z = 0.5f;
        projectile.Launch(shooter, new Vec3 { X = 3 }, punch: punch);
        arrow.Spawn(fixture.Dimension);

        arrow.Tick();

        Assert.Equal(horizontal, movement.Motion.X, 5);
        Assert.Equal(vertical, movement.Motion.Y, 5);
        Assert.Equal(0, movement.Motion.Z, 5);
    }

    [Fact]
    public void ArrowSweepsIntoBlocksAndRemainsPickupEligible() {
        using MultiplayerFixture fixture = new();
        fixture.Dimension.GetOrCreateChunk(0, 0);
        fixture.Dimension.SetPermutation(2, 1, 0,
            BasaltBE.Basalt.Blocks.BlockPalette.FindDefaultPermutation("minecraft:stone")!);

        Entity shooter = new(EntityPalette.Find("minecraft:chicken"));
        Entity arrow = new(EntityPalette.Find("minecraft:arrow"));
        ProjectileTrait projectile = new(arrow);
        arrow.AddTrait(projectile);
        arrow.Position.X = 0.5f;
        arrow.Position.Y = 1;
        arrow.Position.Z = 0.5f;
        projectile.Launch(shooter, new Vec3 { X = 3, Y = 0, Z = 0 });
        arrow.Spawn(fixture.Dimension);

        arrow.Tick();

        Assert.Same(arrow, fixture.Dimension.GetEntity(arrow.RuntimeId));
        Assert.Equal(0, arrow.GetTrait<EntityMovementTrait>()!.Motion.X);
        Assert.False(arrow.Flags.Get(BasaltBE.Basalt.Entities.Enums.ActorFlag.HasGravity));
    }

    [Fact]
    public void GroundedArrowDespawnAfterFiveMinutes() {
        using MultiplayerFixture fixture = new();
        Entity arrow = new(EntityPalette.Find("minecraft:arrow"));
        ProjectileTrait projectile = new(arrow);
        arrow.AddTrait(projectile);
        CompoundTag savedArrow = new();
        savedArrow.Add("life", new BasaltBE.Nbt.Types.ShortTag { Value = 5999 });
        savedArrow.Add("inGround", new BasaltBE.Nbt.Types.ByteTag { Value = 1 });
        projectile.Read(savedArrow);
        arrow.Spawn(fixture.Dimension);

        arrow.Tick();

        Assert.Null(fixture.Dimension.GetEntity(arrow.RuntimeId));
    }

    [Fact]
    public void ProjectilePersistsVanillaFieldsAndMovement() {
        using MultiplayerFixture fixture = new();
        Entity arrow = new(EntityPalette.Find("minecraft:arrow"));
        ProjectileTrait projectile = new(arrow);
        arrow.AddTrait(projectile);
        projectile.Launch(new Entity(EntityPalette.Find("minecraft:chicken")), new Vec3 { X = 1, Y = 0.5f, Z = 0 });

        var tag = fixture.Server.Entities.Save(arrow);

        Assert.Equal((short)0, tag.Get<BasaltBE.Nbt.Types.ShortTag>("life")!.Value);
        Assert.Equal((byte)0, tag.Get<BasaltBE.Nbt.Types.ByteTag>("inGround")!.Value);
        Assert.Equal(2, tag.Get<BasaltBE.Nbt.Types.FloatTag>("damage")!.Value);
        Assert.Equal(1, ((BasaltBE.Nbt.Types.FloatTag)tag.Get<BasaltBE.Nbt.Types.ListTag>("Motion")!.Value[0]).Value);
    }

    [Fact]
    public void LoadedArrowKeepsItsAgeWhenSpawned() {
        using MultiplayerFixture fixture = new();
        Entity arrow = new(EntityPalette.Find("minecraft:arrow"));
        arrow.AddTrait(new ProjectileTrait(arrow));
        CompoundTag tag = fixture.Server.Entities.Save(arrow);
        tag.Get<BasaltBE.Nbt.Types.ShortTag>("life")!.Value = 42;
        tag.Get<BasaltBE.Nbt.Types.ByteTag>("inGround")!.Value = 1;
        arrow.Read(tag);

        arrow.Spawn(fixture.Dimension);

        Assert.Equal((short)42, fixture.Server.Entities.Save(arrow).Get<BasaltBE.Nbt.Types.ShortTag>("life")!.Value);
        Assert.False(arrow.Flags.Get(BasaltBE.Basalt.Entities.Enums.ActorFlag.HasGravity));
    }

    [Fact]
    public void ArrowStopsAtTheEdgeOfAnUnloadedChunk() {
        using MultiplayerFixture fixture = new();
        fixture.Dimension.GetOrCreateChunk(0, 0);

        Entity arrow = new(EntityPalette.Find("minecraft:arrow"));
        ProjectileTrait projectile = new(arrow);
        arrow.AddTrait(projectile);
        arrow.Position.X = 15.5f;
        arrow.Position.Y = 1;
        arrow.Position.Z = 0.5f;
        projectile.Launch(new Entity(EntityPalette.Find("minecraft:chicken")), new Vec3 { X = 3, Y = 0, Z = 0 });
        arrow.Spawn(fixture.Dimension);

        arrow.Tick();

        Assert.True(arrow.Position.X > 15.5f);
        Assert.True(arrow.Position.X < 16);
        Assert.False(arrow.Flags.Get(BasaltBE.Basalt.Entities.Enums.ActorFlag.HasGravity));
    }
}
