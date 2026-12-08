namespace BimmerDock.Shared;

/// <summary>
/// Raises <see cref="Changed"/> with the new state when the Link writes it, and every <see cref="LinkStateFile.Heartbeat"/>
/// (so a reader notices a Link that stopped). The event comes on a thread-pool thread.
/// </summary>
public sealed class LinkStateWatcher : IDisposable
{
    FileSystemWatcher? watcher;
    readonly Timer timer;
    readonly Lock gate = new();
    bool disposed;

    public LinkStateWatcher()
    {
        // Also the debounce: several file events of one write end in one read
        timer = new Timer(_ => Raise(), null, TimeSpan.Zero, LinkStateFile.Heartbeat);
    }

    /// <summary>
    /// Watches the folder once it exists: on a PC where the Link was never started it does not exist yet, and the
    /// heartbeat timer looks again.
    /// </summary>
    void EnsureWatcher()
    {
        lock (gate)
        {
            if (watcher != null || disposed || !Directory.Exists(SharedFolder.Path))
                return;
            try
            {
                var created = new FileSystemWatcher(SharedFolder.Path, LinkStateFile.FileName)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                };
                created.Changed += (_, _) => Poke();
                created.Created += (_, _) => Poke();
                created.Renamed += (_, _) => Poke();
                created.EnableRaisingEvents = true;
                watcher = created;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                // Only the heartbeat then
            }
        }
    }

    /// <summary>The new state, or null when there is none (yet).</summary>
    public event Action<LinkState?>? Changed;

    void Poke()
    {
        lock (gate)
        {
            if (!disposed)
                timer.Change(TimeSpan.FromMilliseconds(150), LinkStateFile.Heartbeat);
        }
    }

    void Raise()
    {
        lock (gate)
        {
            if (disposed)
                return;
        }
        EnsureWatcher();
        Changed?.Invoke(LinkStateFile.Read());
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
        }
        watcher?.Dispose();
        timer.Dispose();
    }
}
