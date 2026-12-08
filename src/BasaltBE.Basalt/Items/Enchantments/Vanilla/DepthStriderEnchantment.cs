using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class DepthStriderEnchantment() : Enchantment(
    "minecraft:depth_strider", 3, static item => item.ArmorSlot == ArmorSlot.Feet, (short)EnchantType.DepthStrider, 2,
    "minecraft:frost_walker"
);
