using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class ListCommand : Command {
    public ListCommand() : base("list", "Lists players on the server.") {
        Concurrent = true;
        AddOverload();
    }

    public override CommandResult Execute(CommandContext context) {
        int count = 0;
        foreach (World world in context.Server.Worlds) {
            foreach (Dimension dimension in world.Dimensions.Values) {
                foreach (Player player in dimension.GetPlayers()) {
                    if (player.Spawned && !player.Disposed) count++;
                }
            }
        }

        return new(true, FormattableString.Invariant(
            $"§7There are §a{count}§7/§a{context.Server.Properties.MaxPlayers} §7players online.§r"
        ));
    }
}
