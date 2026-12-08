using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;

namespace BasaltBE.Basalt.Commands.Enums;

public sealed class ItemEnum() : CustomEnum("Item", []) {
    public override IEnumerable<string> Options => ItemPalette.Types
        .Where(static type => type.Identifier is not ("minecraft:log" or "minecraft:log2"))
        .SelectMany(static type => type.Identifier.StartsWith("minecraft:", StringComparison.Ordinal)
            ? new[] { type.Identifier, type.Identifier[10..] }
            : [type.Identifier])
        .Concat(["log", "minecraft:log", "log2", "minecraft:log2"]);

    public override bool Parse(CommandContext context, ref CommandReader reader, out object? value) {
        value = null;
        if (!reader.Read(out ReadOnlySpan<char> token)) return false;

        string identifier = CommandReader.Text(token);
        if (!identifier.Contains(':')) identifier = "minecraft:" + identifier;
        value = ItemPalette.Find(LegacyBlockNames.ResolveLog(identifier, 0) ?? identifier);
        return value is not null;
    }
}
