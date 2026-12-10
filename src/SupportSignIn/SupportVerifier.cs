using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SupportSignIn;

/// <summary>A technician whose code was accepted.</summary>
public sealed record Technician(string Name, string KeyId, DateTime ExpiresUtc);

/// <summary>
/// Signing in as support with a challenge and a signed response, in place of
/// a password.
///
/// The application's support sign-in page shows <see cref="NewChallenge"/>.
/// The technician runs "support-tool code CHALLENGE", which signs it with
/// their own key and adds that key's certificate: their name, an expiry, and
/// the master key's signature over both. <see cref="Verify"/> checks the
/// certificate against the master public keys, then the signature over the
/// challenge. Nothing secret is in the application.
///
/// A challenge is good for ten minutes and for one try, right or wrong, so a
/// guess or a replayed code gets nowhere. Keep one verifier for the life of
/// the application (a singleton): it holds the challenges it handed out.
///
/// The byte layouts must match support-tool's Wire class exactly. Their
/// "foundation-support-" labels are part of the format, not a product name:
/// changing them would invalidate every key already issued.
/// </summary>
public sealed class SupportVerifier
{
    public static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(10);
    public const int ChallengeLength = 8;
    private const int MaxOutstanding = 500;
    // No 0/O, 1/I/L: it may be read out over the phone.
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private readonly ConcurrentDictionary<string, DateTime> _outstanding = new();
    private readonly string[] _masterKeys;
    private readonly HashSet<string> _revoked;
    private readonly string _appName;

    /// <summary>A verifier that trusts the company keys in <see cref="CompanyKeys"/>.</summary>
    /// <param name="appName">The application's name, used in messages.</param>
    public SupportVerifier(string appName)
        : this(appName, CompanyKeys.MasterPublicKeys, CompanyKeys.RevokedKeyIds) { }

    /// <summary>A verifier with its own keys, for tests or a separate master key.</summary>
    public SupportVerifier(string appName, IEnumerable<string> masterPublicKeys, IEnumerable<string>? revokedKeyIds = null)
    {
        _appName = string.IsNullOrWhiteSpace(appName) ? "this application" : appName;
        _masterKeys = masterPublicKeys.Where(k => !string.IsNullOrWhiteSpace(k)).ToArray();
        _revoked = new HashSet<string>(revokedKeyIds ?? [], StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>False when no master key is set, so no code can ever pass.</summary>
    public bool Configured => _masterKeys.Length > 0;

    /// <summary>A new challenge, formatted K7Q2-9F4M. Null when too many are
    /// already waiting (someone is hammering the page).</summary>
    public string? NewChallenge(DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        Purge(now);
        if (_outstanding.Count >= MaxOutstanding) return null;
        var chars = new char[ChallengeLength];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        var c = new string(chars);
        _outstanding[c] = now + ChallengeLifetime;
        return c[..4] + "-" + c[4..];
    }

    /// <summary>Upper case, letters and digits only: "k7q2 9f4m" and
    /// "K7Q2-9F4M" are the same challenge.</summary>
    public static string Normalize(string? s) =>
        new string((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>
    /// Checks a response code against the challenge it answers. The challenge
    /// is used up either way. Returns the technician, or null with a reason
    /// fit to show on the page in <paramref name="error"/>.
    /// </summary>
    public Technician? Verify(string? challenge, string? code, out string error, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var c = Normalize(challenge);
        if (!_outstanding.TryRemove(c, out var expires) || expires < now)
        {
            error = "That challenge has expired or was already used. Use the new one below.";
            return null;
        }
        if (!Configured)
        {
            error = $"Support sign-in is not set up in this build of {_appName} (no master key).";
            return null;
        }

        error = "That response code is not valid for this challenge.";
        Payload? p;
        try
        {
            var text = new string((code ?? "").Where(ch => !char.IsWhiteSpace(ch)).ToArray());
            if (!text.StartsWith("FST1-", StringComparison.Ordinal)) return null;
            var b64 = text[5..].Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            p = JsonSerializer.Deserialize<Payload>(Convert.FromBase64String(b64));
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
        if (p is not { v: 1 } || string.IsNullOrEmpty(p.id) || string.IsNullOrEmpty(p.t)
            || string.IsNullOrEmpty(p.p) || string.IsNullOrEmpty(p.c) || string.IsNullOrEmpty(p.s))
            return null;

        try
        {
            // 1. The technician's key was issued by one of the master keys.
            var cert = Encoding.UTF8.GetBytes($"foundation-support-cert-v1\n{p.id}\n{p.t}\n{p.i}\n{p.e}\n{p.p}");
            var certSig = Convert.FromBase64String(p.c);
            var issuedByUs = _masterKeys.Any(k =>
            {
                using var master = ECDsa.Create();
                master.ImportSubjectPublicKeyInfo(Convert.FromBase64String(k), out _);
                return master.VerifyData(cert, certSig, HashAlgorithmName.SHA256);
            });
            if (!issuedByUs) return null;

            // 2. Still in date and not revoked.
            var expiresUtc = DateTimeOffset.FromUnixTimeSeconds(p.e).UtcDateTime;
            if (expiresUtc < now)
            {
                error = $"{p.t}'s support key expired {expiresUtc:yyyy-MM-dd}. They need a new one.";
                return null;
            }
            if (_revoked.Contains(p.id))
            {
                error = $"{p.t}'s support key has been revoked.";
                return null;
            }

            // 3. That key signed this challenge.
            using var tech = ECDsa.Create();
            tech.ImportSubjectPublicKeyInfo(Convert.FromBase64String(p.p), out _);
            if (!tech.VerifyData(Encoding.UTF8.GetBytes($"foundation-support-code-v1\n{c}\n{p.id}"),
                    Convert.FromBase64String(p.s), HashAlgorithmName.SHA256))
                return null;

            error = "";
            return new Technician(p.t, p.id, expiresUtc);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private void Purge(DateTime now)
    {
        foreach (var kv in _outstanding)
            if (kv.Value < now) _outstanding.TryRemove(kv.Key, out _);
    }

    // Short names: they are what the tool writes.
    private sealed class Payload
    {
        public int v { get; set; }
        public string? id { get; set; }
        public string? t { get; set; }
        public long i { get; set; }
        public long e { get; set; }
        public string? p { get; set; }
        public string? c { get; set; }
        public string? s { get; set; }
    }
}
