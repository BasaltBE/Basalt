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
    private const string Store = "minecraft";
    private const uint PropertyVersion = 1;
    private DataDrivenForm? dataDriven;
    private uint dataDrivenId;
    private string dataDrivenProperty = string.Empty;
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
            string property = FormattableString.Invariant($"custom_form_data_{id}");
            player.SendPacket([
                new ClientboundDataStorePacket {
                    Updates = [new DataStoreChange {
                        Store = Store, Property = property, PropertyVersion = PropertyVersion, Value = form.Snapshot()
                    }]
                },
                new ClientboundDataDrivenUIShowScreenPacket {
                    ScreenId = "minecraft:custom_form", FormId = id, DataInstanceId = id
                }
            ]);
            dataDrivenId = id;
            dataDrivenProperty = property;
            dataDriven = form;
            return id;
        } catch {
            form.Detach();
            throw;
        }
    }

    internal void CheckOwnership() => player.World.CheckOwnership();

    internal bool Close(DataDrivenForm form) {
        CheckOwnership();
        if (dataDriven != form) return false;
        if (!player.Disposed && player.Spawned)
            player.SendPacket(new ClientboundDataDrivenUICloseScreenPacket { FormId = dataDrivenId });

        form.Detach();
        dataDriven = null;
        pathVersions.Clear();
        return true;
    }

    internal void Handle(DataStoreUpdate update) {
        CheckOwnership();
        if (dataDriven is not { } form || player.Disposed || !player.Spawned ||
            update.Store != Store || update.Property != dataDrivenProperty || update.PropertyVersion != PropertyVersion)
            return;

        try {
            form.Receive(player, update, this);
        } catch (Exception error) {
            Logger.Scoped("Forms").Error($"Data driven form update failed for {player.Username}: {error}");
        }
    }

    internal bool Accept(DataStoreUpdate update) {
        uint version = pathVersions.GetValueOrDefault(update.Path);
        if (version >= uint.MaxValue - 1 || update.PathVersion != version + 1) return false;

        pathVersions[update.Path] = update.PathVersion;
        return true;
    }

    internal void Update(string path, object value) {
        if (dataDriven is null || player.Disposed || !player.Spawned) return;
        uint version = pathVersions.GetValueOrDefault(path);
        if (version >= uint.MaxValue - 1) return;

        player.SendPacket(new ClientboundDataStorePacket {
            Updates = [new DataStoreUpdate {
                Store = Store,
                Property = dataDrivenProperty,
                Path = path,
                Value = value is long number ? (double)number : value,
                PropertyVersion = PropertyVersion,
                PathVersion = version + 1
            }]
        });
        pathVersions[path] = version + 1;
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
        dataDriven?.Detach();
        dataDriven = null;
        pathVersions.Clear();
    }
}
