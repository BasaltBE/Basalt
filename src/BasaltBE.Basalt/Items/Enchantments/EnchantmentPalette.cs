using BasaltBE.Basalt.Items.Enchantments.Vanilla;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments;

internal static class EnchantmentPalette {
    public static readonly ProtectionEnchantment Protection = new();
    public static readonly EfficiencyEnchantment Efficiency = new();
    public static readonly SilkTouchEnchantment SilkTouch = new();
    public static readonly UnbreakingEnchantment Unbreaking = new();
    public static readonly FortuneEnchantment Fortune = new();
    public static readonly AquaAffinityEnchantment AquaAffinity = new();
    public static readonly BaneOfArthropodsEnchantment BaneOfArthropods = new();
    public static readonly BindingEnchantment Binding = new();
    public static readonly BlastProtectionEnchantment BlastProtection = new();
    public static readonly Enchantment Breach = new(
        "minecraft:breach", 4, IsMace, (short)EnchantType.Breach, 4, "minecraft:density"
    );
    public static readonly Enchantment Channeling = new(
        "minecraft:channeling", 1, IsTrident, (short)EnchantType.Channeling, 4, "minecraft:riptide"
    );
    public static readonly Enchantment Density = new(
        "minecraft:density", 5, IsMace, (short)EnchantType.Density, 2, "minecraft:breach"
    );
    public static readonly DepthStriderEnchantment DepthStrider = new();
    public static readonly FeatherFallingEnchantment FeatherFalling = new();
    public static readonly FireAspectEnchantment FireAspect = new();
    public static readonly FireProtectionEnchantment FireProtection = new();
    public static readonly FlameEnchantment Flame = new();
    public static readonly FrostWalkerEnchantment FrostWalker = new();
    public static readonly ImpalingEnchantment Impaling = new();
    public static readonly InfinityEnchantment Infinity = new();
    public static readonly KnockbackEnchantment Knockback = new();
    public static readonly LootingEnchantment Looting = new();
    public static readonly Enchantment LuckOfTheSea = new(
        "minecraft:luck_of_the_sea", 3, IsFishingRod, (short)EnchantType.LuckOfTheSea, 2
    );
    public static readonly LungeEnchantment Lunge = new();
    public static readonly Enchantment Lure = new(
        "minecraft:lure", 3, IsFishingRod, (short)EnchantType.Lure, 2
    );
    public static readonly MendingEnchantment Mending = new();
    public static readonly Enchantment Multishot = new(
        "minecraft:multishot", 1, IsCrossbow, (short)EnchantType.Multishot, 4, "minecraft:piercing"
    );
    public static readonly Enchantment Piercing = new(
        "minecraft:piercing", 4, IsCrossbow, (short)EnchantType.Piercing, 1, "minecraft:multishot"
    );
    public static readonly ProjectileProtectionEnchantment ProjectileProtection = new();
    public static readonly PowerEnchantment Power = new();
    public static readonly PunchEnchantment Punch = new();
    public static readonly Enchantment QuickCharge = new(
        "minecraft:quick_charge", 3, IsCrossbow, (short)EnchantType.QuickCharge, 2
    );
    public static readonly RespirationEnchantment Respiration = new();
    public static readonly Enchantment Riptide = new(
        "minecraft:riptide", 3, IsTrident, (short)EnchantType.Riptide, 4,
        "minecraft:loyalty", "minecraft:channeling"
    );
    public static readonly SharpnessEnchantment Sharpness = new();
    public static readonly SmiteEnchantment Smite = new();
    public static readonly SoulSpeedEnchantment SoulSpeed = new();
    public static readonly SwiftSneakEnchantment SwiftSneak = new();
    public static readonly ThornsEnchantment Thorns = new();
    public static readonly VanishingEnchantment Vanishing = new();
    public static readonly Enchantment WindBurst = new(
        "minecraft:wind_burst", 3, IsMace, (short)EnchantType.WindBurst, 4
    );
    public static readonly Enchantment Loyalty = new(
        "minecraft:loyalty", 3, IsTrident, (short)EnchantType.Loyalty, 1, "minecraft:riptide"
    );

    private static readonly Enchantment[] enchantments = [
        AquaAffinity, BaneOfArthropods, Binding, BlastProtection, Breach, Channeling, Density, DepthStrider,
        Efficiency, FeatherFalling, FireAspect, FireProtection, Flame, Fortune, FrostWalker, Impaling, Knockback,
        Looting, Loyalty, LuckOfTheSea, Lunge, Lure, Mending, Multishot, Piercing, Power, ProjectileProtection,
        Protection, Punch, QuickCharge, Respiration, Riptide, Sharpness, SilkTouch, Smite, SoulSpeed, SwiftSneak,
        Thorns, Unbreaking, Vanishing, WindBurst, Infinity
    ];
    private static readonly Dictionary<short, Enchantment> ByBedrockId = enchantments.ToDictionary(
        static enchantment => enchantment.BedrockId!.Value
    );

    public static ReadOnlySpan<Enchantment> Enchantments => enchantments;

    public static Enchantment? Find(string identifier) {
        foreach (Enchantment enchantment in enchantments)
            if (string.Equals(enchantment.Identifier, identifier, StringComparison.Ordinal)) return enchantment;
        return null;
    }

    public static Enchantment? Find(short bedrockId) => ByBedrockId.GetValueOrDefault(bedrockId);

    internal static bool IsSword(ItemType item) => item.ToolType.HasFlag(ToolType.Sword);
    internal static bool IsMiningTool(ItemType item) =>
        (item.ToolType & (ToolType.Axe | ToolType.Pickaxe | ToolType.Shovel | ToolType.Hoe)) != 0;
    internal static bool IsMeleeWeapon(ItemType item) => IsSword(item) || item.Identifier.EndsWith("_axe", StringComparison.Ordinal);
    private static bool IsMace(ItemType item) => item.Identifier == "minecraft:mace";
    internal static bool IsBow(ItemType item) => item.Identifier == "minecraft:bow";
    private static bool IsCrossbow(ItemType item) => item.Identifier == "minecraft:crossbow";
    private static bool IsFishingRod(ItemType item) => item.Identifier == "minecraft:fishing_rod";
    internal static bool IsTrident(ItemType item) => item.Identifier == "minecraft:trident";
    internal static bool IsSpear(ItemType item) => Array.IndexOf(item.Tags, "minecraft:is_spear") >= 0;
    internal static bool IsEnchantable(ItemType item) =>
        item.PropertiesPayload.Components.Contains("minecraft:enchantable", StringComparer.Ordinal);
}
