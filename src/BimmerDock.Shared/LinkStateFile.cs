using System.Diagnostics;
using System.Text.Json;

namespace BimmerDock.Shared;

/// <summary>Reading and writing <c>link-state.json</c>.</summary>
public static class LinkStateFile
{
    public const string FileName = "link-state.json";

    /// <summary>A running Link writes at least this often, even when nothing changed.</summary>
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(30);

    /// <summary>The full path (the shared folder is created when written).</summary>
    public static string Path => System.IO.Path.Combine(SharedFolder.Path, FileName);

    /// <summary>
    /// Writes the state atomically: readers see the old file or the new one, never half of it. Returns false when the
    /// file could not be written (no rights, disk full); the Link keeps working without it.
    /// </summary>
    public static bool Write(LinkState state)
    {
        string path = SharedFolder.File(FileName);
        string temp = path + "." + Environment.ProcessId + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(state, LinkState.Json));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
            }
            return false;
        }
    }

    /// <summary>The last state the Link wrote, or null (no Link on this PC yet, damaged or unreadable file).</summary>
    public static LinkState? Read()
    {
        // A writer replaces the file in one step; a reader that comes at that moment tries once more
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (!File.Exists(Path))
                    return null;
                using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return JsonSerializer.Deserialize<LinkState>(stream, LinkState.Json);
            }
            catch (IOException)
            {
                Thread.Sleep(30);
            }
            catch (Exception ex) when (ex is JsonException or UnauthorizedAccessException)
            {
                return null;
            }
        }
        return null;
    }

    /// <summary>
    /// The Link that wrote the state still runs: it said so, its process exists, and it wrote within two heartbeats
    /// (a Link that crashed or hangs stops writing).
    /// </summary>
    public static bool IsLive(LinkState state, DateTimeOffset now) =>
        state.Running
        && now - state.Updated < Heartbeat * 2 + TimeSpan.FromSeconds(5)
        && ProcessExists(state.ProcessId);

    static bool ProcessExists(int id)
    {
        if (id <= 0)
            return false;
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
