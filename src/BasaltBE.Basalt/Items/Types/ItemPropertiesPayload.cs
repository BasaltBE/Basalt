using System.Text.Json.Serialization;
using BasaltBE.Nbt.Enums;
using BasaltBE.Nbt.Types;

namespace BasaltBE.Basalt.Items.Types;

public sealed class ItemPropertiesPayload {
    public string[] Components = [];
    public string[] ItemTags = [];
    public bool Stackable;
    public int MaxAmount;
    [JsonInclude, JsonPropertyName("entityPlacer")]
    public Dictionary<string, string>? EntityPlacer;
    public Dictionary<string, Tag> Values = new(StringComparer.Ordinal);

    public CompoundTag ToComponentData() {
        if (Components.Length == 0 && ItemTags.Length == 0 && Values.Count == 0) return new CompoundTag();

        CompoundTag components = new();
        if (Values.TryGetValue("item_properties", out Tag? itemProperties)) components.Add("item_properties", itemProperties);

        foreach (string identifier in Components) {
            if (identifier == "item_properties") continue;

            Tag? value = Values.GetValueOrDefault(identifier);
            if (identifier == "minecraft:foil" && value is IntTag foil) {
                value = new ByteTag { Value = foil.Value == 0 ? (byte)0 : (byte)1 };
            }

            if (value is null && identifier == "minecraft:entity_placer" &&
                EntityPlacer?.GetValueOrDefault("entity") is { Length: > 0 } entity) {
                value = new CompoundTag()
                    .Add("entity", new StringTag { Value = entity })
                    .Add("use_on", new ListTag { ElementType = TagType.String })
                    .Add("dispense_on", new ListTag { ElementType = TagType.String });
            }

            components.Add(identifier, value ?? new CompoundTag());
        }

        ListTag itemTags = new() { ElementType = TagType.String };
        foreach (string itemTag in ItemTags) itemTags.Value.Add(new StringTag { Value = itemTag });

        components.Add("item_tags", itemTags);

        CompoundTag data = new();
        data.Add("components", components);
        return data;
    }
}
