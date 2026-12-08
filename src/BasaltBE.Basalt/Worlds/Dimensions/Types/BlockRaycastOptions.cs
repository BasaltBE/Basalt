namespace BasaltBE.Basalt.Worlds.Dimensions.Types;

public sealed class BlockRaycastOptions : BlockFilter
{
    public const float DefaultMaxDistance = 16;

    public float MaxDistance = DefaultMaxDistance;
    public bool IncludeLiquidBlocks;
    public bool IncludePassableBlocks;
    public int BlockLayer;
}
