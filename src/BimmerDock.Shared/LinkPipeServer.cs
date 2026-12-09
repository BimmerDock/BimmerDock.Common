using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace BimmerDock.Shared;

/// <summary>
/// The Link's side of <see cref="LinkPipe"/>: accepts connections in the background and hands each request to the
/// handler (on a thread-pool thread: the handler moves to its UI thread itself).
/// </summary>
public sealed class LinkPipeServer : IDisposable
{
    static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
    static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(60);

    readonly Func<LinkRequest, Task<LinkResponse>> handler;
    readonly CancellationTokenSource stop = new();
    Task? loop;

    public LinkPipeServer(Func<LinkRequest, Task<LinkResponse>> handler, string? name = null)
    {
        this.handler = handler;
        Name = name ?? LinkPipe.CurrentName();
    }

    /// <summary>The pipe name, for <see cref="LinkState.CommandPipe"/>.</summary>
    public string Name { get; }

    /// <summary>Stamped on every answer.</summary>
    public string? AppVersion { get; set; }

    /// <summary>Raised (on a background thread) for problems worth a log line.</summary>
    public event Action<string>? Trace;

    /// <summary>
    /// Opens the pipe and starts accepting. False if the name is already taken by another process (a second Link of the
    /// same user cannot run, so that would be someone else's pipe): then there are no commands.
    /// </summary>
    public bool Start()
    {
        if (loop != null)
            return true;
        NamedPipeServerStream first;
        try
        {
            first = Create(firstInstance: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace?.Invoke($"Command pipe {Name} not opened: {ex.Message}");
            return false;
        }
        loop = Task.Run(() => AcceptLoop(first, stop.Token));
        return true;
    }

    // Only the user running the Link may connect (CurrentUserOnly), and the first instance must be ours, so nobody
    // else can have created the name before us and receive the requests
    NamedPipeServerStream Create(bool firstInstance) => new(Name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (firstInstance ? PipeOptions.FirstPipeInstance : PipeOptions.None));

    async Task AcceptLoop(NamedPipeServerStream? next, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var pipe = next;
            next = null;
            try
            {
                pipe ??= Create(firstInstance: false);
            }
            catch (IOException)
            {
                // All instances busy: wait for one to finish
                await Delay(ct);
                continue;
            }
            try
            {
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                    break;
                continue;
            }
            _ = Serve(pipe, ct);
        }
    }

    static async Task Delay(CancellationToken ct)
    {
        try
        {
            await Task.Delay(500, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    async Task Serve(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe.ConfigureAwait(false))
        {
            try
            {
                string? line;
                using (var read = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    read.CancelAfter(ReadTimeout);
                    line = await ReadLine(pipe, read.Token).ConfigureAwait(false);
                }
                var response = await Answer(line).ConfigureAwait(false);
                response.AppVersion ??= AppVersion;
                using var write = CancellationTokenSource.CreateLinkedTokenSource(ct);
                write.CancelAfter(AnswerTimeout);
                await WriteLine(pipe, response, write.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The client went away or took too long
            }
        }
    }

    async Task<LinkResponse> Answer(string? line)
    {
        LinkRequest? request = null;
        try
        {
            if (line != null)
                request = JsonSerializer.Deserialize<LinkRequest>(line, LinkPipe.Json);
        }
        catch (JsonException)
        {
            // A newer app's command this Link does not know yet is not a broken request
            if (HasCommand(line!))
                return LinkResponse.Of(LinkResult.Unsupported);
        }
        if (request == null)
            return LinkResponse.Of(LinkResult.BadRequest);
        if (!Enum.IsDefined(request.Command))
            return LinkResponse.Of(LinkResult.Unsupported);
        try
        {
            return await handler(request).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Trace?.Invoke($"Command {request.Command} failed: {ex}");
            return LinkResponse.Of(LinkResult.Failed, ex.Message);
        }
    }

    static bool HasCommand(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>One line, at most <see cref="LinkPipe.MaxLine"/> bytes; null if the other side sent nothing usable.</summary>
    internal static async Task<string?> ReadLine(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[1024];
        using var line = new MemoryStream();
        while (line.Length < LinkPipe.MaxLine)
        {
            int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
                break;
            int end = Array.IndexOf(buffer, (byte)'\n', 0, read);
            line.Write(buffer, 0, end >= 0 ? end : read);
            if (end >= 0)
                return Encoding.UTF8.GetString(line.ToArray());
        }
        return null;
    }

    internal static async Task WriteLine<T>(Stream stream, T value, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, LinkPipe.Json) + "\n");
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        stop.Cancel();
        try
        {
            loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        stop.Dispose();
    }
}
