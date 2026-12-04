using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class SummonCommand : Command {
    public SummonCommand() : base("summon", "Summons an entity.", "basalt.command.summon") {
        AddOverload(
            new CommandParameter("entity", new CustomEnum("EntityType",
                new EntityEnum().Options.Append("chicken_jockey").Append("minecraft:chicken_jockey"))),
            new CommandParameter("position", new PositionEnum(), optional: true)
        );
    }

    public override CommandResult Execute(CommandContext context) {
        string requested = context.Get<string>("entity");
        bool chickenJockey = requested is "chicken_jockey" or "minecraft:chicken_jockey";
        EntityType? type = EntityPalette.Find(chickenJockey
            ? "minecraft:chicken"
            : requested.Contains(':') ? requested : $"minecraft:{requested}");
        if (type is null) return new(false, "§cUnable to summon object.§r");
        if (type.Summonable == false) return new(false, "§cUnable to summon object.§r");

        Dimension? dimension = context.Player?.Dimension;
        float x = 0.5f;
        float y = -60;
        float z = 0.5f;
        if (context.Arguments[1] is Vec3 position) {
            x = position.X;
            y = position.Y;
            z = position.Z;
        } else if (context.Player is { } player) {
            x = player.Position.X;
            y = player.Position.Y;
            z = player.Position.Z;
        } else {
            foreach (Dimension candidate in context.Server.GetWorld().Dimensions.Values) {
                dimension = candidate;
                break;
            }
        }

        if (dimension is null) return new(false, "§cUnable to summon object.§r");

        if (chickenJockey) {
            EntityType? zombieType = EntityPalette.Find("minecraft:zombie");
            if (zombieType is null) return new(false, "§cUnable to summon object.§r");

            Entity chicken = new(type);
            chicken.Position.X = x;
            chicken.Position.Y = y;
            chicken.Position.Z = z;
            if (chicken.GetTrait<RideableTrait>() is null) chicken.AddTrait(new RideableTrait(chicken));
            chicken.Spawn(dimension);

            Entity rider = new(zombieType);
            rider.Position.X = x;
            rider.Position.Y = y;
            rider.Position.Z = z;
            rider.SetFlag(ActorFlag.Baby, true);
            rider.Spawn(dimension);
            chicken.GetTrait<RideableTrait>()!.AttachRider(rider);
        } else if (type.Identifier == "minecraft:lightning_bolt") {
            LightningStrikeTrait.Strike(dimension, new Vec3 { X = x, Y = y, Z = z });
        } else {
            Entity entity = new(type);
            entity.Position.X = x;
            entity.Position.Y = y;
            entity.Position.Z = z;
            entity.Spawn(dimension);
        }
        return new(true, $"§7Summoned §a{requested}§7.§r");
    }
}
