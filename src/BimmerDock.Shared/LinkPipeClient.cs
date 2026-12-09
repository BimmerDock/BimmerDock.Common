using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace BimmerDock.Shared;

/// <summary>The other apps' side of <see cref="LinkPipe"/>. Never throws for a missing or unreachable Link.</summary>
public static class LinkPipeClient
{
    /// <summary>How long to wait for the Link to accept the connection.</summary>
    public static TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Sends one request and waits for the answer: <see cref="LinkResult.NotReachable"/> when no Link of this user
    /// answers within <paramref name="timeout"/> (a reservation can take a few seconds: the ICOM is asked over the network).
    /// </summary>
    public static async Task<LinkResponse> SendAsync(string pipeName, LinkRequest request, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync((int)Math.Min(ConnectTimeout.TotalMilliseconds, timeout.TotalMilliseconds), cts.Token)
                .ConfigureAwait(false);
            if (!IsOwnUsers(pipe))
                return LinkResponse.Of(LinkResult.NotReachable, "the pipe belongs to another user");
            await LinkPipeServer.WriteLine(pipe, request, cts.Token).ConfigureAwait(false);
            string? line = await LinkPipeServer.ReadLine(pipe, cts.Token).ConfigureAwait(false);
            return (line == null ? null : JsonSerializer.Deserialize<LinkResponse>(line, LinkPipe.Json))
                ?? LinkResponse.Of(LinkResult.NotReachable, "no answer");
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException
                                       or UnauthorizedAccessException or JsonException)
        {
            return LinkResponse.Of(LinkResult.NotReachable, ex is OperationCanceledException ? "timed out" : ex.Message);
        }
    }

    /// <summary>
    /// The pipe was created by this Windows user, not by someone who took the name first. An administrator start of the
    /// same user (the ESeries Switch) has the user's own SID too, but its token's owner is the Administrators group.
    /// </summary>
    static bool IsOwnUsers(NamedPipeClientStream pipe)
    {
        var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        using var me = WindowsIdentity.GetCurrent();
        return owner != null && (owner.Equals(me.User) || owner.Equals(me.Owner));
    }
}
