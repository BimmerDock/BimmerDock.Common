using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BimmerDock.Shared;

/// <summary>
/// The ESeries Link's command pipe: the other BimmerDock apps ask the running Link to reserve or release an ICOM.
/// One JSON line per request and one per answer, one request per connection.
/// </summary>
/// <remarks>
/// Like the state file, the protocol only grows: new commands and fields are added, a Link that does not know a command
/// answers <see cref="LinkResult.Unsupported"/>. The Link writes the name it listens on into
/// <see cref="LinkState.CommandPipe"/>; without it (an older Link, or the pipe could not be opened) there are no commands.
/// Only the Windows user who runs the Link can connect (an administrator start of the same user too).
/// </remarks>
public static class LinkPipe
{
    /// <summary>The protocol version this library speaks.</summary>
    public const int Protocol = 1;

    /// <summary>The pipe of the Link in the given Windows session (each signed-in user runs their own Link).</summary>
    public static string NameFor(int sessionId) => $"BimmerDock.Link.{sessionId}";

    /// <summary>The pipe name for this process's Windows session.</summary>
    public static string CurrentName() => NameFor(Process.GetCurrentProcess().SessionId);

    internal const int MaxLine = 16 * 1024;

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}

public enum LinkCommand
{
    /// <summary>Is the Link there, and which version: always answered <see cref="LinkResult.Ok"/>.</summary>
    Hello,

    /// <summary>Reserve the ICOM <see cref="LinkRequest.Device"/> (only a free one).</summary>
    Reserve,

    /// <summary>Release the ICOM <see cref="LinkRequest.Device"/> (only one the Link reserved itself).</summary>
    Release,
}

public sealed class LinkRequest
{
    public int Protocol { get; set; } = LinkPipe.Protocol;

    public LinkCommand Command { get; set; }

    /// <summary>The device, as <see cref="LinkDevice.Key"/> of the state file.</summary>
    public string? Device { get; set; }

    /// <summary>Who asks, for the Link's activity log (e.g. "ESeries Switch").</summary>
    public string? Client { get; set; }
}

public enum LinkResult
{
    Ok,

    /// <summary>Only from the client: no Link answered (not running, another user's, timed out).</summary>
    NotReachable,

    /// <summary>The request could not be read.</summary>
    BadRequest,

    /// <summary>A command this Link does not know (it is older than the asking app).</summary>
    Unsupported,

    /// <summary>The Link does not see this ICOM.</summary>
    UnknownDevice,

    /// <summary>The ICOM does not answer right now.</summary>
    NotResponding,

    /// <summary>Reserve: another program or PC holds it.</summary>
    NotFree,

    /// <summary>Release: the Link did not reserve it, so it does not release it either.</summary>
    NotYours,

    /// <summary>The ICOM refused or did not answer the command; <see cref="LinkResponse.Message"/> says why.</summary>
    Failed,
}

public sealed class LinkResponse
{
    public int Protocol { get; set; } = LinkPipe.Protocol;

    public LinkResult Result { get; set; }

    /// <summary>Details for a failure (in the Link's language), or null.</summary>
    public string? Message { get; set; }

    /// <summary>The version of the Link that answered.</summary>
    public string? AppVersion { get; set; }

    [JsonIgnore]
    public bool Ok => Result == LinkResult.Ok;

    public static LinkResponse Of(LinkResult result, string? message = null) => new() { Result = result, Message = message };
}
