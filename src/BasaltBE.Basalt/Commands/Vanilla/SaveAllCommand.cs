using BasaltBE.Basalt.Commands.Types;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class SaveAllCommand : Command {
    public SaveAllCommand() : base("save-all", "Saves world and player data.", "basalt.operator") {
        AddOverload();
    }

    public override CommandResult Execute(CommandContext context) {
        bool queued = context.Server.SaveAll();
        return new(queued, queued
            ? "§7Saving all world and player data.§r"
            : "§cCould not queue all saves because a storage queue is full.§r");
    }
}
