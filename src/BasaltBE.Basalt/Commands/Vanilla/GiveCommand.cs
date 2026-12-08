using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Types;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class GiveCommand : Command {
    public GiveCommand() : base("give", "Gives an item to a player.", "basalt.command.give") {
        AddOverload(
            new("player", new TargetEnum(playersOnly: true)),
            new("item", new ItemEnum()),
            new("amount", new IntEnum(1, 32767), optional: true)
        );
    }

    public override CommandResult Execute(CommandContext context) {
        Entity[] targets = context.Get<Entity[]>("player");
        ItemType item = context.Get<ItemType>("item");
        int amount = context.Get("amount", 1);
        if (targets.Length == 0 || targets.Length > 128) return new(false, "§cSelect between 1 and 128 players.§r");
        if (item.NetworkId == 0 || item.MaxAmount == 0) return new(false, "§cThis item cannot be given.§r");

        int given = 0;
        List<string> recipients = [];
        foreach (Entity target in targets) {
            if (target is not Player { Disposed: false, Spawned: true } player) continue;

            using Lock.Scope tickSync = player.TickSync.EnterScope();
            using Lock.Scope sync = player.Sync.EnterScope();

            if (player.Disposed || player.GetTrait<PlayerInventoryTrait>() is not { } inventory) continue;

            ItemStack? leftover = inventory.Inventory.AddItem(new ItemStack(item, (ushort)amount));
            int inserted = amount - (leftover?.StackSize ?? 0);
            given += inserted;
            recipients.Add(player.Username);
        }

        if (recipients.Count == 0) return new(false, "§cNo selected players are online and spawned.§r");

        return new(true, FormattableString.Invariant(
            $"§7Gave §a{given} §7{item.Identifier} to §a{string.Join("§7, §a", recipients)}§r"
        ));
    }
}
