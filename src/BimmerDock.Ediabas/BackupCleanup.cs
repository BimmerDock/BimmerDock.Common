using System.Globalization;
using System.Text.RegularExpressions;

namespace BimmerDock.Ediabas;

/// <summary>
/// Keeps a backup folder from growing forever: removes backups older than a given age, but always keeps the newest few
/// of every file (so the last states before a change are there however long ago it was).
/// </summary>
/// <remarks>
/// Only touches files named like the backups of this library: <c>EDIABAS_20261209_101523.INI</c> (<see cref="IniFile"/>)
/// or <c>backup_20261209_101523.json</c> (<see cref="EdiabasEnvironment.SwitchTo"/>). Anything else in the folder stays.
/// </remarks>
public static partial class BackupCleanup
{
    /// <summary>The default age: older backups are removed (apart from the newest of each file).</summary>
    public static readonly TimeSpan DefaultMaxAge = TimeSpan.FromDays(30);

    /// <summary>The default number of backups always kept per file.</summary>
    public const int DefaultKeepNewest = 5;

    [GeneratedRegex(@"^(?<name>.+)_(?<stamp>\d{8}_\d{6})(?<ext>\.[^.]+)?$")]
    private static partial Regex BackupName();

    /// <summary>Removes the old backups; returns how many. Never throws for files that cannot be removed.</summary>
    public static int Prune(string directory, TimeSpan maxAge, int keepNewest = DefaultKeepNewest, DateTime? now = null)
    {
        if (!Directory.Exists(directory))
            return 0;
        var limit = (now ?? DateTime.Now) - maxAge;
        int removed = 0;

        var backups = new DirectoryInfo(directory).EnumerateFiles()
            .Select(file => (file, match: BackupName().Match(file.Name)))
            .Where(x => x.match.Success)
            .Select(x => (x.file, group: (x.match.Groups["name"].Value + x.match.Groups["ext"].Value).ToUpperInvariant(),
                time: DateTime.TryParseExact(x.match.Groups["stamp"].Value, "yyyyMMdd_HHmmss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var t) ? t : (DateTime?)null))
            .Where(x => x.time != null);

        foreach (var group in backups.GroupBy(x => x.group))
        {
            foreach (var old in group.OrderByDescending(x => x.time).Skip(keepNewest).Where(x => x.time < limit))
            {
                try
                {
                    old.file.Delete();
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        return removed;
    }
}
