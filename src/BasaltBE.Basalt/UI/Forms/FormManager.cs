using System.Text.Json;
using BasaltBE.Basalt.Entities;
using BasaltBE.Logging;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.UI.Forms;

internal sealed class FormManager(Player player) {
    const int MaximumPendingForms = 32;
    readonly Dictionary<uint, Form> pending = [];
    uint nextFormId;
    private DataDrivenForm? dataDriven;
    private uint dataDrivenId;
    private string dataDrivenPrefix = string.Empty;
    private readonly List<string> variableNames = [];
    private readonly Dictionary<string, uint> pathVersions = new(StringComparer.Ordinal);

    internal uint Show(Form form) {
        ArgumentNullException.ThrowIfNull(form);
        player.World.CheckOwnership();
        if (player.Disposed || !player.Spawned) throw new InvalidOperationException("Forms can only be shown to a spawned player.");
        if (pending.Count >= MaximumPendingForms) throw new InvalidOperationException("The player has too many open forms.");

        uint formId = AllocateId();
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

    internal uint Show(DataDrivenForm form) {
        ArgumentNullException.ThrowIfNull(form);
        CheckOwnership();
        if (player.Disposed || !player.Spawned) throw new InvalidOperationException("Forms can only be shown to a spawned player.");
        if (ReferenceEquals(dataDriven, form)) return dataDrivenId;

        form.Attach(this);
        try {
            if (dataDriven is { } previous) Close(previous);

            uint id = AllocateId();
            dataDrivenPrefix = FormattableString.Invariant($"minecraft:custom_form_data_{id}");
            List<DataStoreEntry> changes = [];
            AddValues(form.Snapshot(), dataDrivenPrefix, changes);
            foreach (DataStoreEntry[] batch in changes.Chunk(500))
                player.SendPacket(new ClientboundDataStorePacket { Updates = batch });

            player.SendPacket(new ClientboundDataDrivenUIShowScreenPacket {
                ScreenId = "minecraft:custom_form", FormId = id, DataInstanceId = id
            });
            dataDrivenId = id;
            dataDriven = form;
            return id;
        } catch {
            form.Detach();
            variableNames.Clear();
            throw;
        }
    }

    internal void CheckOwnership() => player.World.CheckOwnership();

    internal bool Close(DataDrivenForm form) {
        CheckOwnership();
        if (dataDriven != form) return false;
        if (!player.Disposed && player.Spawned) {
            player.SendPacket(new ClientboundDataDrivenUICloseScreenPacket { FormId = dataDrivenId });
            foreach (string[] batch in variableNames.Chunk(500)) {
                player.SendPacket(new ClientboundDataStorePacket {
                    Updates = Array.ConvertAll(batch, static name => (DataStoreEntry)new DataStoreRemoval { VariableName = name })
                });
            }
        }

        variableNames.Clear();
        form.Detach();
        dataDriven = null;
        pathVersions.Clear();
        return true;
    }

    internal void Handle(DataStoreUpdate update) {
        CheckOwnership();
        if (dataDriven is not { } form || player.Disposed || !player.Spawned ||
            !update.VariableName.StartsWith(dataDrivenPrefix + ".", StringComparison.Ordinal))
            return;

        try {
            form.Receive(player, update.VariableName[(dataDrivenPrefix.Length + 1)..], update, this);
        } catch (Exception error) {
            Logger.Scoped("Forms").Error($"Data driven form update failed for {player.Username}: {error}");
        }
    }

    internal bool Accept(string path, DataStoreUpdate update) {
        uint version = pathVersions.GetValueOrDefault(path);
        if (version >= uint.MaxValue - 1 || update.UpdateCount != version + 1) return false;

        pathVersions[path] = update.UpdateCount;
        return true;
    }

    internal void Update(string path, object value) {
        if (dataDriven is null || player.Disposed || !player.Spawned) return;
        uint version = pathVersions.GetValueOrDefault(path);
        if (version >= uint.MaxValue - 1) return;

        player.SendPacket(new ClientboundDataStorePacket {
            Updates = [new DataStoreUpdate {
                VariableName = $"{dataDrivenPrefix}.{path}",
                Value = new DataStoreValue(value is long number ? (double)number : value),
                UpdateCount = version + 1
            }]
        });
        pathVersions[path] = version + 1;
    }

    private void AddValues(Dictionary<string, object?> values, string prefix, List<DataStoreEntry> changes) {
        foreach ((string key, object? value) in values) {
            string name = int.TryParse(key, out _) ? $"{prefix}[{key}]" : $"{prefix}.{key}";
            if (value is Dictionary<string, object?> children) {
                AddValues(children, name, changes);
            } else if (value is not null) {
                variableNames.Add(name);
                changes.Add(new DataStoreChange {
                    VariableName = name,
                    Value = new DataStoreValue(value is long number ? (double)number : value)
                });
            }
        }
    }

    private uint AllocateId() {
        uint id = nextFormId;
        while (id == 0 || pending.ContainsKey(id) || (dataDriven is not null && dataDrivenId == id))
            id = unchecked(id + 1);

        nextFormId = unchecked(id + 1);
        return id;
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

    internal void Clear() {
        pending.Clear();
        variableNames.Clear();
        dataDriven?.Detach();
        dataDriven = null;
        pathVersions.Clear();
    }
}
