using System.Text.Json;
using System.Text.Json.Serialization;

namespace BimmerDock.Shared;

/// <summary>
/// What the ESeries Link sees, for the other apps: <c>C:\ProgramData\BimmerDock\link-state.json</c>.
/// </summary>
/// <remarks>
/// The file is the contract between apps of different versions: fields are only ever added (a reader ignores what it
/// does not know, and a missing field has its default), and <see cref="Schema"/> only grows when a field changes meaning.
/// </remarks>
public sealed class LinkState
{
    /// <summary>The format version this library writes.</summary>
    public const int CurrentSchema = 1;

    public int Schema { get; set; } = CurrentSchema;

    /// <summary>The version of the ESeries Link that wrote it.</summary>
    public string? AppVersion { get; set; }

    /// <summary>The process of the ESeries Link, to tell whether it still runs.</summary>
    public int ProcessId { get; set; }

    /// <summary>False once the ESeries Link has closed: the devices are the last ones it saw.</summary>
    public bool Running { get; set; }

    /// <summary>When it was written. A running Link writes at least every <see cref="LinkStateFile.Heartbeat"/>.</summary>
    public DateTimeOffset Updated { get; set; }

    /// <summary>Whether the Link is searching (it can be paused).</summary>
    public bool Searching { get; set; }

    public List<LinkDevice> Devices { get; set; } = [];

    /// <summary>
    /// The name of the Link's command pipe (<see cref="LinkPipe"/>), or null: an older Link, or the pipe could not be
    /// opened. Only then can other apps ask it to reserve or release.
    /// </summary>
    public string? CommandPipe { get; set; }

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}

public enum LinkReservation
{
    Unknown,
    Free,
    Reserved,
}

public enum LinkBattery
{
    Unknown,
    Ok,
    Low,
    Critical,
}

/// <summary>One ICOM (or other interface) the Link sees.</summary>
public sealed class LinkDevice
{
    /// <summary>Stable key of the device (from its MAC address or serial number).</summary>
    public string Key { get; set; } = "";

    /// <summary>"ICOM Next", "ICOM A2"…</summary>
    public string Name { get; set; } = "";

    public string? Serial { get; set; }

    /// <summary>The IPv4 address EDIABAS has to use.</summary>
    public string? Address { get; set; }

    public string? MacAddress { get; set; }

    public string? Firmware { get; set; }

    /// <summary>It answered the last searches.</summary>
    public bool Responding { get; set; }

    public DateTimeOffset LastSeen { get; set; }

    public LinkReservation Reservation { get; set; }

    /// <summary>Reserved by the ESeries Link on this PC.</summary>
    public bool ReservedHere { get; set; }

    /// <summary>The program that holds another reservation (ISTA, E-Sys…), when the ICOM names it.</summary>
    public string? Holder { get; set; }

    /// <summary>The connected car, or null.</summary>
    public string? Vin { get; set; }

    /// <summary>Battery (KL30) in volts.</summary>
    public double? BatteryVolts { get; set; }

    public LinkBattery Battery { get; set; }

    /// <summary>Ignition (KL15) in volts.</summary>
    public double? IgnitionVolts { get; set; }
}
