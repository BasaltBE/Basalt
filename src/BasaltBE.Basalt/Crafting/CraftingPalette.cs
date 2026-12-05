using System.Buffers.Binary;
using System.Text.Json;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using BasaltBE.Basalt.Json;

namespace BasaltBE.Basalt.Crafting;

internal static class CraftingPalette {
    private static readonly Dictionary<int, CraftingRecipe> recipes;
    internal static readonly CraftingDataPacket Packet;
    internal static readonly BrewingPalette Brewing;

    static CraftingPalette() {
        Packet = CreatePacket(out recipes, out Brewing);
    }

    internal static CraftingRecipe? FindRecipe(int netId) => recipes.GetValueOrDefault(netId);

    static CraftingDataPacket CreatePacket(out Dictionary<int, CraftingRecipe> recipeMap, out BrewingPalette brewing) {
        using JsonDocument document = RecipeData.Load();
        JsonElement recipes = document.RootElement.GetProperty("recipes");
        List<ShapedRecipePayload> shaped = [];
        List<ShapelessRecipePayload> shapeless = [];
        recipeMap = [];
        uint netId = 1;

        foreach (JsonElement recipe in recipes.EnumerateArray()) {
            int type = recipe.ReadInt32("type", -1);
            bool isShaped = type == 1;
            if (!isShaped && type is not (0 or 5)) continue;

            string identifier = recipe.ReadString("id");
            if (identifier.Length == 0 || !recipe.TryGetProperty("output", out JsonElement outputs) ||
                outputs.ValueKind != JsonValueKind.Array || outputs.GetArrayLength() == 0)
                continue;

            JsonElement output = outputs[0];
            ItemType? result = FindItem(output.ReadString("id"));
            if (result is null) continue;

            ushort resultCount = checked((ushort)Math.Clamp(output.ReadInt32("count", 1), 1, ushort.MaxValue));
            uint resultMetadata = unchecked((uint)output.ReadInt32("auxValue", output.ReadInt32("damage", 0)));
            NetworkItemInstanceDescriptor resultItem = new() {
                Id = result.NetworkId,
                StackSize = resultCount,
                AuxValue = resultMetadata
            };
            string tag = ResolveTag(recipe.ReadString("block"), identifier);
            int priority = recipe.ReadInt32("priority", 0);
            Uuid uuid = CreateUuid(Guid.NewGuid());
            int recipeNetId = checked((int)netId);

            if (isShaped) {
                RecipeIngredient[]? ingredients = ReadShapedIngredients(recipe, out int width, out int height);
                if (ingredients is null) continue;

                bool assumeSymmetry = recipe.ReadBoolean("assumeSymetry", true);
                recipeMap.Add(recipeNetId, new CraftingRecipe(
                    identifier,
                    recipeNetId,
                    tag,
                    width,
                    height,
                    ingredients,
                    result,
                    resultCount,
                    resultMetadata,
                    assumeSymmetry
                ));
                shaped.Add(new ShapedRecipePayload {
                    RecipeId = identifier,
                    Width = width,
                    Height = height,
                    Ingredients = ingredients,
                    Results = [resultItem],
                    Uuid = uuid,
                    Tag = tag,
                    Priority = priority,
                    AssumeSymmetry = assumeSymmetry,
                    UnlockingRequirement = new RecipeUnlockingRequirement { UnlockingContext = 1 },
                    NetId = netId++
                });
                continue;
            }

            RecipeIngredient[]? shapelessIngredients = ReadShapelessIngredients(recipe);
            if (shapelessIngredients is null) continue;

            recipeMap.Add(recipeNetId, new CraftingRecipe(
                identifier,
                recipeNetId,
                tag,
                0,
                0,
                shapelessIngredients,
                result,
                resultCount,
                resultMetadata,
                false
            ));
            shapeless.Add(new ShapelessRecipePayload {
                RecipeId = identifier,
                Ingredients = shapelessIngredients,
                Results = [resultItem],
                Uuid = uuid,
                Tag = tag,
                Priority = priority,
                UnlockingRequirement = new RecipeUnlockingRequirement { UnlockingContext = 1 },
                NetId = netId++
            });
        }

        AddTippedArrowRecipes(recipeMap, shaped, ref netId);

        CraftingDataPacket packet = new() {
            ShapedRecipes = shaped.ToArray(),
            ShapelessRecipes = shapeless.ToArray(),
            ClearRecipes = true
        };
        brewing = new BrewingPalette(document.RootElement, packet);
        return packet;
    }

    static void AddTippedArrowRecipes(
        Dictionary<int, CraftingRecipe> recipeMap, List<ShapedRecipePayload> shaped, ref uint netId
    ) {
        if (ItemPalette.Find("minecraft:arrow") is not { } arrow ||
            ItemPalette.Find("minecraft:lingering_potion") is not { } lingering)
            return;

        RecipeIngredient plainArrow = new() {
            Descriptor = "name",
            DescriptorValue = arrow.Identifier,
            StackSize = 1
        };
        for (int metadata = 47; metadata < PotionPalette.Count; metadata++) {
            string identifier = $"weapon_arrow_recipe_{metadata}";
            int recipeNetId = checked((int)netId);
            uint resultMetadata = (uint)(metadata + 1);
            RecipeIngredient potion = new() {
                Descriptor = "name",
                DescriptorValue = lingering.Identifier,
                AuxValue = metadata,
                StackSize = 1
            };
            RecipeIngredient[] ingredients = [
                plainArrow, plainArrow, plainArrow,
                plainArrow, potion, plainArrow,
                plainArrow, plainArrow, plainArrow
            ];

            recipeMap.Add(recipeNetId, new CraftingRecipe(identifier, recipeNetId, "crafting_table",
                3, 3, ingredients, arrow, 8, resultMetadata, true));
            shaped.Add(new ShapedRecipePayload {
                RecipeId = identifier,
                Width = 3,
                Height = 3,
                Ingredients = ingredients,
                Results = [new NetworkItemInstanceDescriptor { Id = arrow.NetworkId, StackSize = 8, AuxValue = resultMetadata }],
                Uuid = CreateUuid(Guid.NewGuid()),
                Tag = "crafting_table",
                Priority = 50,
                AssumeSymmetry = true,
                UnlockingRequirement = new RecipeUnlockingRequirement { UnlockingContext = 1 },
                NetId = netId++
            });
        }
    }

    static RecipeIngredient[]? ReadShapedIngredients(JsonElement recipe, out int width, out int height) {
        width = 0;
        height = 0;
        if (!recipe.TryGetProperty("input", out JsonElement input) || input.ValueKind != JsonValueKind.Object ||
            !recipe.TryGetProperty("shape", out JsonElement shape) || shape.ValueKind != JsonValueKind.Array)
            return null;

        height = shape.GetArrayLength();
        if (height == 0) return null;

        string[] rows = new string[height];
        int rowIndex = 0;
        foreach (JsonElement row in shape.EnumerateArray()) {
            string symbols = row.GetString() ?? string.Empty;
            rows[rowIndex++] = symbols;
            width = Math.Max(width, symbols.Length);
        }

        Dictionary<char, RecipeIngredient> key = [];
        foreach (JsonProperty property in input.EnumerateObject()) {
            if (property.Name.Length == 1 && CreateIngredient(property.Value) is { } ingredient)
                key[property.Name[0]] = ingredient;
        }

        RecipeIngredient[] ingredients = new RecipeIngredient[height * width];
        int index = 0;
        foreach (string row in rows) {
            for (int column = 0; column < width; column++) {
                char symbol = column < row.Length ? row[column] : ' ';
                if (symbol == ' ') {
                    ingredients[index++] = new RecipeIngredient { StackSize = 1 };
                } else {
                    if (!key.TryGetValue(symbol, out RecipeIngredient? ingredient)) return null;
                    ingredients[index++] = ingredient;
                }
            }
        }

        return ingredients;
    }

    static RecipeIngredient[]? ReadShapelessIngredients(JsonElement recipe) {
        if (!recipe.TryGetProperty("input", out JsonElement input) || input.ValueKind != JsonValueKind.Array ||
            input.GetArrayLength() == 0)
            return null;

        RecipeIngredient[] ingredients = new RecipeIngredient[input.GetArrayLength()];
        int index = 0;
        foreach (JsonElement value in input.EnumerateArray()) {
            if (CreateIngredient(value) is not { } ingredient) return null;

            ingredients[index++] = ingredient;
        }

        return ingredients;
    }

    static RecipeIngredient? CreateIngredient(JsonElement value) {
        string item = value.ReadString("id");
        string tag = value.ReadString("itemTag");
        int count = Math.Clamp(value.ReadInt32("count", 1), 1, 64);
        if (tag.Length > 0)
            return new RecipeIngredient { Descriptor = "item_tag", DescriptorValue = tag, AuxValue = 0x7FFF, StackSize = count };
        ItemType? type = FindItem(item);
        return type is null
            ? null
            : new RecipeIngredient {
                Descriptor = "name",
                DescriptorValue = type.Identifier,
                AuxValue = value.ReadInt32("auxValue", 0x7FFF),
                StackSize = count
            };
    }

    static ItemType? FindItem(string identifier) {
        ItemType? type = ItemPalette.Find(identifier);
        return type ?? (identifier.Contains(':') ? null : ItemPalette.Find("minecraft:" + identifier));
    }

    static string ResolveTag(string block, string identifier) => block switch {
        "stonecutter" or "furnace" or "blast_furnace" or "smoker" or "campfire" or "smithing_table" => block,
        "deprecated" when identifier.StartsWith("minecraft:furnace_", StringComparison.Ordinal) => "furnace",
        _ => "crafting_table"
    };

    static Uuid CreateUuid(Guid value) {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes);
        return new Uuid {
            MostSignificantBits = BinaryPrimitives.ReadUInt64LittleEndian(bytes[..8]),
            LeastSignificantBits = BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..])
        };
    }
}
