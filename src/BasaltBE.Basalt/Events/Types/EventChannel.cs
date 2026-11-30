using System.Reflection;
using BasaltBE.Basalt.Warmup;

namespace BasaltBE.Basalt.Events.Types;

internal interface IEventChannel {
    void Warmup();
}

internal sealed class EventChannel<TEvent> : IEventChannel where TEvent : Event {
    private readonly Lock sync = new();
    private EventSubscription<TEvent>[] subscribers = [];

    internal bool Subscribed => Volatile.Read(ref subscribers).Length != 0;

    internal IDisposable Subscribe(Action<TEvent> handler) {
        EventSubscription<TEvent> subscription = new(this, handler);
        lock (sync) Volatile.Write(ref subscribers, [.. subscribers, subscription]);

        return subscription;
    }

    internal void Remove(EventSubscription<TEvent> subscription) {
        lock (sync) {
            int index = Array.IndexOf(subscribers, subscription);
            if (index < 0) return;
            if (subscribers.Length == 1) {
                Volatile.Write(ref subscribers, []);
                return;
            }

            EventSubscription<TEvent>[] reduced = new EventSubscription<TEvent>[subscribers.Length - 1];
            subscribers.AsSpan(0, index).CopyTo(reduced);
            subscribers.AsSpan(index + 1).CopyTo(reduced.AsSpan(index));
            Volatile.Write(ref subscribers, reduced);
        }
    }

    internal void Emit(TEvent value) {
        foreach (EventSubscription<TEvent> subscriber in Volatile.Read(ref subscribers)) subscriber.Handler(value);
    }

    public void Warmup() {
        if (typeof(EventChannel<TEvent>).GetMethod(nameof(Emit), BindingFlags.Instance | BindingFlags.NonPublic) is { } emit) {
            WarmupLoader.PrepareMethod(emit, typeof(TEvent).TypeHandle);
        }
        foreach (EventSubscription<TEvent> subscriber in Volatile.Read(ref subscribers)) {
            WarmupLoader.PrepareDelegate(subscriber.Handler);
        }
    }
}
