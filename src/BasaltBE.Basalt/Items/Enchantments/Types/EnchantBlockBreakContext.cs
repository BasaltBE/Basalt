namespace BasaltBE.Basalt.Items.Enchantments.Types;

internal struct EnchantBlockBreakContext(ItemStack tool) {
    internal readonly ItemStack Tool = tool;
    internal int FortuneLevel;
    internal bool SilkTouch;
}
