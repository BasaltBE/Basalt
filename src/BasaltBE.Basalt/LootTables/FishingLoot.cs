using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Enchantments;

namespace BasaltBE.Basalt.LootTables;

internal static class FishingLoot {
    private static readonly (string Identifier, int Weight)[] Fish = [
        ("minecraft:cod", 60), ("minecraft:salmon", 25), ("minecraft:tropical_fish", 2), ("minecraft:pufferfish", 13)
    ];
    private static readonly (string Identifier, int Weight)[] Junk = [
        ("minecraft:leather_boots", 10), ("minecraft:leather", 10), ("minecraft:bone", 10), ("minecraft:potion", 10),
        ("minecraft:string", 5), ("minecraft:fishing_rod", 2), ("minecraft:bowl", 10), ("minecraft:stick", 5),
        ("minecraft:ink_sac", 1), ("minecraft:tripwire_hook", 10), ("minecraft:rotten_flesh", 10)
    ];
    private static readonly (string Identifier, int Weight)[] Treasure = [
        ("minecraft:nautilus_shell", 5), ("minecraft:waterlily", 5), ("minecraft:name_tag", 5),
        ("minecraft:saddle", 5), ("minecraft:bow", 5), ("minecraft:fishing_rod", 5), ("minecraft:enchanted_book", 6)
    ];

    internal static ItemStack Roll(int luck) {
        int junkWeight = 10 - 2 * luck;
        int treasureWeight = 5 + 2 * luck;
        int category = Random.Shared.Next(junkWeight + treasureWeight + 85 - luck);
        bool treasure = category >= junkWeight && category < junkWeight + treasureWeight;
        var table = category < junkWeight ? Junk : treasure ? Treasure : Fish;
        int selection = Random.Shared.Next(table.Sum(static entry => entry.Weight));
        string identifier = table[0].Identifier;
        foreach (var entry in table) {
            selection -= entry.Weight;
            if (selection >= 0) continue;

            identifier = entry.Identifier;
            break;
        }

        ItemStack item = new(identifier, identifier == "minecraft:ink_sac" ? (ushort)10 : (ushort)1);
        if (item.Type.MaxDurability > 0) {
            float remaining = treasure ? Random.Shared.NextSingle() * 0.25f : Random.Shared.NextSingle() * 0.9f;
            item.SetDamage(Math.Min(item.Type.MaxDurability - 1, (int)(item.Type.MaxDurability * (1 - remaining))));
        }

        if (treasure) {
            Enchantment? chosen = null;
            int candidates = 0;
            foreach (Enchantment enchantment in EnchantmentPalette.Enchantments) {
                if (identifier != "minecraft:enchanted_book" && !enchantment.AppliesTo(item.Type)) continue;
                if (Random.Shared.Next(++candidates) == 0) chosen = enchantment;
            }
            if (chosen is not null) item.AddEnchantment(chosen, Random.Shared.Next(1, chosen.MaximumLevel + 1));
        }

        return item;
    }
}
