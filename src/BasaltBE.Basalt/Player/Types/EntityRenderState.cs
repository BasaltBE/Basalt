using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Types;

internal sealed class EntityRenderState(Entity entity) {
    internal readonly Entity Entity = entity;
    internal readonly bool IsTnt = entity.Type?.Identifier == "minecraft:tnt";
    internal ulong Seen;
    internal bool RidingLinkSent;
    internal float X = entity.Position.X;
    internal float Y = entity.Position.Y;
    internal float Z = entity.Position.Z;
    internal float Pitch = entity.Rotation.X;
    internal float Yaw = entity.Rotation.Y;
    internal float HeadYaw = entity.HeadRotation;
    internal bool Grounded = entity.Movement?.Grounded ?? false;
    internal int TicksSinceMovementUpdate;
    internal float MotionX = entity.Movement?.Motion.X ?? 0;
    internal float MotionY = entity.Movement?.Motion.Y ?? 0;
    internal float MotionZ = entity.Movement?.Motion.Z ?? 0;
}
