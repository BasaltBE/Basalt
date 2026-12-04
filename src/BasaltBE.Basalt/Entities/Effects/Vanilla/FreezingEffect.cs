namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class FreezingEffect() : Effect("minecraft:freezing", 38) {
    internal static bool Immune(Entity entity) => entity.Type?.Identifier is
        "minecraft:frostbite" or "minecraft:polar_bear" or "minecraft:snow_golem" or "minecraft:stray";
}
