using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SupportTool;

/// <summary>
/// Makes the one-time codes a technician uses to sign in as support to any
/// company application that uses the SupportSignIn library, as
/// "support". See README.md for the whole picture.
///
///   init       create the company master key (once, by whoever runs support)
///   issue      give a technician their own key, signed by the master key
///   install    put a key you were given where "code" looks for it
///   code       answer the challenge an application's login page shows
///   info       show whose key this is and when it expires
///   passphrase change the passphrase on your key
///   remove     delete the installed key from this computer
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            // Double-clicked, or run with nothing after it: the menu. Piped
            // or scripted with no command: the usage text, as before.
            if (args.Length == 0 && !Console.IsInputRedirected)
                return Menu.Run();
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                Usage();
                return args.Length == 0 ? 1 : 0;
            }
            var rest = args.Skip(1).ToArray();
            return args[0].ToLowerInvariant() switch
            {
                "init" => Commands.Init(new Args(rest)),
                "issue" => Commands.Issue(new Args(rest)),
                "install" => Commands.Install(new Args(rest)),
                "code" => Commands.Code(new Args(rest)),
                "info" => Commands.Info(new Args(rest)),
                "passphrase" => Commands.Passphrase(new Args(rest)),
                "remove" => Commands.Remove(new Args(rest)),
                "version" or "--version" => Version(),
                _ => Unknown(args[0])
            };
        }
        catch (ToolException ex)
        {
            Console.Error.WriteLine("Error: " + ex.Message);
            return 1;
        }
        catch (CryptographicException)
        {
            Console.Error.WriteLine("Error: wrong passphrase, or the key file is damaged.");
            return 1;
        }
    }

    private static int Version()
    {
        Console.WriteLine("support-tool " + AppVersion);
        return 0;
    }

    public static string AppVersion =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    private static int Unknown(string cmd)
    {
        Console.Error.WriteLine($"Unknown command '{cmd}'.");
        Usage();
        return 1;
    }

    private static void Usage()
    {
        Console.WriteLine($"""
            support-tool {AppVersion}: support sign-in codes for company applications

            Run support-tool with nothing after it (or double-click it) for a menu.

            Technicians:
              support-tool code <CHALLENGE>          Answer the challenge on an application's login page.
                                                    The code is printed (and copied to the clipboard on Windows).
              support-tool install <file.fstkey>     Save the key you were given as your default key.
              support-tool info                      Show whose key this is and when it expires.
              support-tool passphrase                Change your key's passphrase.
              support-tool remove [--yes]            Delete your key from this computer.

            Whoever manages support access:
              support-tool init                      Create the company master key (once).
              support-tool issue --tech "Jim Smith" [--days 30]
                                                    Make a key for a technician, signed by the master key.

            Options:
              --key <file>      The technician key to use (default: {Paths.DefaultKey})
              --master <file>   The master key to use      (default: {Paths.DefaultMaster})
              --out <file>      Where to write a new key
              --no-copy         Don't copy the code to the clipboard

            Passphrases are asked for at the prompt. For scripts, set
            SUPPORT_TOOL_PASSPHRASE (and SUPPORT_TOOL_NEW_PASSPHRASE when a new one is set).
            """);
    }
}

public sealed class ToolException(string message) : Exception(message);

/// <summary>
/// The numbered menu shown when support-tool is double-clicked or run with
/// no command. Each choice runs the same command the command line does.
/// </summary>
public static class Menu
{
    public static int Run()
    {
        while (true)
        {
            Console.Clear();
            Console.WriteLine($"Support Tool {Program.AppVersion}");
            Console.WriteLine(Commands.KeySummary());
            Console.WriteLine();
            Console.WriteLine("  1  Make a sign-in code");
            Console.WriteLine("  2  Install a key file");
            Console.WriteLine("  3  Show my key");
            Console.WriteLine("  4  Change my passphrase");
            Console.WriteLine("  5  Remove my key from this PC");
            var canIssue = File.Exists(Paths.DefaultMaster);
            if (canIssue) Console.WriteLine("  6  Create a key for a technician");
            Console.WriteLine("  Q  Quit");
            Console.WriteLine();
            var choice = Prompt.Line("Choose: ").Trim().ToUpperInvariant();

            Func<int>? action = choice switch
            {
                "1" => () => Commands.Code(new Args([])),
                "2" => InstallKey,
                "3" => () => Commands.Info(new Args([])),
                "4" => () => Commands.Passphrase(new Args([])),
                "5" => () => Commands.Remove(new Args([])),
                "6" when canIssue => IssueKey,
                "Q" or "" => null,
                _ => () => { Console.WriteLine($"'{choice}' isn't one of the choices."); return 1; }
            };
            if (action == null) return 0;

            Console.WriteLine();
            try { action(); }
            catch (ToolException ex) { Console.WriteLine("Error: " + ex.Message); }
            catch (CryptographicException) { Console.WriteLine("Error: wrong passphrase, or the key file is damaged."); }
            Console.WriteLine();
            Prompt.Line("Press Enter to go back to the menu.");
        }
    }

    private static int InstallKey()
    {
        var found = new[]
            {
                Environment.CurrentDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
            }
            .Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*.fstkey"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        string? path = null;
        if (found.Count > 0)
        {
            Console.WriteLine("Key files found:");
            for (var i = 0; i < found.Count; i++) Console.WriteLine($"  {i + 1}  {found[i]}");
            Console.WriteLine();
            var pick = Prompt.Line("Number of your key, or drag the file into this window and press Enter: ").Trim();
            if (int.TryParse(pick, out var n) && n >= 1 && n <= found.Count) path = found[n - 1];
            else if (pick.Length > 0) path = pick;
        }
        else
        {
            path = Prompt.Line("Drag your .fstkey file into this window and press Enter (or type its path): ").Trim();
        }
        path = path?.Trim().Trim('"');
        if (string.IsNullOrEmpty(path)) throw new ToolException("No key file given.");
        return Commands.Install(new Args([path]));
    }

    private static int IssueKey()
    {
        var tech = Prompt.Line("Technician's full name: ").Trim();
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        var args = new List<string> { "--tech", tech };
        if (Directory.Exists(desktop)) args.AddRange(["--out", Path.Combine(desktop, Commands.Slug(tech) + ".fstkey")]);
        return Commands.Issue(new Args([.. args]));
    }
}

/// <summary>--name value options and bare words, in order.</summary>
public sealed class Args
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Words { get; } = new();

    public Args(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith("--"))
            {
                var name = a[2..];
                if (name is "no-copy" or "force" or "yes") { _options[name] = "true"; continue; }
                if (i + 1 >= args.Length) throw new ToolException($"{a} needs a value.");
                _options[name] = args[++i];
            }
            else Words.Add(a);
        }
    }

    public string? Get(string name) => _options.TryGetValue(name, out var v) ? v : null;
    public bool Has(string name) => _options.ContainsKey(name);
}

public static class Paths
{
    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".support-tool");
    public static string DefaultKey => Path.Combine(Folder, "credential.fstkey");
    public static string DefaultMaster => Path.Combine(Folder, "master.fstmaster");
}

public static class Commands
{
    private const string MasterFormat = "foundation-support-master-v1";
    private const string KeyFormat = "foundation-support-key-v1";
    public const int DefaultDays = 30;
    private const int MaxDays = 366;

    public static int Init(Args a)
    {
        var path = a.Get("out") ?? a.Get("master") ?? Paths.DefaultMaster;
        if (File.Exists(path) && !a.Has("force"))
            throw new ToolException($"{path} already exists. A new master key locks out every technician key issued so far, " +
                                    "and applications only trust the master keys built into them. Pass --force if you really mean it.");

        Console.WriteLine("Creating the company master key. Choose a strong passphrase: it is the only thing");
        Console.WriteLine("protecting the key that can let anyone into every company application.");
        var pass = Prompt.NewPassphrase("SUPPORT_TOOL_PASSPHRASE");

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var file = new JsonObject
        {
            ["format"] = MasterFormat,
            ["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["publicKey"] = publicKey,
            ["privateKey"] = key.ExportEncryptedPkcs8PrivateKeyPem(pass, Pbe)
        };
        Write(path, file);

        Console.WriteLine();
        Console.WriteLine($"Master key written to {path}");
        Console.WriteLine("Back this file up somewhere safe (the company password vault) and remember the passphrase.");
        Console.WriteLine("Without it no new technician keys can be issued.");
        Console.WriteLine();
        Console.WriteLine("Public key - this goes into SupportSignIn (src/SupportSignIn/CompanyKeys.cs, MasterPublicKeys):");
        Console.WriteLine(publicKey);
        return 0;
    }

    public static int Issue(Args a)
    {
        var tech = (a.Get("tech") ?? a.Words.FirstOrDefault() ?? "").Trim();
        if (tech.Length == 0) throw new ToolException("Say who the key is for: --tech \"Jim Smith\".");
        if (tech.Length > 60 || tech.Any(char.IsControl)) throw new ToolException("The technician's name must be one line of at most 60 characters.");

        int days;
        if (a.Get("days") is { } d)
        {
            if (!int.TryParse(d, out days) || days < 1 || days > MaxDays)
                throw new ToolException($"--days must be a whole number from 1 to {MaxDays}.");
        }
        else days = AskDays();

        var masterPath = a.Get("master") ?? Paths.DefaultMaster;
        var master = Read(masterPath, MasterFormat, "master key");
        Console.WriteLine($"Master key: {masterPath}");
        var masterPass = Prompt.Passphrase("Master key passphrase: ", "SUPPORT_TOOL_PASSPHRASE");
        using var masterKey = ECDsa.Create();
        masterKey.ImportFromEncryptedPem(Str(master, "privateKey"), masterPass);

        Console.WriteLine($"Now a passphrase for {tech}'s key. Give it to {tech} separately from the file.");
        var techPass = Prompt.NewPassphrase("SUPPORT_TOOL_NEW_PASSPHRASE");

        using var techKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var keyId = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var issued = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var expires = DateTimeOffset.UtcNow.AddDays(days).ToUnixTimeSeconds();
        var techPublic = Convert.ToBase64String(techKey.ExportSubjectPublicKeyInfo());
        var certSig = masterKey.SignData(Wire.CertBytes(keyId, tech, issued, expires, techPublic), HashAlgorithmName.SHA256);

        var file = new JsonObject
        {
            ["format"] = KeyFormat,
            ["keyId"] = keyId,
            ["tech"] = tech,
            ["issued"] = issued,
            ["expires"] = expires,
            ["publicKey"] = techPublic,
            ["certSignature"] = Convert.ToBase64String(certSig),
            ["privateKey"] = techKey.ExportEncryptedPkcs8PrivateKeyPem(techPass, Pbe)
        };
        var outPath = a.Get("out") ?? Path.Combine(Environment.CurrentDirectory, Slug(tech) + ".fstkey");
        if (File.Exists(outPath) && !a.Has("force")) throw new ToolException($"{outPath} already exists. Pass --out or --force.");
        Write(outPath, file);

        Console.WriteLine();
        Console.WriteLine($"Key for {tech} (id {keyId}), good until {Local(expires)}.");
        Console.WriteLine($"Written to {outPath}");
        Console.WriteLine($"Send {tech} the file, and the passphrase another way (phone, not the same email).");
        Console.WriteLine($"They run: support-tool install \"{Path.GetFileName(outPath)}\"");
        return 0;
    }

    /// <summary>The key's lifetime when --days isn't given: asked at the
    /// prompt (Enter for the default), or the default when scripted.</summary>
    private static int AskDays()
    {
        if (Console.IsInputRedirected || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SUPPORT_TOOL_PASSPHRASE")))
            return DefaultDays;
        while (true)
        {
            var answer = Prompt.Line($"Days the key lasts, 1 to {MaxDays} [{DefaultDays}]: ").Trim();
            if (answer.Length == 0) return DefaultDays;
            if (int.TryParse(answer, out var n) && n >= 1 && n <= MaxDays) return n;
            Console.WriteLine($"Type a whole number from 1 to {MaxDays}, or press Enter for {DefaultDays}.");
        }
    }

    public static int Install(Args a)
    {
        var from = a.Words.FirstOrDefault() ?? throw new ToolException("Which file? support-tool install <file.fstkey>");
        var file = Read(from, KeyFormat, "technician key");
        var to = a.Get("key") ?? Paths.DefaultKey;
        if (Path.GetFullPath(from) != Path.GetFullPath(to))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(to))!);
            File.Copy(from, to, overwrite: true);
            Lock(to);
        }
        Console.WriteLine($"Installed {Str(file, "tech")}'s key to {to}, good until {Local(Num(file, "expires"))}.");
        Console.WriteLine($"You can delete {from} now.");
        return 0;
    }

    /// <summary>One line for the menu: whose key is installed and until when.</summary>
    public static string KeySummary()
    {
        try
        {
            if (!File.Exists(Paths.DefaultKey)) return "No key installed yet: choose 2 to install the key you were given.";
            var file = Read(Paths.DefaultKey, KeyFormat, "technician key");
            var expires = Num(file, "expires");
            return expires < DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                ? $"Key: {Str(file, "tech")}, EXPIRED {Local(expires)}. Ask for a new one."
                : $"Key: {Str(file, "tech")}, good until {Local(expires)}.";
        }
        catch (Exception ex) when (ex is ToolException or IOException or InvalidOperationException)
        {
            return "The installed key can't be read: " + ex.Message;
        }
    }

    public static int Remove(Args a)
    {
        var path = a.Get("key") ?? Paths.DefaultKey;
        if (!File.Exists(path)) throw new ToolException($"No key installed at {path}.");
        var who = "this";
        try { who = Str(Read(path, KeyFormat, "technician key"), "tech") + "'s"; } catch (Exception) { }
        if (!a.Has("yes"))
        {
            Console.WriteLine($"This deletes {who} key from this computer ({path}).");
            Console.WriteLine("Codes can't be made on this PC afterwards until a key is installed again.");
            if (!Prompt.Line("Type YES to delete it: ").Trim().Equals("YES", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("Nothing deleted.");
                return 1;
            }
        }
        File.Delete(path);
        Console.WriteLine($"Deleted {who} key.");
        return 0;
    }

    public static int Info(Args a)
    {
        var path = a.Get("key") ?? Paths.DefaultKey;
        var file = Read(path, KeyFormat, "technician key");
        var expires = Num(file, "expires");
        Console.WriteLine($"Key file:   {path}");
        Console.WriteLine($"Technician: {Str(file, "tech")}");
        Console.WriteLine($"Key id:     {Str(file, "keyId")}");
        Console.WriteLine($"Issued:     {Local(Num(file, "issued"))}");
        Console.WriteLine($"Expires:    {Local(expires)}{(expires < DateTimeOffset.UtcNow.ToUnixTimeSeconds() ? "  (EXPIRED)" : "")}");
        return 0;
    }

    public static int Passphrase(Args a)
    {
        var path = a.Get("key") ?? Paths.DefaultKey;
        var file = Read(path, KeyFormat, "technician key");
        var old = Prompt.Passphrase("Current passphrase: ", "SUPPORT_TOOL_PASSPHRASE");
        using var key = ECDsa.Create();
        key.ImportFromEncryptedPem(Str(file, "privateKey"), old);
        var pass = Prompt.NewPassphrase("SUPPORT_TOOL_NEW_PASSPHRASE");
        file["privateKey"] = key.ExportEncryptedPkcs8PrivateKeyPem(pass, Pbe);
        Write(path, file);
        Console.WriteLine("Passphrase changed.");
        return 0;
    }

    public static int Code(Args a)
    {
        var raw = a.Words.Count > 0 ? string.Join("", a.Words) : Prompt.Line("Challenge shown on the login page: ");
        var challenge = Wire.NormalizeChallenge(raw);
        if (challenge.Length != Wire.ChallengeLength)
            throw new ToolException($"A challenge is {Wire.ChallengeLength} letters and numbers, like K7Q2-9F4M. Got '{raw}'.");

        var path = a.Get("key") ?? Paths.DefaultKey;
        var file = Read(path, KeyFormat, "technician key");
        var expires = Num(file, "expires");
        if (expires < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new ToolException($"This key expired {Local(expires)}. Ask for a new one.");

        var pass = Prompt.Passphrase($"Passphrase for {Str(file, "tech")}'s key: ", "SUPPORT_TOOL_PASSPHRASE");
        using var key = ECDsa.Create();
        key.ImportFromEncryptedPem(Str(file, "privateKey"), pass);

        var keyId = Str(file, "keyId");
        var sig = key.SignData(Wire.CodeBytes(challenge, keyId), HashAlgorithmName.SHA256);
        var code = Wire.EncodeCode(new JsonObject
        {
            ["v"] = 1,
            ["id"] = keyId,
            ["t"] = Str(file, "tech"),
            ["i"] = Num(file, "issued"),
            ["e"] = expires,
            ["p"] = Str(file, "publicKey"),
            ["c"] = Str(file, "certSignature"),
            ["s"] = Convert.ToBase64String(sig)
        });

        Console.WriteLine();
        Console.WriteLine(code);
        Console.WriteLine();
        if (!a.Has("no-copy") && Clipboard.TryCopy(code))
            Console.WriteLine("Copied to the clipboard. Paste it into the Response code box on the login page.");
        else
            Console.WriteLine("Paste this into the Response code box on the login page.");
        Console.WriteLine($"It works once, for challenge {Wire.FormatChallenge(challenge)}, within 10 minutes of it appearing.");
        return 0;
    }

    // ---- files ----------------------------------------------------------

    // 600k PBKDF2 rounds: a second or so to unlock, slow to brute-force.
    private static readonly PbeParameters Pbe = new(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);

    private static JsonObject Read(string path, string format, string what)
    {
        if (!File.Exists(path))
            throw new ToolException(what == "master key"
                ? $"No master key at {path}. Run 'support-tool init' first, or pass --master <file>."
                : $"No {what} at {path}. Run 'support-tool install <file.fstkey>' with the key you were given, or pass --key <file>.");
        JsonObject? obj;
        try { obj = JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
        catch (JsonException) { obj = null; }
        if (obj == null || obj["format"]?.GetValue<string>() != format)
            throw new ToolException($"{path} is not a {what} file.");
        return obj;
    }

    private static void Write(string path, JsonObject obj)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Lock(path);
    }

    /// <summary>Owner-only on Linux and macOS. Windows profile folders are
    /// already private to the user.</summary>
    private static void Lock(string path)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private static string Str(JsonObject o, string name) =>
        o[name]?.GetValue<string>() ?? throw new ToolException($"The key file is missing '{name}'.");

    private static long Num(JsonObject o, string name) =>
        o[name]?.GetValue<long>() ?? throw new ToolException($"The key file is missing '{name}'.");

    private static string Local(long unix) =>
        DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    public static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.ToLowerInvariant())
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '-');
        return string.Join('-', sb.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
    }
}

/// <summary>
/// What goes over the wire. SupportSignIn's SupportVerifier checks
/// exactly these bytes, so a change here is a change there.
/// </summary>
public static class Wire
{
    public const int ChallengeLength = 8;
    public const string CodePrefix = "FST1-";

    public static byte[] CertBytes(string keyId, string tech, long issued, long expires, string publicKey) =>
        Encoding.UTF8.GetBytes($"foundation-support-cert-v1\n{keyId}\n{tech}\n{issued}\n{expires}\n{publicKey}");

    public static byte[] CodeBytes(string challenge, string keyId) =>
        Encoding.UTF8.GetBytes($"foundation-support-code-v1\n{challenge}\n{keyId}");

    /// <summary>Upper case, letters and digits only: "k7q2 9f4m" and
    /// "K7Q2-9F4M" are the same challenge.</summary>
    public static string NormalizeChallenge(string s) =>
        new string(s.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    // Plain '+' rather than + in the base64 fields: a shorter code to paste.
    private static readonly JsonSerializerOptions Compact =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string FormatChallenge(string c) => c.Length == 8 ? c[..4] + "-" + c[4..] : c;

    public static string EncodeCode(JsonObject o) =>
        CodePrefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(o.ToJsonString(Compact)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public static class Prompt
{
    public static string Line(string label)
    {
        Console.Write(label);
        return Console.ReadLine() ?? "";
    }

    public static string Passphrase(string label, string envName)
    {
        var env = envName.Length > 0 ? Environment.GetEnvironmentVariable(envName) : null;
        if (!string.IsNullOrEmpty(env)) return env;
        Console.Write(label);
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var sb = new StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; continue; }
            if (!char.IsControl(k.KeyChar)) sb.Append(k.KeyChar);
        }
        Console.WriteLine();
        return sb.ToString();
    }

    public static string NewPassphrase(string envName)
    {
        var env = Environment.GetEnvironmentVariable(envName);
        if (!string.IsNullOrEmpty(env))
        {
            if (env.Length < 12) throw new ToolException($"{envName} must be at least 12 characters.");
            return env;
        }
        while (true)
        {
            var a = Passphrase("New passphrase (12+ characters): ", "");
            if (a.Length < 12) { Console.WriteLine("Too short - at least 12 characters."); continue; }
            var b = Passphrase("Type it again: ", "");
            if (a == b) return a;
            Console.WriteLine("Those don't match. Try again.");
        }
    }
}

public static class Clipboard
{
    public static bool TryCopy(string text)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var p = Process.Start(new ProcessStartInfo("clip.exe")
            {
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p == null) return false;
            p.StandardInput.Write(text);
            p.StandardInput.Close();
            p.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }
}
