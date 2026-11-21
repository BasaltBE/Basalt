using System.Text.Json;
using System.Text.Json.Serialization;
using BasaltBE.Basalt.Entities;

namespace BasaltBE.Basalt.UI.Forms;

public sealed class ModalForm(string title, string content) : Form(title) {
    string button1 = "Yes";
    string button2 = "No";
    Action<Player>? accepted;
    Action<Player>? rejected;

    public string Content = content;

    public ModalForm AddButton1(string text, Action callback) {
        ArgumentNullException.ThrowIfNull(callback);
        return AddButton1(text, _ => callback());
    }

    public ModalForm AddButton1(string text, Action<Player> callback) {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        button1 = text;
        accepted = callback ?? throw new ArgumentNullException(nameof(callback));
        return this;
    }

    public ModalForm AddButton2(string text, Action callback) {
        ArgumentNullException.ThrowIfNull(callback);
        return AddButton2(text, _ => callback());
    }

    public ModalForm AddButton2(string text, Action<Player> callback) {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        button2 = text;
        rejected = callback ?? throw new ArgumentNullException(nameof(callback));
        return this;
    }

    public override string Serialize() => JsonSerializer.Serialize(new ModalFormData {
        Type = "modal",
        Title = Title,
        Content = Content,
        Button1 = button1,
        Button2 = button2
    });

    internal override void HandleResponse(Player player, JsonElement response) {
        if (response.ValueKind != JsonValueKind.Number || !response.TryGetInt32(out int button) || button is < 0 or > 1)
            throw new InvalidDataException("Modal form response is invalid.");
        if (button == 0) accepted?.Invoke(player);
        else rejected?.Invoke(player);
    }

    sealed class ModalFormData {
        [JsonPropertyName("type")] public string Type = string.Empty;
        [JsonPropertyName("title")] public string Title = string.Empty;
        [JsonPropertyName("content")] public string Content = string.Empty;
        [JsonPropertyName("button1")] public string Button1 = string.Empty;
        [JsonPropertyName("button2")] public string Button2 = string.Empty;
    }
}
