namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class ResistanceEffect() : Effect("minecraft:resistance", 11) {
    internal static float DamageMultiplier(int amplifier) => Math.Max(0, 5 - (amplifier + 1)) / 5f;
}
