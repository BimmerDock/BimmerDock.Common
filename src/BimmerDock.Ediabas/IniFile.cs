using System.Text;
using System.Text.RegularExpressions;

namespace BimmerDock.Ediabas;

/// <summary>
/// Minimal, byte-exact INI editing: reads or replaces the value of one existing "key = value" line inside one section.
/// Nothing else in the file is touched, and no lines are ever added or removed.
/// </summary>
/// <remarks>
/// Several BimmerDock apps may write the same file. A write holds the file open exclusively from reading to writing, so
/// two writers (two apps, or an app and EDIABAS reading the file) take turns instead of overwriting each other.
/// </remarks>
public static class IniFile
{
    // Latin1 round-trips every byte, so the rest of the file (accents, tabs, line endings) stays untouched.
    static readonly Encoding FileEncoding = Encoding.Latin1;

    /// <summary>How long a write waits for a file another program holds open.</summary>
    public static TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Where the backup copies go. Every app may point it to its own folder; by default the folder shared by the
    /// BimmerDock apps (<c>C:\ProgramData\BimmerDock\Backups</c>).
    /// </summary>
    public static string BackupDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BimmerDock", "Backups");

    /// <summary>The trimmed value, or null if the file, the section or the key does not exist.</summary>
    public static string? Read(string path, string section, string key)
    {
        if (!File.Exists(path))
            return null;
        var match = FindValue(Load(path), section, key);
        return match?.Value.Trim();
    }

    /// <summary>Replaces the value of an existing key. Saves a backup copy of the file first.</summary>
    /// <exception cref="IniKeyMissingException">The section or the key is not in the file.</exception>
    public static void Write(string path, string section, string key, string value)
    {
        using var stream = OpenExclusive(path);
        var original = new byte[stream.Length];
        stream.ReadExactly(original);
        var text = FileEncoding.GetString(original);
        var group = FindValue(text, section, key) ?? throw new IniKeyMissingException(path, section, key);

        Backup(path, original);

        // Keep the whitespace around the value (and anything before a ; comment)
        var old = group.Value;
        // An emptied value becomes "key=" (no dangling space)
        var leading = value.Length == 0 ? "" : old[..(old.Length - old.TrimStart().Length)];
        var trailing = old[old.TrimEnd().Length..];
        var updated = text[..group.Index] + leading + value + trailing + text[(group.Index + group.Length)..];
        if (updated == text)
            return;

        var bytes = FileEncoding.GetBytes(updated);
        stream.Position = 0;
        stream.Write(bytes);
        stream.SetLength(bytes.Length);
    }

    static string Load(string path)
    {
        // Read while another program (EDIABAS, another BimmerDock app) may have it open
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return FileEncoding.GetString(bytes);
    }

    /// <summary>Opens the file for writing with nobody else allowed in; waits a little while another program has it.</summary>
    static FileStream OpenExclusive(string path)
    {
        var until = DateTime.UtcNow + LockTimeout;
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException ex) when (IsSharingViolation(ex) && DateTime.UtcNow < until)
            {
                Thread.Sleep(50);
            }
        }
    }

    // ERROR_SHARING_VIOLATION (32), ERROR_LOCK_VIOLATION (33)
    static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;

    /// <summary>
    /// One backup per file per second. When one action writes several lines of the same file, the first backup
    /// (the original state) is kept and never overwritten.
    /// </summary>
    static void Backup(string path, byte[] original)
    {
        Directory.CreateDirectory(BackupDirectory);
        var backupName = $"{Path.GetFileNameWithoutExtension(path)}_{DateTime.Now:yyyyMMdd_HHmmss}{Path.GetExtension(path)}";
        var backupPath = Path.Combine(BackupDirectory, backupName);
        if (!File.Exists(backupPath))
            File.WriteAllBytes(backupPath, original);
    }

    static Group? FindValue(string text, string section, string key)
    {
        // "[INSTANZ]" and "[ INSTANZ ]" are both valid
        var sectionMatch = new Regex($@"^\[[ \t]*{Regex.Escape(section)}[ \t]*\][ \t]*\r?$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase).Match(text);
        if (!sectionMatch.Success)
            return null;

        int start = sectionMatch.Index + sectionMatch.Length;
        var next = new Regex(@"^[ \t]*\[", RegexOptions.Multiline).Match(text, start);
        int end = next.Success ? next.Index : text.Length;

        // Commented-out lines (starting with ;) never match
        var keyMatch = new Regex($@"^[ \t]*{Regex.Escape(key)}[ \t]*=(?<value>[^\r\n;]*)",
            RegexOptions.Multiline | RegexOptions.IgnoreCase).Match(text, start);
        return keyMatch.Success && keyMatch.Index < end ? keyMatch.Groups["value"] : null;
    }
}

/// <summary>An INI line to change does not exist. The apps show their own, translated text for it.</summary>
public sealed class IniKeyMissingException(string path, string section, string key)
    : InvalidOperationException($"No '{key}' line was found in the [{section}] section of {Path.GetFileName(path)}.")
{
    public string FilePath { get; } = path;

    public string Section { get; } = section;

    public string Key { get; } = key;
}
