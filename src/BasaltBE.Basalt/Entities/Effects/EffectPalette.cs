using BasaltBE.Basalt.Entities.Effects.Vanilla;

namespace BasaltBE.Basalt.Entities.Effects;

public static class EffectPalette {
    internal static readonly HasteEffect Haste = new();
    internal static readonly MiningFatigueEffect MiningFatigue = new();
    internal static readonly ResistanceEffect Resistance = new();
    internal static readonly FireResistanceEffect FireResistance = new();
    internal static readonly WaterBreathingEffect WaterBreathing = new();
    internal static readonly JumpBoostEffect JumpBoost = new();
    internal static readonly BlindnessEffect Blindness = new();
    internal static readonly LevitationEffect Levitation = new();
    internal static readonly ConduitPowerEffect ConduitPower = new();
    internal static readonly SlowFallingEffect SlowFalling = new();
    internal static readonly BreathOfTheNautilusEffect BreathOfTheNautilus = new();
    internal static readonly WindChargedEffect WindCharged = new();
    internal static readonly WeavingEffect Weaving = new();
    internal static readonly OozingEffect Oozing = new();
    internal static readonly InfestedEffect Infested = new();
    internal static readonly HealthBoostEffect HealthBoost = new();
    internal static readonly AbsorptionEffect Absorption = new();
    internal static readonly FreezingEffect Freezing = new();

    private static readonly Lock sync = new();
    private static readonly Dictionary<string, Effect> byName = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, Effect> byBedrockId = [];

    static EffectPalette() {
        Register(new SpeedEffect());
        Register(new SlownessEffect());
        Register(new StrengthEffect());
        Register(new RegenerationEffect());
        Register(new WeaknessEffect());
        Register(new PoisonEffect());
        Register(Haste);
        Register(MiningFatigue);
        Register(Resistance);
        Register(FireResistance);
        Register(WaterBreathing);
        Register(new WitherEffect());
        Register(JumpBoost);
        Register(new NauseaEffect());
        Register(new NightVisionEffect());
        Register(new HungerEffect());
        Register(new FatalPoisonEffect());
        Register(new DarknessEffect());
        Register(Blindness);
        Register(Levitation);
        Register(ConduitPower);
        Register(SlowFalling);
        Register(new InstantHealthEffect());
        Register(new InstantDamageEffect());
        Register(new SaturationEffect());
        Register(new InvisibilityEffect());
        Register(HealthBoost);
        Register(Absorption);
        Register(new BadOmenEffect());
        Register(new VillageHeroEffect());
        Register(new TrialOmenEffect());
        Register(new RaidOmenEffect());
        Register(BreathOfTheNautilus);
        Register(WindCharged);
        Register(Weaving);
        Register(Oozing);
        Register(Infested);
        Register(Freezing);
    }

    public static void Register(Effect effect) {
        ArgumentNullException.ThrowIfNull(effect);
        lock (sync) {
            if (byName.ContainsKey(effect.Identifier) || byBedrockId.ContainsKey(effect.BedrockId))
                throw new ArgumentException("The effect identifier or Bedrock ID is already registered.", nameof(effect));

            byName.Add(effect.Identifier, effect);
            byBedrockId.Add(effect.BedrockId, effect);
        }
    }

    internal static string[] GetIdentifiers() {
        lock (sync) return [.. byName.Keys];
    }

    public static Effect? Find(string identifier) {
        ArgumentNullException.ThrowIfNull(identifier);
        lock (sync) return byName.GetValueOrDefault(identifier);
    }

    public static Effect? Find(int bedrockId) {
        lock (sync) return byBedrockId.GetValueOrDefault(bedrockId);
    }
}
