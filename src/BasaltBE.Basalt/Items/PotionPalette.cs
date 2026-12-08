using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Effects;
using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Items.Types;

namespace BasaltBE.Basalt.Items;

internal static class PotionPalette {
    private static readonly string[] bottleIdentifiers = ["minecraft:potion", "minecraft:splash_potion", "minecraft:lingering_potion"];
    internal static ReadOnlySpan<string> BottleIdentifiers => bottleIdentifiers;

    private static readonly Potion[] potions = [
        new(0x385dc6),
        new(0x385dc6),
        new(0x385dc6),
        new(0x385dc6),
        new(0x385dc6),
        new(0x1f1fa1, 16, 180),
        new(0x1f1fa1, 16, 480),
        new(0x7f8392, 14, 180),
        new(0x7f8392, 14, 480),
        new(0x22ff4c, 8, 180),
        new(0x22ff4c, 8, 480),
        new(0x22ff4c, 8, 90, 1),
        new(0xe49a3a, 12, 180),
        new(0xe49a3a, 12, 480),
        new(0x7cafc6, 1, 180),
        new(0x7cafc6, 1, 480),
        new(0x7cafc6, 1, 90, 1),
        new(0x5a6c81, 2, 90),
        new(0x5a6c81, 2, 240),
        new(0x2e5299, 13, 180),
        new(0x2e5299, 13, 480),
        new(0xf82423, 6, 0),
        new(0xf82423, 6, 0, 1),
        new(0x430a09, 7, 0),
        new(0x430a09, 7, 0, 1),
        new(0x4e9331, 19, 45),
        new(0x4e9331, 19, 120),
        new(0x4e9331, 19, 22.5f, 1),
        new(0xcd5cab, 10, 45),
        new(0xcd5cab, 10, 120),
        new(0xcd5cab, 10, 22.5f, 1),
        new(0x932423, 5, 180),
        new(0x932423, 5, 480),
        new(0x932423, 5, 90, 1),
        new(0x484d48, 18, 90),
        new(0x484d48, 18, 240),
        new(0x352a27, 20, 40, 1),
        new(0x5a6c81, 2, 20, 3, 11, 2),
        new(0x5a6c81, 2, 40, 3, 11, 2),
        new(0x5a6c81, 2, 20, 5, 11, 3),
        new(0xf3cfb9, 27, 90),
        new(0xf3cfb9, 27, 240),
        new(0x5a6c81, 2, 20, 3),
        new(0xb8c3d5, 32, 180),
        new(0x736156, 33, 180),
        new(0x99db4c, 34, 180),
        new(0x8c9b8c, 35, 180),
        new(0x9eeeee, 38, 45),
        new(0x9eeeee, 38, 90)
    ];

    internal static int Count => potions.Length;

    internal static bool Bottle(ItemType type) =>
        type.Identifier is "minecraft:potion" or "minecraft:splash_potion" or "minecraft:lingering_potion";

    internal static bool Drink(ItemStack item) => item.Type.Identifier == "minecraft:milk_bucket" ||
        item.Type.Identifier == "minecraft:potion" && item.Metadata < Count;

    internal static Potion Find(uint metadata) => metadata < Count ? potions[metadata] : potions[0];

    internal readonly record struct Potion(int Color, int EffectId = 0, float Seconds = 0, int Amplifier = 0,
        int SecondaryEffectId = 0, int SecondaryAmplifier = 0) {
        internal bool Apply(Entity target, float durationScale, float instantScale, Entity? source = null) {
            if (target.Dead || target.GetTrait<EntityEffectTrait>() is not { } effects) return false;

            bool applied = ApplyEffect(effects, EffectId, Amplifier, durationScale, instantScale, source);
            if (SecondaryEffectId != 0)
                applied |= ApplyEffect(effects, SecondaryEffectId, SecondaryAmplifier, durationScale, instantScale, source);
            return applied;
        }

        private bool ApplyEffect(EntityEffectTrait traits, int id, int amplifier, float durationScale,
            float instantScale, Entity? source) {
            if (id == 0 || EffectPalette.Find(id) is not { } effect) return false;

            if (effect is InstantEffect instant)
                return instant.ApplyInstant(new EffectContext(traits.Entity, amplifier, 1), instantScale, source);

            int duration = (int)(Seconds * 20 * durationScale + 0.5f);
            return duration >= 20 && traits.Apply(effect, duration, amplifier);
        }
    }
}
