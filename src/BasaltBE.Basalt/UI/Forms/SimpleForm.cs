using System.Text.Json;
using BasaltBE.Basalt.Entities;

namespace BasaltBE.Basalt.UI.Forms;

public sealed class SimpleForm(string title, string content = "") : Form(title) {
    readonly List<(string Text, string? Image, Action<Player> Callback)> buttons = [];
    Action<Player, int>? submitted;
    public string Content = content;

    public SimpleForm AddButton(string text, Action callback) {
        ArgumentNullException.ThrowIfNull(callback);
        return AddButton(text, _ => callback());
    }

    public SimpleForm AddButton(string text, Action<Player> callback) {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(callback);
        buttons.Add((text, null, callback));
        return this;
    }

    public SimpleForm AddButton(string text, string image, Action callback) {
        ArgumentNullException.ThrowIfNull(callback);
        return AddButton(text, image, _ => callback());
    }

    public SimpleForm AddButton(string text, string image, Action<Player> callback) {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(image);
        ArgumentNullException.ThrowIfNull(callback);
        buttons.Add((text, image, callback));
        return this;
    }

    public SimpleForm OnSubmit(Action<Player, int> callback) {
        submitted = callback ?? throw new ArgumentNullException(nameof(callback));
        return this;
    }

    public override string Serialize() => JsonSerializer.Serialize(new {
        type = "form",
        title = Title,
        content = Content,
        buttons = buttons.Select(button => {
            Dictionary<string, object> data = new() { ["text"] = button.Text };
            if (button.Image is { } image) data["image"] = new { type = "path", data = image };
            return data;
        }).ToArray()
    });

    internal override void HandleResponse(Player player, JsonElement response) {
        if (response.ValueKind != JsonValueKind.Number || !response.TryGetInt32(out int index) ||
            index < 0 || index >= buttons.Count)
            throw new InvalidDataException("Simple form response is invalid.");
        buttons[index].Callback(player);
        submitted?.Invoke(player, index);
    }
}
