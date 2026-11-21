using System.Text.Json;
using System.Text.Json.Serialization;
using BasaltBE.Basalt.Entities;

namespace BasaltBE.Basalt.UI.Forms;

public sealed class SimpleForm(string title, string content = "") : Form(title) {
    readonly List<(string Text, Action<Player> Callback)> buttons = [];
    Action<Player, int>? submitted;
    public string Content = content;

    public SimpleForm AddButton(string text, Action callback) {
        ArgumentNullException.ThrowIfNull(callback);
        return AddButton(text, _ => callback());
    }

    public SimpleForm AddButton(string text, Action<Player> callback) {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(callback);
        buttons.Add((text, callback));
        return this;
    }

    public SimpleForm OnSubmit(Action<Player, int> callback) {
        submitted = callback ?? throw new ArgumentNullException(nameof(callback));
        return this;
    }

    public override string Serialize() => JsonSerializer.Serialize(new SimpleFormData {
        Type = "form",
        Title = Title,
        Content = Content,
        Buttons = [.. buttons.Select(button => new SimpleFormButton { Text = button.Text })]
    });

    internal override void HandleResponse(Player player, JsonElement response) {
        if (response.ValueKind != JsonValueKind.Number || !response.TryGetInt32(out int index) ||
            index < 0 || index >= buttons.Count)
            throw new InvalidDataException("Simple form response is invalid.");
        buttons[index].Callback(player);
        submitted?.Invoke(player, index);
    }

    sealed class SimpleFormData {
        [JsonPropertyName("type")] public string Type = string.Empty;
        [JsonPropertyName("title")] public string Title = string.Empty;
        [JsonPropertyName("content")] public string Content = string.Empty;
        [JsonPropertyName("buttons")] public SimpleFormButton[] Buttons = [];
    }

    sealed class SimpleFormButton {
        [JsonPropertyName("text")] public string Text = string.Empty;
    }
}
