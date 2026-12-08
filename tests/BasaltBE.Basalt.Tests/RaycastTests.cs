using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Dimensions.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Types;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class RaycastTests
{
    static readonly Vec3 East = new() { X = 1, Y = 0, Z = 0 };
    static readonly Vec3 West = new() { X = -1, Y = 0, Z = 0 };
    static readonly Vec3 Down = new() { X = 0, Y = -1, Z = 0 };

    static Vec3 At(float x, float y, float z) => new() { X = x, Y = y, Z = z };

    static BlockPermutation Block(string identifier) =>
        Assert.IsType<BlockPermutation>(BlockPalette.FindDefaultPermutation(identifier));

    static Entity SpawnMob(Dimension dimension, string identifier, float x, float y, float z)
    {
        Entity entity = new(identifier);
        entity.Position.X = x;
        entity.Position.Y = y;
        entity.Position.Z = z;
        entity.Spawn(dimension);
        return entity;
    }

    static BlockPermutation FindPassableBlock()
    {
        Span<BlockCollisionBox> boxes = stackalloc BlockCollisionBox[5];
        foreach (string identifier in new[] { "minecraft:short_grass", "minecraft:tallgrass", "minecraft:torch", "minecraft:redstone_wire" })
        {
            if (BlockPalette.FindDefaultPermutation(identifier) is { } block && block.GetCollisionBoxes(boxes) == 0)
                return block;
        }

        throw new InvalidOperationException("No passable block was found in the block palette.");
    }

    [Fact]
    public void GetBlockFromRayReportsPermutationFaceAndFaceLocation()
    {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = Block("minecraft:stone");
        fixture.Dimension.SetPermutation(3, 5, 0, stone);

        BlockRaycastHit? hit = fixture.Dimension.GetBlockFromRay(
            At(0.5f, 5.25f, 0.5f),
            East,
            new BlockRaycastOptions { MaxDistance = 10 }
        );

        Assert.NotNull(hit);
        Assert.Same(stone, hit.Value.Permutation);
        Assert.Equal(3, hit.Value.BlockPosition.X);
        Assert.Equal(5, hit.Value.BlockPosition.Y);
        Assert.Equal(0, hit.Value.BlockPosition.Z);
        Assert.Equal(BlockFace.West, hit.Value.Face);
        Assert.Equal(2.5f, hit.Value.Distance, 3);
        Assert.Equal(0f, hit.Value.FaceLocation.X, 3);
        Assert.Equal(0.25f, hit.Value.FaceLocation.Y, 3);
        Assert.Equal(0.5f, hit.Value.FaceLocation.Z, 3);
    }

    [Fact]
    public void GetBlockFromRayReturnsNullOnUnloadedChunkWhileLowLevelRaycastReportsUnloaded()
    {
        using MultiplayerFixture fixture = new();
        fixture.Dimension.GetOrCreateChunk(0, 0);

        Assert.Null(fixture.Dimension.GetBlockFromRay(
            At(14.5f, 5.5f, 0.5f),
            East,
            new BlockRaycastOptions { MaxDistance = 10 }
        ));

        RaycastHit? rawHit = fixture.Dimension.Raycast(At(14.5f, 5.5f, 0.5f), East, 10);
        Assert.NotNull(rawHit);
        Assert.Equal(RaycastHitType.UnloadedChunk, rawHit.Value.Type);
        Assert.Null(rawHit.Value.FaceLocation);
    }

    [Fact]
    public void GetBlockFromRayRespectsIncludeLiquidBlocksAndWaterloggedLayer()
    {
        using MultiplayerFixture fixture = new();
        BlockPermutation water = Block("minecraft:water");
        BlockPermutation defaultSlab = Block("minecraft:oak_slab");
        BlockPermutation slab = Assert.IsType<BlockPermutation>(
            BlockPalette.Find(defaultSlab.Identifier, defaultSlab.State, "minecraft:vertical_half", "bottom")
        );
        fixture.Dimension.SetPermutation(3, 5, 0, water);
        fixture.Dimension.SetPermutation(5, 5, 0, slab);
        fixture.Dimension.SetPermutation(5, 5, 0, water, layer: 1);

        Vec3 origin = At(0.5f, 5.75f, 0.5f);
        Assert.Null(fixture.Dimension.GetBlockFromRay(origin, East, new BlockRaycastOptions { MaxDistance = 10 }));

        BlockRaycastHit? waterHit = fixture.Dimension.GetBlockFromRay(
            origin,
            East,
            new BlockRaycastOptions { MaxDistance = 10, IncludeLiquidBlocks = true }
        );
        Assert.NotNull(waterHit);
        Assert.Equal(3, waterHit.Value.BlockPosition.X);
        Assert.Equal("minecraft:water", waterHit.Value.Permutation.Identifier);

        BlockRaycastHit? waterloggedHit = fixture.Dimension.GetBlockFromRay(
            At(4.25f, 5.75f, 0.5f),
            East,
            new BlockRaycastOptions { MaxDistance = 5, IncludeLiquidBlocks = true }
        );
        Assert.NotNull(waterloggedHit);
        Assert.Equal(5, waterloggedHit.Value.BlockPosition.X);
        Assert.Equal("minecraft:water", waterloggedHit.Value.Permutation.Identifier);
    }

    [Fact]
    public void GetBlockFromRayRespectsIncludePassableBlocks()
    {
        using MultiplayerFixture fixture = new();
        BlockPermutation passable = FindPassableBlock();
        fixture.Dimension.SetPermutation(3, 5, 0, passable);
        Vec3 origin = At(0.5f, 5.5f, 0.5f);

        Assert.Null(fixture.Dimension.GetBlockFromRay(origin, East, new BlockRaycastOptions { MaxDistance = 10 }));

        BlockRaycastHit? hit = fixture.Dimension.GetBlockFromRay(
            origin,
            East,
            new BlockRaycastOptions { MaxDistance = 10, IncludePassableBlocks = true }
        );
        Assert.NotNull(hit);
        Assert.Same(passable, hit.Value.Permutation);
        Assert.Equal(3, hit.Value.BlockPosition.X);
    }

    [Fact]
    public void GetBlockFromRayAppliesBlockFilterIncludeAndExcludeRules()
    {
        using MultiplayerFixture fixture = new();
        BlockPermutation glass = Block("minecraft:glass");
        BlockPermutation stone = Block("minecraft:stone");
        BlockPermutation planks = Block("minecraft:oak_planks");
        fixture.Dimension.SetPermutation(2, 5, 0, glass);
        fixture.Dimension.SetPermutation(4, 5, 0, stone);
        fixture.Dimension.SetPermutation(6, 5, 0, planks);
        Vec3 origin = At(0.5f, 5.5f, 0.5f);

        BlockRaycastHit? skipGlass = fixture.Dimension.GetBlockFromRay(origin, East, new BlockRaycastOptions
        {
            MaxDistance = 10,
            ExcludeTypes = ["minecraft:glass"]
        });
        Assert.NotNull(skipGlass);
        Assert.Equal(4, skipGlass.Value.BlockPosition.X);

        BlockRaycastHit? onlyPlanks = fixture.Dimension.GetBlockFromRay(origin, East, new BlockRaycastOptions
        {
            MaxDistance = 10,
            IncludeTypes = ["minecraft:oak_planks"]
        });
        Assert.NotNull(onlyPlanks);
        Assert.Equal(6, onlyPlanks.Value.BlockPosition.X);

        BlockRaycastHit? byPermutation = fixture.Dimension.GetBlockFromRay(origin, East, new BlockRaycastOptions
        {
            MaxDistance = 10,
            IncludePermutations = [stone],
            ExcludePermutations = [stone]
        });
        Assert.Null(byPermutation);

        BlockRaycastHit? byTag = fixture.Dimension.GetBlockFromRay(origin, East, new BlockRaycastOptions
        {
            MaxDistance = 10,
            IncludeTags = ["wood"]
        });
        Assert.NotNull(byTag);
        Assert.Equal(6, byTag.Value.BlockPosition.X);
    }

    [Fact]
    public void GetEntitiesFromRayIsSortedAndRespectsIgnoreBlockCollision()
    {
        using MultiplayerFixture fixture = new();
        Entity near = SpawnMob(fixture.Dimension, "minecraft:zombie", 3.5f, 5, 0.5f);
        Entity far = SpawnMob(fixture.Dimension, "minecraft:zombie", 7.5f, 5, 0.5f);
        fixture.Dimension.SetPermutation(5, 5, 0, Block("minecraft:stone"));
        Vec3 origin = At(0.5f, 5.5f, 0.5f);

        IReadOnlyList<EntityRaycastHit> occluded = fixture.Dimension.GetEntitiesFromRay(
            origin,
            East,
            new EntityRaycastOptions { MaxDistance = 10 }
        );
        Assert.Same(near, Assert.Single(occluded).Entity);

        IReadOnlyList<EntityRaycastHit> ignoringBlocks = fixture.Dimension.GetEntitiesFromRay(
            origin,
            East,
            new EntityRaycastOptions { MaxDistance = 10, IgnoreBlockCollision = true }
        );
        Assert.Equal(2, ignoringBlocks.Count);
        Assert.Same(near, ignoringBlocks[0].Entity);
        Assert.Same(far, ignoringBlocks[1].Entity);
        Assert.True(ignoringBlocks[0].Distance < ignoringBlocks[1].Distance);
    }

    [Fact]
    public void GetEntitiesFromRayRespectsLiquidAndPassableBlockOcclusion()
    {
        using MultiplayerFixture fixture = new();
        Entity target = SpawnMob(fixture.Dimension, "minecraft:zombie", 6.5f, 5, 0.5f);
        fixture.Dimension.SetPermutation(3, 5, 0, Block("minecraft:water"));
        Vec3 origin = At(0.5f, 5.5f, 0.5f);

        Assert.Same(target, Assert.Single(fixture.Dimension.GetEntitiesFromRay(
            origin, East, new EntityRaycastOptions { MaxDistance = 10 })).Entity);

        Assert.Empty(fixture.Dimension.GetEntitiesFromRay(
            origin, East, new EntityRaycastOptions { MaxDistance = 10, IncludeLiquidBlocks = true }));

        Assert.Same(target, Assert.Single(fixture.Dimension.GetEntitiesFromRay(
            origin, East, new EntityRaycastOptions
            {
                MaxDistance = 10,
                IncludeLiquidBlocks = true,
                IgnoreBlockCollision = true
            })).Entity);
    }

    [Fact]
    public void GetEntitiesFromRayAppliesEntityFilters()
    {
        using MultiplayerFixture fixture = new();
        fixture.Dimension.GetOrCreateChunk(0, 0);
        Entity zombie = SpawnMob(fixture.Dimension, "minecraft:zombie", 3.5f, 5, 0.5f);
        zombie.Flags.SetNameTag("Grim");
        Entity chicken = SpawnMob(fixture.Dimension, "minecraft:chicken", 5.5f, 5, 0.5f);
        Player creativePlayer = fixture.CreatePlayer();
        creativePlayer.GameType = GameType.Creative;
        creativePlayer.Position.X = 7.5f;
        creativePlayer.Position.Y = 5;
        creativePlayer.Position.Z = 0.5f;
        fixture.World.AddPlayer(creativePlayer);
        Vec3 origin = At(0.5f, 5.5f, 0.5f);

        Assert.Same(chicken, Assert.Single(fixture.Dimension.GetEntitiesFromRay(origin, East, new EntityRaycastOptions
        {
            MaxDistance = 10,
            Type = "minecraft:chicken"
        })).Entity);

        Assert.Same(zombie, Assert.Single(fixture.Dimension.GetEntitiesFromRay(origin, East, new EntityRaycastOptions
        {
            MaxDistance = 10,
            Families = ["monster"]
        })).Entity);

        Assert.Same(zombie, Assert.Single(fixture.Dimension.GetEntitiesFromRay(origin, East, new EntityRaycastOptions
        {
            MaxDistance = 10,
            Name = "grim"
        })).Entity);

        Assert.Same(creativePlayer, Assert.Single(fixture.Dimension.GetEntitiesFromRay(origin, East, new EntityRaycastOptions
        {
            MaxDistance = 10,
            GameType = GameType.Creative
        })).Entity);

        IReadOnlyList<EntityRaycastHit> withoutPlayersOrMonsters = fixture.Dimension.GetEntitiesFromRay(
            origin, East, new EntityRaycastOptions
            {
                MaxDistance = 10,
                ExcludeFamilies = ["monster"],
                ExcludeGameTypes = [GameType.Creative]
            });
        Assert.Same(chicken, Assert.Single(withoutPlayersOrMonsters).Entity);
    }

    [Fact]
    public void ViewDirectionHelpersUseEyeRayAndExcludeSelfWithoutMutatingOptions()
    {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        player.Position.X = 0.5f;
        player.Position.Y = 5;
        player.Position.Z = 0.5f;
        player.Rotation.X = 0;
        player.Rotation.Y = -90; // looking toward +X
        fixture.World.AddPlayer(player);

        Entity front = SpawnMob(fixture.Dimension, "minecraft:zombie", 4.5f, 5, 0.5f);
        Entity behindWall = SpawnMob(fixture.Dimension, "minecraft:zombie", 10.5f, 5, 0.5f);
        int eyeBlockY = (int)MathF.Floor(player.Position.Y + player.GetEyeHeight());
        fixture.Dimension.SetPermutation(8, eyeBlockY, 0, Block("minecraft:stone"));

        EntityRaycastOptions options = new() { MaxDistance = 14 };
        EntityRaycastHit visible = Assert.Single(player.GetEntitiesFromViewDirection(options));
        Assert.Same(front, visible.Entity);
        Assert.Null(options.IgnoredEntity);

        options.IgnoreBlockCollision = true;
        IReadOnlyList<EntityRaycastHit> all = player.GetEntitiesFromViewDirection(options);
        Assert.Equal(2, all.Count);
        Assert.Same(front, all[0].Entity);
        Assert.Same(behindWall, all[1].Entity);

        BlockRaycastHit? block = player.GetBlockFromViewDirection(new BlockRaycastOptions { MaxDistance = 14 });
        Assert.NotNull(block);
        Assert.Equal(8, block.Value.BlockPosition.X);
        Assert.Equal(BlockFace.West, block.Value.Face);
    }

    [Fact]
    public void DiagonalRayAndExactBoundaryRaysAreAccurateAndSymmetric()
    {
        using MultiplayerFixture fixture = new();
        fixture.Dimension.SetPermutation(4, 6, 0, Block("minecraft:stone"));

        BlockRaycastHit? diagonal = fixture.Dimension.GetBlockFromRay(
            At(0.5f, 4.5f, 0.5f),
            At(2, 1, 0),
            new BlockRaycastOptions { MaxDistance = 10 }
        );
        Assert.NotNull(diagonal);
        Assert.Equal(4, diagonal.Value.BlockPosition.X);
        Assert.Equal(6, diagonal.Value.BlockPosition.Y);
        Assert.Equal(BlockFace.West, diagonal.Value.Face);
        Assert.Equal(0.25f, diagonal.Value.FaceLocation.Y, 3);

        Assert.Null(fixture.Dimension.GetBlockFromRay(
            At(4.0f, 6.5f, 0.5f),
            West,
            new BlockRaycastOptions { MaxDistance = 5 }
        ));

        // Standing on the east face of stone at x=4 (origin.X == 5.0) looking west (-X) hits the east face at distance 0.
        BlockRaycastHit? touching = fixture.Dimension.GetBlockFromRay(
            At(5.0f, 6.5f, 0.5f),
            West,
            new BlockRaycastOptions { MaxDistance = 5 }
        );
        Assert.NotNull(touching);
        Assert.Equal(4, touching.Value.BlockPosition.X);
        Assert.Equal(BlockFace.East, touching.Value.Face);
        Assert.Equal(0f, touching.Value.Distance, 3);
    }

    [Fact]
    public void RaycastingDownOntoFenceHitsWithinBlockUnitBounds()
    {
        using MultiplayerFixture fixture = new();
        fixture.Dimension.SetPermutation(2, 5, 2, Block("minecraft:oak_fence"));

        BlockRaycastHit? hit = fixture.Dimension.GetBlockFromRay(
            At(2.5f, 6.25f, 2.5f),
            Down,
            new BlockRaycastOptions { MaxDistance = 5 }
        );

        Assert.NotNull(hit);
        Assert.Equal(5, hit.Value.BlockPosition.Y);
        Assert.Equal(BlockFace.Up, hit.Value.Face);
        Assert.Equal(0.25f, hit.Value.Distance, 3);
        Assert.Equal(1.0f, hit.Value.FaceLocation.Y, 3);
    }
}
