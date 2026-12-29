namespace PhoneBox.Agent;

// Only the opaque id is sent to the panel. Opening a Windows thumbnail can involve the network.
internal sealed record DeckCover(string? Artist, string? Album, Func<CancellationToken, Task<byte[]?>> Read, int Revision = 0);

internal sealed class RemoteCovers
{
    internal const int MaxBytes = 8 * 1024 * 1024;
    private readonly Lock _gate = new();
    private long _started, _published;
    internal long BeginRead() => Interlocked.Increment(ref _started);
    private readonly SemaphoreSlim _slots = new(2);
    private sealed record Track(string Player, string Name, string Title, string? Artist, string? Album, int Revision);
    private Dictionary<Track, (Guid Id, DeckCover Cover)> _current = [];

    private static bool Allowed(AgentConfig config, string player) =>
        config.Widgets(enabledPagesOnly: true).Any(w => w.Type == "media-remote" && w.Bool("showArtwork") == true
            && (string.IsNullOrEmpty(w.Str("player")) || w.Str("player") == player));

    internal IReadOnlyList<DeckMedia> Publish(long sequence, IReadOnlyList<DeckMedia> players, AgentConfig config)
    {
        lock (_gate)
        {
            // A slower phone or Settings poll may reuse matching ids, but never publish over a newer poll.
            var publish = sequence > _published;
            if (publish) _published = sequence;
            if (!players.Any(p => p.Cover is not null))
            {
                if (publish) _current.Clear();
                return players;
            }
            var next = publish ? new Dictionary<Track, (Guid Id, DeckCover Cover)>() : null;
            var result = players.Select(p =>
            {
                if (p.Cover is not { } cover || !Allowed(config, p.Id)) return p;
                var track = new Track(p.Id, p.Name, p.Title, cover.Artist, cover.Album, cover.Revision);
                if (next is null)
                    return _current.TryGetValue(track, out var match) ? p with { ArtworkId = match.Id.ToString("N") } : p;
                if (!next.TryGetValue(track, out var entry))
                {
                    var id = _current.TryGetValue(track, out var previous) ? previous.Id : Guid.NewGuid();
                    next[track] = entry = (id, cover);
                }
                return p with { ArtworkId = entry.Id.ToString("N") };
            }).ToArray();
            if (next is not null) _current = next;
            return result;
        }
    }

    private DeckCover? Find(Guid id, AgentConfig config)
    {
        lock (_gate)
            foreach (var (track, entry) in _current)
                if (entry.Id == id && Allowed(config, track.Player)) return entry.Cover;
        return null;
    }

    internal async Task<AlbumArt?> Read(Guid id, Func<AgentConfig> config, CancellationToken ct)
    {
        if (!await _slots.WaitAsync(0, ct)) return null;
        try
        {
            if (Find(id, config()) is not { } cover) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var bytes = await cover.Read(timeout.Token);
            if (bytes is not { Length: > 0 and <= MaxBytes } || RadioLogoCache.DetectRasterMime(bytes) is not { } mime)
                return null;
            return Find(id, config()) is null ? null : new AlbumArt(bytes, mime);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return null; } // The player may have closed or its thumbnail provider may be offline.
        finally { _slots.Release(); }
    }
}

public sealed partial class ControlDeck
{
    private readonly RemoteCovers _covers = new();
    internal Task<AlbumArt?> RemoteCover(Guid id, CancellationToken ct) => _covers.Read(id, () => _config.Get(), ct);
}
