using System.Text.Json;
using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.UI.Forms;

public abstract class Form(string title) {
    readonly List<Action<Player>> closeCallbacks = [];

    public string Title = string.IsNullOrWhiteSpace(title) ? throw new ArgumentException("Form title is required.", nameof(title)) : title;

    public Form OnClose(Action callback) {
        ArgumentNullException.ThrowIfNull(callback);
        closeCallbacks.Add(_ => callback());
        return this;
    }

    public Form OnClose(Action<Player> callback) {
        ArgumentNullException.ThrowIfNull(callback);
        closeCallbacks.Add(callback);
        return this;
    }

    public abstract string Serialize();

    internal abstract void HandleResponse(Player player, JsonElement response);

    internal virtual void HandleClose(Player player, ModalFormCancelReason? reason) {
        foreach (Action<Player> callback in closeCallbacks) callback(player);
    }
}
