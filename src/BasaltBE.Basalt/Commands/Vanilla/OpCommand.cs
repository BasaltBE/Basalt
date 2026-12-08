using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Permissions;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class OpCommand : Command {
    public OpCommand() : base("op", "Grants operator status to a player.", "basalt.operator") {
        AddOverload(new CommandParameter("targets", new TargetEnum(playersOnly: true, selectorsOnly: true)));
        AddOverload(new CommandParameter("player", new StringEnum()));
    }

    public override CommandResult Execute(CommandContext context) {
        if (context.Arguments[0] is Entity[] targets) {
            if (targets.Length == 0) return new(false, "§cNo players matched the target.§r");

            List<string> granted = [];
            foreach (Entity target in targets) {
                if (target is Player player &&
                    context.Server.Permissions.Get(player.Xuid, player.Username).Add("basalt.operator"))
                    granted.Add(player.Username);
            }

            return granted.Count == 0
                ? new(false, $"§cCould not op (already op or higher): {string.Join(", ", targets.OfType<Player>().Select(static player => player.Username))}.§r")
                : new(true, $"§7Opped §a{string.Join("§7, §a", granted)}§7.§r");
        }

        string name = context.Get<string>("player");
        PlayerPermissions? permissions = context.Server.Permissions.GetByName(name);
        if (permissions is null) return new(false, $"§cUnknown player '{name}'. The player must have joined before.§r");
        if (!permissions.Add("basalt.operator")) return new(false, $"§cCould not op (already op or higher): {name}.§r");

        return new(true, $"§7Opped §a{name}§7.§r");
    }
}
