namespace BasaltBE.Basalt.Blocks.Types;

[Flags]
internal enum BlockCollisionFlags : byte {
    None = 0,
    Empty = 1 << 0,
    FullCube = 1 << 1,
    SafeFloor = 1 << 2,
    PathBodyHazard = 1 << 3,
    Water = 1 << 4,
    Lava = 1 << 5,
    Fire = 1 << 6,
    SoulFire = 1 << 7,
    FluidOrFire = Water | Lava | Fire
}
