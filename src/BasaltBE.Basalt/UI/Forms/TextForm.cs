using System.Text.Json;
using BasaltBE.Basalt.Entities;

namespace BasaltBE.Basalt.UI.Forms;

public sealed class TextForm(string title, string label, string placeholder = "", string defaultValue = "") : Form(title) {
    Action<Player, string>? submitted;

    public TextForm OnSubmit(Action<string> callback) {
        ArgumentNullException.ThrowIfNull(callback);
        submitted = (_, value) => callback(value);
        return this;
    }

    public TextForm OnSubmit(Action<Player, string> callback) {
        submitted = callback ?? throw new ArgumentNullException(nameof(callback));
        return this;
    }

    public override string Serialize() => JsonSerializer.Serialize(new {
        type = "custom_form",
        title = Title,
        content = new[] { new { type = "input", text = label, placeholder, @default = defaultValue } }
    });

    internal override void HandleResponse(Player player, JsonElement response) {
        if (response.ValueKind != JsonValueKind.Array || response.GetArrayLength() != 1 ||
            response[0].ValueKind != JsonValueKind.String || response[0].GetString() is not { Length: <= 4096 } value)
            throw new InvalidDataException("Text form response is invalid.");
        submitted?.Invoke(player, value);
    }
}
