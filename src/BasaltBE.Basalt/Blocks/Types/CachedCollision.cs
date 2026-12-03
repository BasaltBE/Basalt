namespace BasaltBE.Basalt.Blocks.Types;

internal sealed class CachedCollision(
    BlockCollisionBox[] boxes,
    BlockCollisionFlags flags,
    float surfaceFriction,
    bool solid,
    float fluidSurfaceHeight = 0,
    bool fluidFalling = false
) {
    internal static readonly BlockCollisionBox[] FullCubeBoxes = [new(0, 0, 0, 1, 1, 1)];

    public readonly BlockCollisionBox[] Boxes = boxes;
    public readonly BlockCollisionFlags Flags = flags;
    public readonly float SurfaceFriction = surfaceFriction;
    public readonly bool Solid = solid;
    public readonly float FluidSurfaceHeight = fluidSurfaceHeight;
    public readonly bool FluidFalling = fluidFalling;
}
