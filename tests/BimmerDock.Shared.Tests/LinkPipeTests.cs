using System.IO.Pipes;
using System.Text;
using BimmerDock.Shared;
using Xunit;

namespace BimmerDock.Shared.Tests;

public class LinkPipeTests
{
    static string UniqueName() => "BimmerDock.Test." + Guid.NewGuid().ToString("N");

    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // It is one value for the whole process: a test that changes it must not leave it to the next one, and a slow
    // build machine needs more than the default
    public LinkPipeTests() => LinkPipeClient.ConnectTimeout = Timeout;

    [Fact]
    public async Task A_request_reaches_the_handler_and_its_answer_comes_back()
    {
        LinkRequest? seen = null;
        using var server = new LinkPipeServer(r =>
        {
            seen = r;
            return Task.FromResult(r.Device == "mac:02:00:00:12:34:56" ? LinkResponse.Of(LinkResult.Ok) : LinkResponse.Of(LinkResult.UnknownDevice));
        }, UniqueName()) { AppVersion = "9.9.9" };
        Assert.True(server.Start());

        var answer = await LinkPipeClient.SendAsync(server.Name,
            new LinkRequest { Command = LinkCommand.Reserve, Device = "mac:02:00:00:12:34:56", Client = "Tests" }, Timeout);

        Assert.Equal(LinkResult.Ok, answer.Result);
        Assert.Equal("9.9.9", answer.AppVersion);
        Assert.Equal(LinkCommand.Reserve, seen!.Command);
        Assert.Equal("Tests", seen.Client);

        var other = await LinkPipeClient.SendAsync(server.Name, new LinkRequest { Command = LinkCommand.Release, Device = "x" }, Timeout);
        Assert.Equal(LinkResult.UnknownDevice, other.Result);
    }

    [Fact]
    public async Task Several_clients_at_once_are_all_answered()
    {
        using var server = new LinkPipeServer(async r =>
        {
            await Task.Delay(200);
            return LinkResponse.Of(LinkResult.Ok, r.Device);
        }, UniqueName());
        server.Start();

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            LinkPipeClient.SendAsync(server.Name, new LinkRequest { Command = LinkCommand.Hello, Device = i.ToString() }, Timeout)));

        Assert.All(answers, a => Assert.Equal(LinkResult.Ok, a.Result));
        Assert.Equal(Enumerable.Range(0, 6).Select(i => i.ToString()), answers.Select(a => a.Message));
    }

    [Fact]
    public async Task No_Link_is_not_reachable_and_does_not_throw()
    {
        LinkPipeClient.ConnectTimeout = TimeSpan.FromMilliseconds(300);
        var answer = await LinkPipeClient.SendAsync(UniqueName(), new LinkRequest(), Timeout);
        Assert.Equal(LinkResult.NotReachable, answer.Result);
    }

    [Fact]
    public void A_name_taken_by_someone_else_is_not_used()
    {
        string name = UniqueName();
        using var squatter = new NamedPipeServerStream(name, PipeDirection.InOut, 4);
        using var server = new LinkPipeServer(_ => Task.FromResult(LinkResponse.Of(LinkResult.Ok)), name);
        Assert.False(server.Start());
    }

    [Fact]
    public async Task A_failing_handler_answers_failed()
    {
        using var server = new LinkPipeServer(_ => throw new InvalidOperationException("boom"), UniqueName());
        server.Start();
        var answer = await LinkPipeClient.SendAsync(server.Name, new LinkRequest(), Timeout);
        Assert.Equal(LinkResult.Failed, answer.Result);
        Assert.Equal("boom", answer.Message);
    }

    [Theory]
    [InlineData("{\"protocol\":2,\"command\":\"switchInterface\",\"device\":\"x\"}", LinkResult.Unsupported)]
    [InlineData("not json at all", LinkResult.BadRequest)]
    [InlineData("[1,2]", LinkResult.BadRequest)]
    public async Task Unknown_commands_and_garbage(string line, LinkResult expected)
    {
        using var server = new LinkPipeServer(_ => Task.FromResult(LinkResponse.Of(LinkResult.Ok)), UniqueName());
        server.Start();

        await using var pipe = new NamedPipeClientStream(".", server.Name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(5000);
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
        string? answer = await LinkPipeServer.ReadLine(pipe, CancellationToken.None);

        Assert.Contains($"\"result\":\"{JsonNamingCamel(expected)}\"", answer);
    }

    static string JsonNamingCamel(LinkResult result) => char.ToLowerInvariant(result.ToString()[0]) + result.ToString()[1..];

    [Fact]
    public void The_state_file_carries_the_pipe_name()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new LinkState { CommandPipe = "BimmerDock.Link.1" }, LinkState.Json);
        Assert.Contains("\"commandPipe\": \"BimmerDock.Link.1\"", json);
        var old = System.Text.Json.JsonSerializer.Deserialize<LinkState>("{\"schema\":1,\"devices\":[]}", LinkState.Json)!;
        Assert.Null(old.CommandPipe);
    }
}
