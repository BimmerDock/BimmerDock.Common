using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace BimmerDock.Ediabas;

/// <summary>Which BMW tools the PC is set up for.</summary>
public enum ToolMode
{
    /// <summary>Factory ISTA+: EDIABAS is not in the system environment variables.</summary>
    Ista,
    /// <summary>Legacy E-series tools: EDIABAS config variable and PATH entry are both set.</summary>
    ESeries,
    /// <summary>Only one of the two settings is present.</summary>
    Mixed,
}

/// <summary>
/// The state of the system environment, as facts; the apps turn them into their own (translated) warnings.
/// </summary>
/// <param name="Mode">E-series tools, ISTA+ or mixed.</param>
/// <param name="EdiabasBin">The EDIABAS\BIN folder the E-series tools use (or would use).</param>
/// <param name="ConfigDirValue">The <c>ediabas_config_dir</c> system variable as written, or null.</param>
/// <param name="PathContainsEdiabas">The system PATH has an EDIABAS folder.</param>
/// <param name="ConfigDirFolderMissing">The config variable is set but its folder does not exist.</param>
/// <param name="EdiabasBinMissing">The EDIABAS\BIN folder does not exist.</param>
/// <param name="UserConfigVarSet">A user-level <c>ediabas_config_dir</c> overrides the system one.</param>
/// <param name="UserPathHasEdiabas">The user-level PATH has an EDIABAS folder.</param>
public sealed record EdiabasStatus(
    ToolMode Mode,
    string EdiabasBin,
    string? ConfigDirValue,
    bool PathContainsEdiabas,
    bool ConfigDirFolderMissing,
    bool EdiabasBinMissing,
    bool UserConfigVarSet,
    bool UserPathHasEdiabas);

/// <summary>The system environment variables cannot be read or written (missing rights, damaged registry).</summary>
public sealed class EdiabasEnvironmentException(bool write) : InvalidOperationException(write
    ? "The system environment variables registry key cannot be written."
    : "The system environment variables registry key cannot be read.")
{
    public bool Write { get; } = write;
}

/// <summary>
/// Which EDIABAS the PC uses, and switching the system-wide (HKLM) environment variables between the legacy E-series
/// tools (INPA, WinKFP, NCS Expert, Tool32) and the factory ISTA+. Reading needs no rights; switching needs an
/// administrator.
/// </summary>
public static class EdiabasEnvironment
{
    public const string ConfigDirName = "ediabas_config_dir";

    // Known EDIABAS install locations, in order of preference. The first one that exists is used
    // when the config variable is not set (e.g. while ISTA+ mode is active).
    static readonly string[] KnownEdiabasBins =
    [
        @"c:\ec-apps\ediabas\bin",
        @"C:\EDIABAS\BIN",
    ];

    const string SystemEnvKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
    const string UserEnvKey = "Environment";
    const string PathName = "Path";

    /// <summary>The EDIABAS\BIN folder the configuration is read from and written to. Refreshed by <see cref="GetStatus"/>.</summary>
    public static string EdiabasBin { get; private set; } = KnownEdiabasBins[0];

    /// <summary>Tests: work on a copy of the INI files in another folder.</summary>
    internal static void UseFolder(string ediabasBin) => EdiabasBin = ediabasBin;

    public static EdiabasStatus GetStatus()
    {
        using var key = Registry.LocalMachine.OpenSubKey(SystemEnvKey, writable: false)
            ?? throw new EdiabasEnvironmentException(write: false);

        var configDir = ReadString(key, ConfigDirName);
        EdiabasBin = DetectEdiabasBin(configDir);

        var path = ReadString(key, PathName) ?? "";
        bool hasVar = !string.IsNullOrWhiteSpace(configDir);
        bool inPath = SplitPath(path).Any(IsEdiabasEntry);

        var mode = (hasVar, inPath) switch
        {
            (true, true) => ToolMode.ESeries,
            (false, false) => ToolMode.Ista,
            _ => ToolMode.Mixed,
        };

        bool configDirMissing = hasVar && !Directory.Exists(Expand(configDir!));
        bool binMissing = !Directory.Exists(EdiabasBin);

        // User-level variables can override the system ones. They are only reported, never changed.
        bool userVar = false, userPath = false;
        using (var userKey = Registry.CurrentUser.OpenSubKey(UserEnvKey, writable: false))
        {
            if (userKey != null)
            {
                userVar = !string.IsNullOrWhiteSpace(ReadString(userKey, ConfigDirName));
                userPath = SplitPath(ReadString(userKey, PathName) ?? "").Any(IsEdiabasEntry);
            }
        }

        return new EdiabasStatus(mode, EdiabasBin, configDir, inPath, configDirMissing, binMissing, userVar, userPath);
    }

    /// <summary>
    /// Switches to the given mode (administrator rights needed). Writes a JSON backup of the old values into
    /// <paramref name="backupDirectory"/> and returns its path.
    /// </summary>
    public static string SwitchTo(ToolMode target, string backupDirectory)
    {
        if (target == ToolMode.Mixed)
            throw new ArgumentException("Cannot switch to the mixed state.", nameof(target));

        using var key = Registry.LocalMachine.OpenSubKey(SystemEnvKey, writable: true)
            ?? throw new EdiabasEnvironmentException(write: true);

        var path = ReadString(key, PathName) ?? "";
        // Keep the value type of PATH (normally REG_EXPAND_SZ), otherwise %SystemRoot% and friends stop expanding.
        var pathKind = key.GetValueNames().Contains(PathName, StringComparer.OrdinalIgnoreCase)
            ? key.GetValueKind(PathName)
            : RegistryValueKind.ExpandString;
        var configDir = ReadString(key, ConfigDirName);
        EdiabasBin = DetectEdiabasBin(configDir);

        var backupFile = WriteBackup(backupDirectory, target, path, pathKind, configDir);

        if (target == ToolMode.ESeries)
        {
            key.SetValue(ConfigDirName, EdiabasBin, RegistryValueKind.String);
            if (!SplitPath(path).Any(IsEdiabasEntry))
            {
                var separator = path.Length == 0 || path.EndsWith(';') ? "" : ";";
                key.SetValue(PathName, path + separator + EdiabasBin, pathKind);
            }
        }
        else
        {
            key.DeleteValue(ConfigDirName, throwOnMissingValue: false);
            var kept = SplitPath(path).Where(e => !IsEdiabasEntry(e));
            key.SetValue(PathName, string.Join(';', kept), pathKind);
        }

        BroadcastEnvironmentChange();
        return backupFile;
    }

    // An existing config variable wins (keeping its exact spelling), then the first known folder that exists.
    internal static string DetectEdiabasBin(string? configDir)
    {
        if (!string.IsNullOrWhiteSpace(configDir) && Directory.Exists(Expand(configDir)))
            return configDir.Trim();
        return KnownEdiabasBins.FirstOrDefault(Directory.Exists) ?? KnownEdiabasBins[0];
    }

    static string? ReadString(RegistryKey key, string name) =>
        key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;

    // Empty entries are kept as well, so that the rest of PATH is left exactly as it was.
    static string[] SplitPath(string path) => path.Length == 0 ? [] : path.Split(';');

    internal static string Expand(string value) => Environment.ExpandEnvironmentVariables(value.Trim().Trim('"')).TrimEnd('\\');

    // Any known EDIABAS folder counts, so switching to ISTA+ removes all of them from PATH.
    static bool IsEdiabasEntry(string entry)
    {
        if (entry.Trim().Length == 0)
            return false;
        var normalized = Expand(entry);
        return KnownEdiabasBins.Append(EdiabasBin)
            .Any(bin => string.Equals(normalized, Expand(bin), StringComparison.OrdinalIgnoreCase));
    }

    static string WriteBackup(string backupDirectory, ToolMode target, string path, RegistryValueKind pathKind, string? configDir)
    {
        Directory.CreateDirectory(backupDirectory);
        var file = Path.Combine(backupDirectory, $"backup_{DateTime.Now:yyyyMMdd_HHmmss}.json");
        var backup = new
        {
            Timestamp = DateTime.Now,
            SwitchingTo = target.ToString(),
            RegistryKey = @"HKLM\" + SystemEnvKey,
            Path = path,
            PathKind = pathKind.ToString(),
            EdiabasConfigDir = configDir,
        };
        File.WriteAllText(file, JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true }));
        return file;
    }

    // Tells Windows (Explorer etc.) that the environment changed,
    // so newly started programs get the new values.
    static void BroadcastEnvironmentChange() =>
        SendMessageTimeout(HwndBroadcast, WmSettingChange, UIntPtr.Zero, "Environment", SmtoAbortIfHung, 5000, out _);

    static readonly IntPtr HwndBroadcast = new(0xffff);
    const uint WmSettingChange = 0x001A;
    const uint SmtoAbortIfHung = 0x0002;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam,
        uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);
}
