using System.Diagnostics;

namespace BimmerDock.Shared.Tests;

/// <summary>The shared folder is a static setting: these tests must not run side by side.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class StaticState
{
    public const string Name = "Static state";
}

[Collection(StaticState.Name)]
public sealed class LinkStateTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "BimmerDock.Shared.Tests", Guid.NewGuid().ToString("N"));

    public LinkStateTests() => SharedFolder.Path = Path.Combine(root, "BimmerDock");

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    static LinkState Sample(bool running = true) => new()
    {
        AppVersion = "0.3.0",
        ProcessId = Environment.ProcessId,
        Running = running,
        Updated = DateTimeOffset.UtcNow,
        Searching = true,
        Devices =
        [
            new LinkDevice
            {
                Key = "mac:02:00:00:12:34:56", Name = "ICOM Next", Serial = "ICOM0000001", Address = "169.254.5.120",
                Responding = true, Reservation = LinkReservation.Reserved, ReservedHere = true,
                Vin = "WBA00000000000001", BatteryVolts = 12.56, Battery = LinkBattery.Ok,
            },
        ],
    };

    [Fact]
    public void No_file_no_state() => Assert.Null(LinkStateFile.Read());

    [Fact]
    public void The_shared_folder_lets_every_user_change_it()
    {
        // Also for a folder that already existed without the rule
        Directory.CreateDirectory(SharedFolder.Path);
        SharedFolder.ResetForTests();
        SharedFolder.Ensure();
        var users = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.AuthenticatedUserSid, null);
        var rules = new DirectoryInfo(SharedFolder.Path).GetAccessControl()
            .GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier))
            .OfType<System.Security.AccessControl.FileSystemAccessRule>();
        Assert.Contains(rules, r => r.IdentityReference == users
            && r.FileSystemRights.HasFlag(System.Security.AccessControl.FileSystemRights.Modify));
    }

    [Fact]
    public void Writes_and_reads_back()
    {
        Assert.True(LinkStateFile.Write(Sample()));
        var state = LinkStateFile.Read();
        Assert.NotNull(state);
        var device = Assert.Single(state.Devices);
        Assert.Equal(("ICOM0000001", "169.254.5.120", LinkReservation.Reserved, true, 12.56),
            (device.Serial, device.Address, device.Reservation, device.ReservedHere, device.BatteryVolts));
        // No temp file is left behind
        Assert.Single(Directory.GetFiles(SharedFolder.Path));
    }

    [Fact]
    public void The_file_is_readable_json_with_camel_case_names()
    {
        LinkStateFile.Write(Sample());
        var text = File.ReadAllText(LinkStateFile.Path);
        Assert.Contains("\"schema\": 1", text);
        Assert.Contains("\"reservation\": \"reserved\"", text);
        Assert.DoesNotContain("holder", text);
    }

    [Fact]
    public void Unknown_fields_of_a_newer_link_are_ignored()
    {
        Directory.CreateDirectory(SharedFolder.Path);
        File.WriteAllText(LinkStateFile.Path, """
            { "schema": 2, "running": true, "futureThing": { "a": 1 },
              "devices": [ { "key": "k", "name": "ICOM Next", "reservation": "free", "newField": 5 } ] }
            """);
        var state = LinkStateFile.Read();
        Assert.NotNull(state);
        Assert.Equal(2, state.Schema);
        Assert.Equal(LinkReservation.Free, Assert.Single(state.Devices).Reservation);
    }

    [Fact]
    public void A_damaged_file_gives_no_state()
    {
        Directory.CreateDirectory(SharedFolder.Path);
        File.WriteAllText(LinkStateFile.Path, "{ \"devices\": [ ");
        Assert.Null(LinkStateFile.Read());
    }

    [Fact]
    public void Live_only_while_running_recent_and_the_process_exists()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.True(LinkStateFile.IsLive(Sample(), now));
        Assert.False(LinkStateFile.IsLive(Sample(running: false), now));
        Assert.False(LinkStateFile.IsLive(Sample(), now + TimeSpan.FromMinutes(5)));

        using var ended = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true, UseShellExecute = false })!;
        ended.WaitForExit();
        var state = Sample();
        state.ProcessId = ended.Id;
        Assert.False(LinkStateFile.IsLive(state, now));
    }

    [Fact]
    public async Task The_watcher_reports_a_new_state()
    {
        Directory.CreateDirectory(SharedFolder.Path);
        var seen = new TaskCompletionSource<LinkState>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new LinkStateWatcher();
        watcher.Changed += state =>
        {
            if (state?.Devices.Count == 1)
                seen.TrySetResult(state);
        };
        await Task.Delay(300);
        LinkStateFile.Write(Sample());
        var result = await seen.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("ICOM Next", result.Devices[0].Name);
    }
}
