using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.UI.Scoreboards;

public sealed class Scoreboard {
    public readonly Player Player;
    public readonly ScoreboardType Type;
    public readonly string Title;

    private static long nextObjectiveId;
    private static long nextLineId;
    private readonly Lock sync = new();
    private readonly SetDisplayObjectivePacket display;
    private readonly Dictionary<long, Entry> entries = [];
    private readonly Dictionary<long, Entry> sentEntries = [];
    private long version;
    private long refreshVersion;
    private long sentVersion = -1;

    private string ObjectiveName => display.ObjectiveName;

    public Scoreboard(Player player, ScoreboardType type, string title = "") {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(title);
        string slot = type switch {
            ScoreboardType.Sidebar => "sidebar",
            ScoreboardType.BelowName => "belowname",
            ScoreboardType.List => "list",
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };

        Player = player;
        Type = type;
        Title = title;
        display = new SetDisplayObjectivePacket {
            DisplaySlotName = slot,
            ObjectiveName = FormattableString.Invariant($"bs{Interlocked.Increment(ref nextObjectiveId):x}"),
            ObjectiveDisplayName = title
        };
    }

    public void SetLine(int line, string text) {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(line);
        ArgumentNullException.ThrowIfNull(text);
        if (Type == ScoreboardType.BelowName)
            throw new InvalidOperationException("Use SetScore for the below-name slot.");

        lock (sync) {
            long key = -line;
            if (entries.TryGetValue(key, out Entry current) && current.Text == text) return;

            long id = current.Id == 0 ? -Interlocked.Increment(ref nextLineId) : current.Id;
            entries[key] = new Entry(id, line, text);
            version++;
        }
    }

    public bool RemoveLine(int line) {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(line);
        return Remove(-line);
    }

    public void SetScore(int score) => SetScore(Player, score);

    public void SetScore(Player player, int score) {
        ArgumentNullException.ThrowIfNull(player);
        lock (sync) {
            Entry entry = new(player.UniqueId, score, null);
            if (entries.TryGetValue(player.UniqueId, out Entry current) && current == entry) return;

            entries[player.UniqueId] = entry;
            version++;
        }
    }

    public bool RemoveScore() => RemoveScore(Player);

    public bool RemoveScore(Player player) {
        ArgumentNullException.ThrowIfNull(player);
        return Remove(player.UniqueId);
    }

    private bool Remove(long key) {
        lock (sync) {
            if (!entries.Remove(key)) return false;

            version++;
            return true;
        }
    }

    public void Refresh() {
        lock (sync) refreshVersion = ++version;
    }

    public void Clear() {
        lock (sync) {
            if (entries.Count == 0) return;

            entries.Clear();
            version++;
        }
    }

    internal void Update() {
        lock (sync) {
            if (sentVersion == version) return;
            if (sentVersion < 0) Player.SendPacket(display);

            List<ScorePacketEntry>? changes = null;
            foreach ((long key, Entry old) in sentEntries) {
                if (entries.TryGetValue(key, out Entry entry) && entry.Id == old.Id && entry.Text == old.Text)
                    continue;

                (changes ??= []).Add(new RemoveScoreEntry {
                    ScoreboardId = old.Id,
                    ObjectiveName = ObjectiveName
                });
            }

            bool refresh = sentVersion < refreshVersion;
            foreach ((long key, Entry entry) in entries) {
                if (!refresh && sentEntries.TryGetValue(key, out Entry old) && old == entry) continue;

                (changes ??= []).Add(entry.Text is { } text
                    ? new ChangeFakePlayerScoreEntry {
                        ScoreboardId = entry.Id,
                        ObjectiveName = ObjectiveName,
                        ScoreValue = entry.Score,
                        FakePlayerName = text
                    }
                    : new ChangePlayerScoreEntry {
                        ScoreboardId = entry.Id,
                        ObjectiveName = ObjectiveName,
                        ScoreValue = entry.Score,
                        PlayerUniqueId = key
                    });
            }

            if (changes is not null) Player.SendPacket(new SetScorePacket { Entries = changes.ToArray() });

            sentEntries.Clear();
            foreach ((long key, Entry entry) in entries) sentEntries.Add(key, entry);
            sentVersion = version;
        }
    }

    internal void Detach() {
        if (Player.Spawned && !Player.Disposed && sentVersion >= 0)
            Player.SendPacket(new RemoveObjectivePacket { ObjectiveName = ObjectiveName });

        sentEntries.Clear();
        sentVersion = -1;
    }

    private readonly record struct Entry(long Id, int Score, string? Text);
}
