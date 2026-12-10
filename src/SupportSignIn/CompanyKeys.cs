namespace SupportSignIn;

/// <summary>
/// The company's support keys, shared by every application that accepts
/// support-tool codes. Only public halves live here: the master private key
/// stays with whoever manages support access, and each technician holds their
/// own key, signed by it.
///
/// One master key serves every application, so one technician key works
/// everywhere. Revoking a key here takes effect in each application once it
/// is rebuilt with this version.
/// </summary>
public static class CompanyKeys
{
    /// <summary>Where technicians get support-tool and how to use it.</summary>
    public const string ToolUrl = "https://github.com/GTMichelli-Dev/support-tool";

    /// <summary>
    /// Master public keys (base64 SubjectPublicKeyInfo, as "support-tool init"
    /// prints them). A technician key signed by any of these is accepted.
    /// More than one lets a new master key be rolled in before the old one is
    /// dropped.
    /// </summary>
    public static readonly IReadOnlyList<string> MasterPublicKeys = new[]
    {
        // Created 2026-12-09 with support-tool init. The private half is backed up
        // in the company Google Drive; it is never in this repository.
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEFgNk3eT/fo48x/Djf9q4xI4PSJzySfET7GlkgKiM4bdUEqkf42x2b+Afs41BZPJ+YwstvrY68sAB5PMaeNZTkQ==",
    };

    /// <summary>Technician key ids refused before they expire: a lost laptop,
    /// someone who left. "support-tool info" shows a key's id.</summary>
    public static readonly IReadOnlyCollection<string> RevokedKeyIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
    };
}
