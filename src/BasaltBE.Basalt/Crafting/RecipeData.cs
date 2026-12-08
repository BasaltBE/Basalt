using System.Reflection;
using System.Text.Json;

namespace BasaltBE.Basalt.Crafting;

internal static class RecipeData {
    internal static JsonDocument Load() {
        Assembly assembly = Assembly.Load("BasaltBE.Data");
        using Stream stream = assembly.GetManifestResourceStream("BasaltBE.Data.Data.recipes.json")
            ?? throw new InvalidOperationException("Recipe data file 'recipes.json' is missing.");
        return JsonDocument.Parse(stream);
    }
}
