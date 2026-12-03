using BasaltBE.Basalt.Entities.Effects;

namespace BasaltBE.Basalt.Commands.Enums;

internal sealed class EffectEnum() : CustomEnum("Effect", [], soft: true) {
    public override IEnumerable<string> Options => EffectPalette.GetIdentifiers().Select(static identifier =>
        identifier.StartsWith("minecraft:", StringComparison.Ordinal) ? identifier["minecraft:".Length..] : identifier);
}
