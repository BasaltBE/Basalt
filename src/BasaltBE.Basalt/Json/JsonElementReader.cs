using System.Text.Json;

namespace BasaltBE.Basalt.Json;

internal static class JsonElementReader {
    internal static int ReadInt32(this JsonElement element, string property, int fallback) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int result) ? result : fallback;

    internal static string ReadString(this JsonElement element, string property, string fallback = "") =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    internal static bool ReadBoolean(this JsonElement element, string property, bool fallback) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;
}
