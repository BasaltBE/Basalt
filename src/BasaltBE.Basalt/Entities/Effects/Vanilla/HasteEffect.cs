namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class HasteEffect() : Effect("minecraft:haste", 3) {
    internal static float MiningMultiplier(int amplifier) => 1 + (amplifier + 1) * 0.2f;
}
