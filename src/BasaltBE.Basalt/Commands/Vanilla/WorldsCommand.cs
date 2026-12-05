using System.Text;
using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class WorldsCommand : Command {
    private static readonly CustomEnum CreateActionEnum = new("worlds_create_action", ["create"]);
    private static readonly CustomEnum DimensionActionEnum = new("worlds_dimension_action", ["dimension"]);
    private static readonly CustomEnum TeleportActionEnum = new("worlds_teleport_action", ["tp"]);
    private static readonly CustomEnum DimensionOperationEnum = new("worlds_dimension_operation", ["add"]);
    private static readonly CustomEnum DimensionTypeEnum = new("worlds_dimension_type", ["overworld", "nether", "end"]);

    public WorldsCommand() : base("worlds", "List worlds or move to a world.", "basalt.command.worlds") {
        AddOverload();
        AddOverload(
            new("action", CreateActionEnum),
            new("name", new StringEnum())
        );
        AddOverload(
            new("action", DimensionActionEnum),
            new("operation", DimensionOperationEnum),
            new("world", new StringEnum()),
            new("id", new StringEnum()),
            new("type", DimensionTypeEnum),
            new("generator", new StringEnum())
        );
        AddOverload(
            new("action", TeleportActionEnum),
            new("world", new StringEnum()),
            new("dimension", new StringEnum(), optional: true)
        );
    }

    public override string GetUsage() => string.Join('\n',
        "/worlds",
        "/worlds create <name>",
        "/worlds dimension add <world> <id> <type> <generator>",
        "/worlds tp <world> [dimension]"
    );

    public override CommandResult Execute(CommandContext context) {
        if (context.Parameters.Length == 0) return ListWorlds(context.Server);

        if (context.Parameters[0].Name != "action") return new(false, $"§c{GetUsage()}§r");

        string action = context.Get<string>("action");
        if (action == "create" && context.Parameters.Length == 2) return CreateWorld(context);
        if (action == "dimension" && context.Parameters.Length == 6) return AddDimension(context);
        if (action == "tp" && context.Parameters.Length == 3) return TeleportPlayer(context);

        return new(false, $"§c{GetUsage()}§r");
    }

    private static CommandResult CreateWorld(CommandContext context) {
        string name = context.Get<string>("name");

        try {
            context.Server.CreateWorld(
                name,
                static world => world.CreateDimension("minecraft:overworld", DimensionType.Overworld),
                providerName: context.Server.Properties.WorldProvider
            );
        } catch (Exception error) when (
            error is ArgumentException or InvalidOperationException or KeyNotFoundException or IOException or UnauthorizedAccessException
        ) {
            return new(false, $"§c{error.Message}§r");
        }

        return new(true, $"§7Created world §a{name}§7.§r");
    }

    private static CommandResult AddDimension(CommandContext context) {
        World targetWorld;
        try {
            targetWorld = context.Server.GetWorld(context.Get<string>("world"));
        } catch (KeyNotFoundException) {
            return new(false, "§cThat world is not loaded.§r");
        }

        DimensionType type = Enum.Parse<DimensionType>(context.Get<string>("type"), ignoreCase: true);
        string dimensionIdentifier = context.Get<string>("id");

        try {
            targetWorld.CreateDimension(dimensionIdentifier, type, context.Get<string>("generator"));
        } catch (Exception error) when (
            error is ArgumentException or InvalidOperationException or KeyNotFoundException
        ) {
            return new(false, $"§c{error.Message}§r");
        }

        return new(true, $"§7Added dimension §a{dimensionIdentifier} §7({context.Get<string>("type")}) to §a{targetWorld.Identifier}§7.§r");
    }

    private static CommandResult TeleportPlayer(CommandContext context) {
        if (context.Player is not { Spawned: true, Disposed: false } player)
            return new(false, "§cOnly a spawned player can switch worlds.§r");

        World world;
        try {
            world = context.Server.LoadWorld(context.Get<string>("world"),
                static loaded => loaded.CreateDimension("minecraft:overworld", DimensionType.Overworld));
        } catch (Exception error) when (
            error is ArgumentException or InvalidOperationException or KeyNotFoundException or IOException or UnauthorizedAccessException
        ) {
            return new(false, $"§c{error.Message}§r");
        }

        string? identifier = context.Get<string?>("dimension");
        Dimension? dimension = identifier is not null
            ? world.GetDimension(identifier)
            : world.GetDimension(DimensionType.Overworld);
        if (dimension is null && identifier is null) dimension = world.Dimensions.Values.FirstOrDefault();

        if (dimension is null) return new(false, "§cThat dimension is not configured in the world.§r");

        if (ReferenceEquals(player.Dimension, dimension))
            return new(true, $"§7You are already in §a{world.Identifier}/{dimension.Identifier}§7.§r");

        player.TransferTo(dimension);
        return new(true, $"§7Moved to §a{world.Identifier}/{dimension.Identifier}§7.§r");
    }

    private static CommandResult ListWorlds(Server server) {
        IReadOnlyList<World> worlds = server.Worlds;
        HashSet<string> loadedNames = new(worlds.Select(world => world.Identifier), StringComparer.OrdinalIgnoreCase);
        string[] unloaded;
        try {
            unloaded = Directory.Exists("worlds")
                ? Directory.EnumerateDirectories("worlds").Select(Path.GetFileName).OfType<string>()
                    .Where(name => !loadedNames.Contains(name)).Order(StringComparer.OrdinalIgnoreCase).ToArray()
                : [];
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            return new(false, $"§cCould not list saved worlds: {error.Message}§r");
        }

        StringBuilder output = new();
        output.Append("§7Worlds (§w").Append(worlds.Count + unloaded.Length).Append("§7)§r");
        foreach (World world in worlds) {
            int chunks = 0;
            foreach (Dimension dimension in world.Dimensions.Values) chunks += dimension.ChunkCount;

            output.Append("\n§8` §a").Append(world.Identifier)
                .Append(" (§w").Append(world.Dimensions.Count).Append("§7 dimensions, §w")
                .Append(chunks).Append("§7 chunks)§r");
            foreach (Dimension dimension in world.Dimensions.Values) {
                output.Append("\n§8  ` §a").Append(dimension.Identifier)
                    .Append(" (§w").Append(dimension.CustomDefinition?.Identifier ?? dimension.Type.ToString().ToLowerInvariant())
                    .Append("§7, §w").Append(dimension.ChunkCount).Append("§7 chunks)§r");
            }
        }

        foreach (string name in unloaded)
            output.Append("\n§8` §a").Append(name).Append(" §7(unloaded)§r");

        return new(true, output.ToString());
    }
}
