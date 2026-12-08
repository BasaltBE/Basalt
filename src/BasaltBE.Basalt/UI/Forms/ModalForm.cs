using System.Text.Json;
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

    public override string Serialize() => JsonSerializer.Serialize(new {
        type = "modal",
        title = Title,
        content = Content,
        button1,
        button2
    });

    internal override void HandleResponse(Player player, JsonElement response) {
        if (response.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException("Modal form response is invalid.");

        if (response.GetBoolean()) accepted?.Invoke(player);
        else rejected?.Invoke(player);
    }
}
