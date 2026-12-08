using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class SwiftSneakEnchantment() : Enchantment(
    "minecraft:swift_sneak", 3, static item => item.ArmorSlot == ArmorSlot.Legs, (short)EnchantType.SwiftSneak, 4
);
