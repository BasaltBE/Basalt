using System.Globalization;
using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class TeleportCommand : Command {
    public TeleportCommand() : base("tp", "Teleports entities (players, mobs, etc.).", "basalt.command.tp", ["teleport"]) {
        AddOverload(new CommandParameter("destination", new TargetEnum(playersOnly: true)));
        AddOverload(new("victim", new TargetEnum()), new("destination", new TargetEnum(playersOnly: true)));
        AddOverload(new CommandParameter("position", new PositionEnum()));
        AddOverload(new("victim", new TargetEnum()), new("position", new PositionEnum()));
    }

    public override CommandResult Execute(CommandContext context) {
        Entity[]? selected = null;
        foreach (CommandParameter parameter in context.Parameters)
            if (parameter.Name == "victim") selected = context.Get<Entity[]?>("victim");
        if (selected is null && context.Player is { } sender) selected = [sender];
        if (selected is null || selected.Length == 0) return new(false, "§cNo entities matched the target.§r");

        Dimension? dimension = null;
        Vec3? position = null;
        string? destinationName = null;
        foreach (CommandParameter parameter in context.Parameters) {
            if (parameter.Name == "destination") {
                Entity[] destinations = context.Get<Entity[]>("destination");
                if (destinations.Length != 1 || destinations[0] is not Player destination)
                    return new(false, "§cSelect one destination player.§r");

                dimension = destination.Dimension;
                position = new Vec3 { X = destination.Position.X, Y = destination.Position.Y, Z = destination.Position.Z };
                destinationName = destination.Username;
            }
            if (parameter.Name == "position") position = context.Get<Vec3>("position");
        }

        if (position is null || MathF.Abs(position.X) > 30_000_000 || MathF.Abs(position.Y) > 30_000_000 ||
            MathF.Abs(position.Z) > 30_000_000)
            return new(false, "§cCannot teleport entities outside of the world§r");

        int moved = 0;
        string? movedName = null;
        foreach (Entity entity in selected) {
            if (entity is Player { Spawned: true, Disposed: false } player) {
                player.TransferTo(dimension ?? player.Dimension, position);
                movedName = player.Username;
                moved++;
                continue;
            }
            if (entity.SpawnedDimension is not { } currentDimension) continue;

            Dimension targetDimension = dimension ?? currentDimension;
            if (!ReferenceEquals(currentDimension, targetDimension)) currentDimension.RemoveEntity(entity);
            entity.Position.X = position.X;
            entity.Position.Y = position.Y;
            entity.Position.Z = position.Z;
            if (entity.GetTrait<EntityMovementTrait>() is { } movement) {
                movement.Motion.X = 0;
                movement.Motion.Y = 0;
                movement.Motion.Z = 0;
                movement.Jumping = false;
                movement.HorizontalCollision = false;
                movement.VerticalCollision = false;
                movement.Grounded = false;
                movement.AiMotionX = 0;
                movement.AiMotionZ = 0;
                movement.AiJump = false;
            }
            entity.GetTrait<EntityHealthTrait>()?.ResetFallDamage();
            if (ReferenceEquals(currentDimension, targetDimension)) entity.OnMove();
            else targetDimension.AddEntity(entity);
            movedName = entity.Type?.Identifier ?? "entity";
            moved++;
        }
        if (moved == 0) return new(false, "§cNo selected entities are spawned.§r");

        string destinationText = destinationName ?? string.Create(CultureInfo.InvariantCulture,
            $"{position.X:0.###}, {position.Y:0.###}, {position.Z:0.###}");
        string targetText = moved == 1 ? movedName! : string.Create(CultureInfo.InvariantCulture, $"{moved} entities");
        return new(true, $"§7Teleported §a{targetText} §7to §a{destinationText}§r");
    }
}
