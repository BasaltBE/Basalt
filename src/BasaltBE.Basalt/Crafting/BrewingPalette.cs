using System.Text.Json;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Crafting;

internal sealed class BrewingPalette {
    private readonly Dictionary<(int Input, int Reagent, uint Metadata, uint ReagentMetadata), (ItemType Type, uint Metadata)> potions;
    private readonly Dictionary<(int Input, int Reagent), ItemType> containers = [];
    private readonly HashSet<int> reagents = [];

    internal BrewingPalette(JsonElement root, CraftingDataPacket packet) {
        JsonElement potionMixes = root.GetProperty("potionMixes");
        int potionCapacity = potionMixes.GetArrayLength() + 6;
        potions = new(potionCapacity);
        List<PotionMixDataEntry> potionEntries = new(potionCapacity);

        foreach (JsonElement mix in potionMixes.EnumerateArray()) {
            if (ReadMixItems(mix) is not { } items) continue;

            AddPotion(items.Input, mix.GetProperty("inputMeta").GetUInt32(),
                items.Reagent, mix.GetProperty("reagentMeta").GetUInt32(),
                items.Output, mix.GetProperty("outputMeta").GetUInt32(), potionEntries);
        }

        ItemType? iceBall = ItemPalette.Find("minecraft:ice_ball");
        ItemType? redstone = ItemPalette.Find("minecraft:redstone");
        foreach (string identifier in PotionPalette.BottleIdentifiers) {
            if (ItemPalette.Find(identifier) is not { } bottle) continue;

            if (iceBall is not null) AddPotion(bottle, 4, iceBall, 0, bottle, 47, potionEntries);
            if (redstone is not null) AddPotion(bottle, 47, redstone, 0, bottle, 48, potionEntries);
        }

        JsonElement containerMixes = root.GetProperty("containerMixes");
        List<ContainerMixDataEntry> containerEntries = new(containerMixes.GetArrayLength());
        foreach (JsonElement mix in containerMixes.EnumerateArray()) {
            if (ReadMixItems(mix) is not { } items) continue;

            int input = items.Input.NetworkId;
            int reagent = items.Reagent.NetworkId;
            containers.Add((input, reagent), items.Output);
            reagents.Add(reagent);
            containerEntries.Add(new() {
                FromItemId = input,
                ReagentItemId = reagent,
                ToItemId = items.Output.NetworkId
            });
        }

        packet.PotionMixes = potionEntries.ToArray();
        packet.ContainerMixes = containerEntries.ToArray();
    }

    internal bool IsIngredient(ItemStack item) => reagents.Contains(item.Type.NetworkId);

    private static (ItemType Input, ItemType Reagent, ItemType Output)? ReadMixItems(JsonElement mix) {
        if (ItemPalette.Find(mix.GetProperty("inputId").GetString()!) is not { } input ||
            ItemPalette.Find(mix.GetProperty("reagentId").GetString()!) is not { } reagent ||
            ItemPalette.Find(mix.GetProperty("outputId").GetString()!) is not { } output)
            return null;

        return (input, reagent, output);
    }

    internal (ItemType Type, uint Metadata)? Find(ItemStack? bottle, ItemStack ingredient) {
        if (bottle is null || !PotionPalette.Bottle(bottle.Type) || bottle.Metadata >= PotionPalette.Count) return null;

        int input = bottle.Type.NetworkId;
        int reagent = ingredient.Type.NetworkId;
        if (potions.TryGetValue((input, reagent, bottle.Metadata, ingredient.Metadata), out var result)) return result;

        return ingredient.Metadata == 0 && containers.TryGetValue((input, reagent), out ItemType? output)
            ? (output, bottle.Metadata)
            : null;
    }

    private void AddPotion(ItemType input, uint inputMetadata, ItemType reagent, uint reagentMetadata,
        ItemType output, uint outputMetadata, List<PotionMixDataEntry> entries) {
        if (!potions.TryAdd((input.NetworkId, reagent.NetworkId, inputMetadata, reagentMetadata), (output, outputMetadata)))
            return;

        reagents.Add(reagent.NetworkId);
        entries.Add(new() {
            FromPotionId = input.NetworkId,
            FromItemAux = (int)inputMetadata,
            ReagentItemId = reagent.NetworkId,
            ReagentItemAux = (int)reagentMetadata,
            ToPotionId = output.NetworkId,
            ToItemAux = (int)outputMetadata
        });
    }
}
