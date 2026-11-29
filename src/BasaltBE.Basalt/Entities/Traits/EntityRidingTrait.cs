using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Types.Components;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

internal sealed class EntityRidingTrait(Entity entity, RideableTrait rideable, int seatIndex) : EntityTrait(entity) {
    internal readonly Entity Vehicle = rideable.Entity;
    internal readonly int SeatIndex = seatIndex;

    public override void OnSpawn() {
        Entity.SetFlag(ActorFlag.Riding, true);
        Entity.SetFlag(ActorFlag.HasGravity, false);
        if (Entity.GetTrait<EntityMovementTrait>() is { } movement) {
            movement.Motion.X = 0;
            movement.Motion.Y = 0;
            movement.Motion.Z = 0;
            movement.AiMotionX = 0;
            movement.AiMotionZ = 0;
        }
        if (Vehicle.GetTrait<EntityMovementTrait>() is { } vehicleMovement) {
            vehicleMovement.AiMotionX = 0;
            vehicleMovement.AiMotionZ = 0;
        }
        Tick();
    }

    public override void OnRemove() {
        Entity.SetFlag(ActorFlag.Riding, false);
        Entity.SetFlag(ActorFlag.HasGravity, true);
        rideable.DetachRider(this);
    }

    public override void Tick() {
        if (Entity.SpawnedDimension is not { } dimension) return;
        if (Entity.Dead || Vehicle.Dead || Vehicle.SpawnedDimension != dimension) {
            Entity.RemoveTrait<EntityRidingTrait>();
            return;
        }

        if (SeatIndex == 0 && Entity.GetTrait<EntityMovementTrait>() is { } riderMovement) {
            if (!Entity.Flags.Get(ActorFlag.NoAi) && Vehicle.GetTrait<EntityMovementTrait>() is { } vehicleMovement) {
                vehicleMovement.AiMotionX = riderMovement.AiMotionX;
                vehicleMovement.AiMotionZ = riderMovement.AiMotionZ;
            }
            riderMovement.AiMotionX = 0;
            riderMovement.AiMotionZ = 0;
        }

        double[]? seatPosition = GetSeat()?.Position;
        float seatX = seatPosition is { Length: > 0 } && double.IsFinite(seatPosition[0])
            ? (float)Math.Clamp(seatPosition[0], -64, 64)
            : 0;
        float seatY = seatPosition is { Length: > 1 } && double.IsFinite(seatPosition[1])
            ? (float)Math.Clamp(seatPosition[1], -64, 64)
            : Vehicle.GetCollisionHeight() * 0.75f;
        float seatZ = seatPosition is { Length: > 2 } && double.IsFinite(seatPosition[2])
            ? (float)Math.Clamp(seatPosition[2], -64, 64)
            : 0;
        float x = Vehicle.Position.X + seatX;
        float y = Vehicle.Position.Y + seatY + Entity.GetCollisionHeight() * 0.5f;
        float z = Vehicle.Position.Z + seatZ;
        float yaw = Vehicle.Rotation.Y;
        float headRotation = Vehicle.HeadRotation;
        if (Entity.Position.X == x && Entity.Position.Y == y && Entity.Position.Z == z &&
            Entity.Rotation.Y == yaw && Entity.HeadRotation == headRotation)
            return;

        Entity.Position.X = x;
        Entity.Position.Y = y;
        Entity.Position.Z = z;
        Entity.Rotation.Y = yaw;
        Entity.HeadRotation = headRotation;
        Entity.OnMove();
        dimension.Broadcast(CreatePositionUpdate(), Entity);
    }

    internal EntityRideableSeat? GetSeat() {
        EntityRideableSeat[]? seats = Vehicle.Type?.PropertiesPayload?.Components.Rideable?.Seats;
        if (seats is null || seats.Length == 0) return null;
        return seats[Math.Min(SeatIndex, seats.Length - 1)];
    }

    internal MoveActorAbsolutePacket CreatePositionUpdate() => new() {
        MoveData = new MoveActorAbsoluteData {
            ActorRuntimeId = Entity.RuntimeId,
            Header = 0x02,
            Position = new Vec3 { X = Entity.Position.X, Y = Entity.Position.Y, Z = Entity.Position.Z },
            RotationX = unchecked((byte)(Entity.Rotation.X * 256 / 360)),
            RotationY = unchecked((byte)(Entity.Rotation.Y * 256 / 360)),
            RotationYHead = unchecked((byte)(Entity.HeadRotation * 256 / 360))
        }
    };

    internal ActorDataItem CreateSeatPositionData() {
        double[]? position = GetSeat()?.Position;
        return new ActorDataItem {
            Id = (uint)ActorDataId.RiderSeatPosition,
            Type = DataItemType.Vec3,
            Value = new Vec3 {
                X = position is { Length: > 0 } && double.IsFinite(position[0]) ? (float)position[0] : 0,
                Y = position is { Length: > 1 } && double.IsFinite(position[1]) ? (float)position[1] : 0,
                Z = position is { Length: > 2 } && double.IsFinite(position[2]) ? (float)position[2] : 0
            }
        };
    }
}
