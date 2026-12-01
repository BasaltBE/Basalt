using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class UnbreakingEnchantment() : Enchantment(
    "minecraft:unbreaking", 3, static item => item.MaxDurability > 0, (short)EnchantType.Unbreaking, 1
) {
    internal static int OnAttackEntity(EnchantDurabilityContext context) {
        ItemType item = context.Item.Type;
        bool weapon = (item.ToolType & (ToolType.Sword | ToolType.Axe)) != 0 ||
            item.Identifier is "minecraft:trident" or "minecraft:mace" ||
            Array.IndexOf(item.Tags, "minecraft:is_spear") >= 0;
        return RollWear(context, item.ArmorSlot is null && weapon);
    }

    internal static int OnBreakBlock(EnchantDurabilityContext context) {
        ItemType item = context.Item.Type;
        bool tool = (item.ToolType & (ToolType.Pickaxe | ToolType.Axe | ToolType.Shovel | ToolType.Hoe)) != 0 ||
            item.Identifier == "minecraft:shears";
        return RollWear(context, item.ArmorSlot is null && tool);
    }

    internal static int OnHurt(EnchantDurabilityContext context) =>
        RollWear(context, context.Item.Type.ArmorSlot is not null);

    internal static int OnSoulSpeed(EnchantDurabilityContext context) =>
        RollWear(context, context.Item.Type.ArmorSlot == ArmorSlot.Feet);

    internal static int OnReelIn(EnchantDurabilityContext context) =>
        RollWear(context, EnchantmentPalette.IsFishingRod(context.Item.Type));

    internal static int OnShootBow(EnchantDurabilityContext context) =>
        RollWear(context, context.Item.Type.Identifier == "minecraft:bow");

    internal static int OnShearEntity(EnchantDurabilityContext context) =>
        RollWear(context, context.Item.Type.Identifier == "minecraft:shears");

    internal static int OnIgnite(EnchantDurabilityContext context) =>
        RollWear(context, context.Item.Type.Identifier == "minecraft:flint_and_steel");

    internal static int OnModifyBlock(EnchantDurabilityContext context) =>
        RollWear(context, (context.Item.Type.ToolType & (ToolType.Axe | ToolType.Shovel | ToolType.Hoe)) != 0);

    internal static int RollWear(EnchantDurabilityContext context, bool applyUnbreaking) {
        ItemType type = context.Item.Type;
        int level = applyUnbreaking ? context.Item.GetEnchantmentLevel(EnchantmentPalette.Unbreaking) : 0;
        int minimumChance = type.DurabilityDamageChanceMinimum;
        int maximumChance = type.DurabilityDamageChanceMaximum;
        if (level == 0) {
            int chance = minimumChance == maximumChance ? minimumChance : Random.Shared.Next(minimumChance, maximumChance + 1);
            return chance >= 100 || Random.Shared.Next(100) < chance ? context.Amount : 0;
        }

        int wear = 0;
        for (int point = 0; point < context.Amount; point++) {
            int chance = minimumChance == maximumChance ? minimumChance : Random.Shared.Next(minimumChance, maximumChance + 1);
            if (chance < 100 && Random.Shared.Next(100) >= chance) continue;

            if (type.ArmorSlot is not null && Random.Shared.Next(100) < 60 || Random.Shared.Next(level + 1) == 0)
                wear++;
        }

        return wear;
    }
}
