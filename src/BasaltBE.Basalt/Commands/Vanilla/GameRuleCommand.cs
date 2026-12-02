using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Basalt.Worlds.Types;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class GameRuleCommand : Command {
    public GameRuleCommand() : base("gamerule", "Sets or queries a game rule value.", "basalt.command.gamerule") {
        CustomEnum rules = new("GameRule", ["keepinventory", "showcoordinates", "falldamage", "tntexplodes", "showdeathmessages"]);
        AddOverload(new CommandParameter("rule", rules));
        AddOverload(new CommandParameter("rule", rules), new CommandParameter("value", new BoolEnum()));
    }

    public override CommandResult Execute(CommandContext context) {
        string name = context.Get<string>("rule");
        if (!Enum.TryParse(name, ignoreCase: true, out GameRule rule) || !Enum.IsDefined(rule))
            return new(false, $"§cUnknown game rule '{name}'.§r");

        World world = context.Player?.Dimension.World ?? context.Server.GetWorld();

        if (Array.Exists(context.Parameters, static parameter => parameter.Name == "value")) {
            bool value = context.Get<bool>("value");
            bool changed = world.GameRules.Set(rule, value);
            string state = value ? "true" : "false";
            return new(true, changed
                ? $"§7Game rule §a{name} §7has been updated to §a{state}§7.§r"
                : $"§7Game rule §a{name} §7is already §a{state}§7.§r");
        }

        return new(true, $"§7Game rule §a{name} §7is §a{(world.GameRules.Get(rule) ? "true" : "false")}§7.§r");
    }
}
