using System.Net;
using System.Text.Json.Nodes;
using SupportSignIn;
using SupportTool;
using Xunit;

namespace SupportSignIn.Tests;

/// <summary>The online revoked-key list, with a fake server in place of GitHub.</summary>
[Collection("console")]
public sealed class OnlineRevocationTests : IDisposable
{
    private const string Pass = "test passphrase 123";
    private static readonly Uri ListUrl = new("https://example.test/revoked-keys.txt");
    private readonly string _dir = Directory.CreateTempSubdirectory("support-tool-revoke").FullName;
    private readonly string _master;
    private readonly string _masterPublic;

    public OnlineRevocationTests()
    {
        Environment.SetEnvironmentVariable("SUPPORT_TOOL_PASSPHRASE", Pass);
        Environment.SetEnvironmentVariable("SUPPORT_TOOL_NEW_PASSPHRASE", Pass);
        _master = Path.Combine(_dir, "test.fstmaster");
        Run(() => Commands.Init(new Args(["--out", _master])));
        _masterPublic = JsonNode.Parse(File.ReadAllText(_master))!["publicKey"]!.GetValue<string>();
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("SUPPORT_TOOL_PASSPHRASE", null);
        Environment.SetEnvironmentVariable("SUPPORT_TOOL_NEW_PASSPHRASE", null);
        Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Answers every request with the current status and body.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = RevocationList.Header + "\n";
        public bool Offline;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Offline
                ? throw new HttpRequestException("no route to host")
                : Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
    }

    private static string Run(Func<int> command)
    {
        var old = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try { Assert.Equal(0, command()); }
        finally { Console.SetOut(old); }
        return sw.ToString();
    }

    private string IssueKey(params string[] extra)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".fstkey");
        Run(() => Commands.Issue(new Args(["--tech", "Jim Smith", "--master", _master, "--out", path, .. extra])));
        return path;
    }

    private static string MakeCode(string key, string challenge) =>
        Run(() => Commands.Code(new Args([challenge, "--key", key, "--no-copy"])))
            .Split('\n').Select(l => l.Trim()).Single(l => l.StartsWith("FST1-"));

    private static string KeyId(string key) => JsonNode.Parse(File.ReadAllText(key))!["keyId"]!.GetValue<string>();

    private SupportVerifier Verifier(FakeServer server, string? cache = null) => new(new SupportVerifierOptions
    {
        AppName = "Test App",
        MasterPublicKeys = [_masterPublic],
        RevokedKeyIds = [],
        RevocationListUrl = ListUrl,
        RevocationRefresh = null,
        RevocationCachePath = cache,
        Http = new HttpClient(server)
    });

    private static Technician? SignIn(SupportVerifier v, string key, out string error)
    {
        var challenge = v.NewChallenge()!;
        return v.Verify(challenge, MakeCode(key, challenge), out error);
    }

    [Fact]
    public async Task A_key_on_the_online_list_is_refused()
    {
        var key = IssueKey("--days", "30");
        var server = new FakeServer();
        using var v = Verifier(server);
        Assert.True(await v.OnlineRevocations!.RefreshAsync());
        Assert.NotNull(SignIn(v, key, out _));

        server.Body = $"{RevocationList.Header}\n# a comment\n\n{KeyId(key)}   Jim Smith, left\n";
        Assert.True(await v.OnlineRevocations.RefreshAsync());

        Assert.Null(SignIn(v, key, out var error));
        Assert.Contains("revoked", error);
    }

    [Fact]
    public async Task Offline_after_a_restart_the_saved_list_still_holds()
    {
        var key = IssueKey("--days", "30");
        var cache = Path.Combine(_dir, "revoked.txt");
        var server = new FakeServer { Body = $"{RevocationList.Header}\n{KeyId(key)}\n" };
        using (var first = Verifier(server, cache))
            Assert.True(await first.OnlineRevocations!.RefreshAsync());

        server.Offline = true;
        using var second = Verifier(server, cache);
        Assert.False(await second.OnlineRevocations!.RefreshAsync());
        Assert.NotNull(second.OnlineRevocations.LastError);
        Assert.Null(SignIn(second, key, out var error));
        Assert.Contains("revoked", error);
    }

    [Fact]
    public async Task A_site_that_has_never_reached_the_list_still_lets_support_in()
    {
        var key = IssueKey("--days", "30");
        using var v = Verifier(new FakeServer { Offline = true });
        Assert.False(await v.OnlineRevocations!.RefreshAsync());
        Assert.NotNull(SignIn(v, key, out _));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "<html>Sign in to GitHub</html>")]
    [InlineData(HttpStatusCode.NotFound, "404: Not Found")]
    public async Task A_response_that_is_not_the_list_keeps_the_last_one(HttpStatusCode status, string body)
    {
        var key = IssueKey("--days", "30");
        var server = new FakeServer { Body = $"{RevocationList.Header}\n{KeyId(key)}\n" };
        using var v = Verifier(server);
        Assert.True(await v.OnlineRevocations!.RefreshAsync());

        server.Status = status;
        server.Body = body;
        Assert.False(await v.OnlineRevocations.RefreshAsync());
        Assert.Null(SignIn(v, key, out var error));
        Assert.Contains("revoked", error);
    }

    [Fact]
    public void Only_well_formed_key_ids_are_read()
    {
        var ids = RevocationList.Parse($"{RevocationList.Header}\r\n0C7A580FF91C49C5 note\r\nnot-an-id\r\n  abcdef0123456789\r\n")!;
        Assert.Equal(2, ids.Count);
        Assert.Contains("0c7a580ff91c49c5", ids);
        Assert.Null(RevocationList.Parse("0c7a580ff91c49c5\n"));
    }

    [Fact]
    public void Without_days_a_key_lasts_thirty_days()
    {
        var key = IssueKey();
        var file = JsonNode.Parse(File.ReadAllText(key))!;
        var days = (file["expires"]!.GetValue<long>() - file["issued"]!.GetValue<long>()) / 86400.0;
        Assert.Equal(Commands.DefaultDays, days, precision: 2);
        Assert.Equal(30, Commands.DefaultDays);
    }
}
