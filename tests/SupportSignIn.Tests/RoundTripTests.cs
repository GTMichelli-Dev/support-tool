using System.Text.Json.Nodes;
using SupportSignIn;
using SupportTool;
using Xunit;

namespace SupportSignIn.Tests;

/// <summary>
/// Codes made by the real tool commands, checked by the library an
/// application uses. Throwaway keys in a temp folder; passphrases through the
/// environment variables the tool reads for scripting.
/// </summary>
[Collection("console")] // the tool writes to Console and reads env vars
public sealed class RoundTripTests : IDisposable
{
    private const string Pass = "test passphrase 123";
    private readonly string _dir = Directory.CreateTempSubdirectory("support-tool-test").FullName;
    private readonly string _master;
    private readonly string _masterPublic;

    public RoundTripTests()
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

    private static string Run(Func<int> command)
    {
        var old = Console.Out;
        var sw = new StringWriter();
        Console.SetOut(sw);
        try { Assert.Equal(0, command()); }
        finally { Console.SetOut(old); }
        return sw.ToString();
    }

    private string IssueKey(string tech, int days = 90)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".fstkey");
        Run(() => Commands.Issue(new Args(["--tech", tech, "--days", days.ToString(), "--master", _master, "--out", path])));
        return path;
    }

    private static string MakeCode(string key, string challenge) =>
        Run(() => Commands.Code(new Args([challenge, "--key", key, "--no-copy"])))
            .Split('\n').Select(l => l.Trim()).Single(l => l.StartsWith("FST1-"));

    private SupportVerifier Verifier(params string[] revoked) => new("Test App", [_masterPublic], revoked);

    private static string KeyId(string key) => JsonNode.Parse(File.ReadAllText(key))!["keyId"]!.GetValue<string>();

    [Fact]
    public void A_code_from_the_tool_signs_in_and_names_the_technician()
    {
        var key = IssueKey("Jim Smith");
        var v = Verifier();
        var challenge = v.NewChallenge()!;

        var tech = v.Verify(challenge, MakeCode(key, challenge), out var error);

        Assert.NotNull(tech);
        Assert.Equal("", error);
        Assert.Equal("Jim Smith", tech!.Name);
        Assert.Equal(KeyId(key), tech.KeyId);
    }

    [Fact]
    public void The_challenge_may_be_typed_in_lower_case_without_the_dash()
    {
        var key = IssueKey("Jim Smith");
        var v = Verifier();
        var challenge = v.NewChallenge()!;
        var code = MakeCode(key, challenge.Replace("-", " ").ToLowerInvariant());
        Assert.NotNull(v.Verify(challenge, code, out _));
    }

    [Fact]
    public void A_challenge_works_once()
    {
        var key = IssueKey("Jim Smith");
        var v = Verifier();
        var challenge = v.NewChallenge()!;
        var code = MakeCode(key, challenge);
        Assert.NotNull(v.Verify(challenge, code, out _));
        Assert.Null(v.Verify(challenge, code, out var error));
        Assert.Contains("already used", error);
    }

    [Fact]
    public void A_code_for_another_challenge_is_refused_and_uses_up_the_challenge()
    {
        var key = IssueKey("Jim Smith");
        var v = Verifier();
        var first = v.NewChallenge()!;
        var second = v.NewChallenge()!;
        Assert.Null(v.Verify(second, MakeCode(key, first), out var error));
        Assert.Contains("not valid", error);
        Assert.Null(v.Verify(second, MakeCode(key, second), out _));
    }

    [Fact]
    public void A_challenge_runs_out_after_ten_minutes()
    {
        var key = IssueKey("Jim Smith");
        var v = Verifier();
        var challenge = v.NewChallenge()!;
        var later = DateTime.UtcNow + SupportVerifier.ChallengeLifetime + TimeSpan.FromSeconds(1);
        Assert.Null(v.Verify(challenge, MakeCode(key, challenge), out var error, later));
        Assert.Contains("expired", error);
    }

    [Fact]
    public void An_expired_key_is_refused()
    {
        var key = IssueKey("Jim Smith", days: 1);
        var v = Verifier();
        var later = DateTime.UtcNow.AddDays(2);
        var challenge = v.NewChallenge(later)!;
        Assert.Null(v.Verify(challenge, MakeCode(key, challenge), out var error, later));
        Assert.Contains("Jim Smith's support key expired", error);
    }

    [Fact]
    public void A_revoked_key_is_refused()
    {
        var key = IssueKey("Jim Smith");
        var v = Verifier(KeyId(key).ToUpperInvariant());
        var challenge = v.NewChallenge()!;
        Assert.Null(v.Verify(challenge, MakeCode(key, challenge), out var error));
        Assert.Contains("revoked", error);
    }

    [Fact]
    public void A_key_from_another_master_key_is_refused()
    {
        var key = IssueKey("Jim Smith");
        var other = Path.Combine(_dir, "other.fstmaster");
        Run(() => Commands.Init(new Args(["--out", other])));
        var otherPublic = JsonNode.Parse(File.ReadAllText(other))!["publicKey"]!.GetValue<string>();
        var v = new SupportVerifier("Test App", [otherPublic]);
        var challenge = v.NewChallenge()!;
        Assert.Null(v.Verify(challenge, MakeCode(key, challenge), out var error));
        Assert.Contains("not valid", error);
    }

    [Fact]
    public void Changing_the_name_in_a_code_breaks_it()
    {
        var key = IssueKey("Jim Smith");
        var v = Verifier();
        var challenge = v.NewChallenge()!;
        var code = MakeCode(key, challenge);
        var b64 = code[5..].Replace('-', '+').Replace('_', '/');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
        var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64)).Replace("Jim Smith", "Ann Admin");
        var forged = "FST1-" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Null(v.Verify(challenge, forged, out _));
    }

    [Fact]
    public void Without_a_master_key_nobody_gets_in_and_the_app_is_named()
    {
        var v = new SupportVerifier("Test App", []);
        Assert.False(v.Configured);
        var challenge = v.NewChallenge()!;
        Assert.Null(v.Verify(challenge, "FST1-x", out var error));
        Assert.Contains("Test App", error);
    }

    [Fact]
    public void The_company_master_key_is_built_in()
    {
        Assert.True(new SupportVerifier("Test App").Configured);
    }
}
