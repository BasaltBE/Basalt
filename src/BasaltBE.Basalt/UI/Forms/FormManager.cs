using System.Text.Json;
using BasaltBE.Basalt.Entities;
using BasaltBE.Logging;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.UI.Forms;

internal sealed class FormManager(Player player) {
    const int MaximumPendingForms = 32;
    readonly Dictionary<uint, Form> pending = [];
    uint nextFormId;

    internal uint Show(Form form) {
        ArgumentNullException.ThrowIfNull(form);
        player.World.CheckOwnership();
        if (player.Disposed || !player.Spawned) throw new InvalidOperationException("Forms can only be shown to a spawned player.");
        if (pending.Count >= MaximumPendingForms) throw new InvalidOperationException("The player has too many open forms.");

        uint formId = nextFormId;
        while (pending.ContainsKey(formId)) formId = unchecked(formId + 1);
        nextFormId = unchecked(formId + 1);
        string data = form.Serialize();
        pending.Add(formId, form);
        try {
            player.SendPacket(new ModalFormRequestPacket { FormId = formId, FormData = data });
        } catch {
            pending.Remove(formId);
            throw;
        }
        return formId;
    }

    internal void Handle(ModalFormResponsePacket packet) {
        player.World.CheckOwnership();
        if (!pending.Remove(packet.FormId, out Form? form) || player.Disposed || !player.Spawned) return;

        try {
            if (packet.CancelReason is not null || packet.ResponseData is null) {
                form.HandleClose(player, packet.CancelReason);
                return;
            }

            using JsonDocument document = JsonDocument.Parse(packet.ResponseData, new JsonDocumentOptions { MaxDepth = 32 });
            if (document.RootElement.ValueKind == JsonValueKind.Null) form.HandleClose(player, null);
            else form.HandleResponse(player, document.RootElement);
        } catch (Exception error) {
            Logger.Scoped("Forms").Error($"Form response failed for {player.Username}: {error}");
        }
    }

    internal void Clear() => pending.Clear();
}
