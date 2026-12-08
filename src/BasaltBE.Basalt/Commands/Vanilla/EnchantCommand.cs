using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Enchantments;

namespace BasaltBE.Basalt.Commands.Vanilla;

public sealed class EnchantCommand : Command {
    public EnchantCommand(EnchantmentRegistry enchantments)
        : base("enchant", "Adds an enchantment to a player's selected item.", "basalt.command.enchant") {
        AddOverload(
            new("target", new TargetEnum(playersOnly: true)),
            new("enchantment", new EnchantmentEnum(enchantments)),
            new("level", new IntEnum(1, short.MaxValue), optional: true)
        );
    }

    public override CommandResult Execute(CommandContext context) {
        Entity[] targets = context.Get<Entity[]>("target");
        Enchantment enchantment = context.Get<Enchantment>("enchantment");
        int level = context.Get("level", 1);
        if (targets.Length is 0 or > 128) return new(false, "§cSelect between 1 and 128 players.§r");

        List<string> enchanted = [];
        foreach (Entity entity in targets) {
            if (entity is not Player { Spawned: true, Disposed: false } player ||
                player.GetTrait<PlayerInventoryTrait>() is not { } inventory)
                continue;

            using Lock.Scope tickSync = player.TickSync.EnterScope();
            using Lock.Scope sync = player.Sync.EnterScope();

            ItemStack? item = inventory.Inventory.GetItem(inventory.SelectedSlot);
            if (item is null || !enchantment.AppliesTo(item.Type)) continue;

            bool incompatible = false;
            foreach (string identifier in enchantment.IncompatibleWith.Span) incompatible |= item.GetEnchantmentLevel(identifier) > 0;
            if (incompatible) continue;

            item.AddEnchantment(enchantment, level);
            enchanted.Add(player.Username);
        }

        return enchanted.Count == 0
            ? new(false, $"§cThe selected enchantment can't be added to the target item: {enchantment.Identifier}.§r")
            : new(true, $"§7Enchanted items for §a{string.Join("§7, §a", enchanted)}§7.§r");
    }
}
