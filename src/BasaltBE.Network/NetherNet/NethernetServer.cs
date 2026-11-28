using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using BasaltBE.Network.Types;

namespace BasaltBE.Network.NetherNet;

internal sealed unsafe class NethernetServer : IDisposable {
    internal delegate void ReceiveData(ulong remoteId, ulong connectionId, Channel channel, ReadOnlySpan<byte> data);

    [ThreadStatic]
    private static NethernetServer? callbackOwner;

    private readonly Bindings.ServerHandle handle;
    private readonly GCHandle selfHandle;
    private readonly Lock lifecycle = new();
    private ReceiveData? dataCallback;
    private Action<Exception>? dataError;
    private Action<ulong, ulong, PeerEvent>? stateCallback;
    private Action<Exception>? stateError;
    private Thread? listener;
    private int disposed;

    internal NethernetServer(ulong networkId, ServerAdvertisement ad, Options options, string? identityKeyPath) {
        Advertisement advertisement = new() {
            Name = ad.Name,
            Protocol = ad.Protocol,
            Version = ad.Version,
            Level = ad.Level,
            Players = ad.Players,
            MaxPlayers = ad.MaxPlayers,
            GameType = ad.GameType,
            EditorWorld = Convert.ToByte(ad.EditorWorld),
            Hardcore = Convert.ToByte(ad.Hardcore),
            AcceptsOnlineAuth = Convert.ToByte(ad.AcceptsOnlineAuth),
            AcceptsSelfSignedAuth = Convert.ToByte(ad.AcceptsSelfSignedAuth),
            Nonce = ad.Nonce,
            ConnectionType = ad.ConnectionType
        };
        Check(Bindings.Create(networkId, in advertisement, in options, identityKeyPath, out nint value), "create server");
        handle = new Bindings.ServerHandle(value);
        selfHandle = GCHandle.Alloc(this);
    }

    internal void SetDataCallback(ReceiveData callback, Action<Exception> onError) {
        lock (lifecycle) {
            CheckRegistration();
            dataCallback = callback;
            dataError = onError;
            Check(Bindings.SetDataCallback(handle, &OnData, GCHandle.ToIntPtr(selfHandle)), "register data callback");
        }
    }

    internal void SetStateCallback(Action<ulong, ulong, PeerEvent> callback, Action<Exception> onError) {
        lock (lifecycle) {
            CheckRegistration();
            stateCallback = callback;
            stateError = onError;
            Check(Bindings.SetStateCallback(handle, &OnState, GCHandle.ToIntPtr(selfHandle)), "register state callback");
        }
    }

    internal void Start(Action<Exception> onError) {
        lock (lifecycle) {
            CheckRegistration();
            Thread thread = new(() => {
                try {
                    Check(Bindings.Listen(handle), "listen");
                } catch (Exception error) {
                    if (Volatile.Read(ref disposed) == 0) Report(onError, error);
                }
            }) { IsBackground = true, Name = "NetherNet Listen" };
            thread.Start();
            listener = thread;
        }
    }

    internal Status Send(ulong remoteId, ulong connectionId, Channel channel, ReadOnlySpan<byte> data) {
        if (Volatile.Read(ref disposed) != 0) return Status.Failed;

        try {
            fixed (byte* ptr = data)
                return Bindings.Send(handle, remoteId, connectionId, channel, ptr, (nuint)data.Length);
        } catch (ObjectDisposedException) {
            return Status.Failed;
        }
    }

    internal Status SendBatch(ulong remoteId, ulong connectionId, Channel channel, ReadOnlySpan<Bindings.Slice> slices, out int sent) {
        sent = 0;
        if (Volatile.Read(ref disposed) != 0) return Status.Failed;
        if (slices.IsEmpty) return Status.Ok;

        try {
            fixed (Bindings.Slice* ptr = slices) {
                Status status = Bindings.SendBatch(handle, remoteId, connectionId, channel, ptr, (nuint)slices.Length, out nuint count);
                sent = checked((int)count);
                return status;
            }
        } catch (ObjectDisposedException) {
            return Status.Failed;
        }
    }

    internal void Disconnect(ulong remoteId, ulong connectionId) {
        if (Volatile.Read(ref disposed) != 0) return;

        try {
            _ = Bindings.Disconnect(handle, remoteId, connectionId);
        } catch (ObjectDisposedException) { }
    }

    public void Dispose() {
        if (callbackOwner == this || Thread.CurrentThread == listener)
            throw new InvalidOperationException("Dispose NetherNet outside its listener and callbacks.");

        Thread? thread;
        lock (lifecycle) {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            thread = listener;
        }

        if (thread is not null) {
            Bindings.Stop(handle);
            thread.Join();
        }

        handle.Dispose();
        if (selfHandle.IsAllocated) selfHandle.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnData(ulong remoteId, ulong connectionId, Channel channel, byte* data, nuint length, nint context) {
        if (context == 0) return;
        NethernetServer server = (NethernetServer)GCHandle.FromIntPtr(context).Target!;
        ReceiveData? callback = server.dataCallback;
        if (callback is null) return;

        NethernetServer? previous = callbackOwner;
        callbackOwner = server;
        try {
            callback(remoteId, connectionId, channel, new ReadOnlySpan<byte>(data, checked((int)length)));
        } catch (Exception error) {
            Report(server.dataError, error);
        } finally {
            callbackOwner = previous;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnState(ulong remoteId, ulong connectionId, PeerEvent peerEvent, nint context) {
        if (context == 0) return;
        NethernetServer server = (NethernetServer)GCHandle.FromIntPtr(context).Target!;
        Action<ulong, ulong, PeerEvent>? callback = server.stateCallback;
        if (callback is null) return;

        NethernetServer? previous = callbackOwner;
        callbackOwner = server;
        try {
            callback(remoteId, connectionId, peerEvent);
        } catch (Exception error) {
            Report(server.stateError, error);
        } finally {
            callbackOwner = previous;
        }
    }

    private void CheckRegistration() {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        if (listener is not null) throw new InvalidOperationException("NetherNet has already started.");
    }

    private static void Check(Status status, string operation) {
        if (status != Status.Ok)
            throw new InvalidOperationException($"Perseus could not {operation}: {status}.");
    }

    private static void Report(Action<Exception>? onError, Exception error) {
        if (onError is null) return;
        try {
            onError(error);
        } catch { }
    }
}
