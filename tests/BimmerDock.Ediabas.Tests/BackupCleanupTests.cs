using BimmerDock.Ediabas;
using Xunit;

namespace BimmerDock.Ediabas.Tests;

public class BackupCleanupTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "BackupCleanupTests_" + Guid.NewGuid().ToString("N"));
    static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0);

    public BackupCleanupTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    string Make(string name)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, "x");
        return path;
    }

    static string Stamp(int daysAgo, int second = 0) => Now.AddDays(-daysAgo).AddSeconds(second).ToString("yyyyMMdd_HHmmss");

    [Fact]
    public void Old_backups_go_the_newest_of_each_file_stay()
    {
        // 8 old EDIABAS.INI backups: the newest 5 stay, the other 3 go
        for (int i = 0; i < 8; i++)
            Make($"EDIABAS_{Stamp(60 + i)}.INI");
        // 2 old Rplus.ini backups: fewer than 5, both stay
        Make($"Rplus_{Stamp(90)}.ini");
        Make($"Rplus_{Stamp(91)}.ini");
        // Recent ones always stay
        for (int i = 0; i < 7; i++)
            Make($"NFS_{Stamp(1, i)}.INI");

        int removed = BackupCleanup.Prune(dir, TimeSpan.FromDays(30), 5, Now);

        Assert.Equal(3, removed);
        Assert.Equal(5, Directory.GetFiles(dir, "EDIABAS_*").Length);
        Assert.True(File.Exists(Path.Combine(dir, $"EDIABAS_{Stamp(60)}.INI")));
        Assert.False(File.Exists(Path.Combine(dir, $"EDIABAS_{Stamp(67)}.INI")));
        Assert.Equal(2, Directory.GetFiles(dir, "Rplus_*").Length);
        Assert.Equal(7, Directory.GetFiles(dir, "NFS_*").Length);
    }

    [Fact]
    public void Environment_backups_are_one_group_and_other_files_are_never_touched()
    {
        for (int i = 0; i < 7; i++)
            Make($"backup_{Stamp(40 + i)}.json");
        string mine = Make("notes.txt");
        string odd = Make("EDIABAS_old.INI");

        BackupCleanup.Prune(dir, TimeSpan.FromDays(30), 5, Now);

        Assert.Equal(5, Directory.GetFiles(dir, "backup_*").Length);
        Assert.True(File.Exists(mine));
        Assert.True(File.Exists(odd));
    }

    [Fact]
    public void A_missing_folder_is_nothing_to_do() =>
        Assert.Equal(0, BackupCleanup.Prune(Path.Combine(dir, "nope"), TimeSpan.FromDays(30)));
}
