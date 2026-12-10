namespace SupportSignIn;

/// <summary>
/// The company's revoked-key list, fetched from the web so a revocation reaches
/// every site within minutes instead of at its next deploy.
///
/// The list is a text file: a first line "# support-tool revoked keys v1", then
/// one key id per line, optionally followed by a note. Blank lines and lines
/// starting with # are ignored:
///
///   # support-tool revoked keys v1
///   0c7a580ff91c49c5   Jim Smith, left 2026-12-10
///
/// When the list can't be fetched (no internet, GitHub down), the last copy
/// that was fetched stays in force, from memory or from <c>cachePath</c> after
/// a restart. With no copy at all, only the built-in list applies: a site that
/// has never been online still lets support in.
/// </summary>
public sealed class RevocationList : IDisposable
{
    public const string Header = "# support-tool revoked keys v1";

    private readonly Uri _url;
    private readonly string? _cachePath;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly Action<string>? _log;
    private readonly CancellationTokenSource _stop = new();
    private volatile HashSet<string> _ids = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>When the list was last fetched, or null if never (a cached copy
    /// loaded at startup doesn't count).</summary>
    public DateTime? LastFetchedUtc { get; private set; }

    /// <summary>Why the last fetch failed, or null if it worked.</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Starts fetching at once and then every <paramref name="refresh"/>
    /// (null: no background refresh; call <see cref="RefreshAsync"/> yourself).
    /// </summary>
    public RevocationList(Uri url, TimeSpan? refresh, string? cachePath = null,
        HttpClient? http = null, Action<string>? log = null)
    {
        _url = url;
        _cachePath = cachePath;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _ownsHttp = http == null;
        _log = log;
        LoadCache();
        if (refresh is { } every)
            _ = RunAsync(every, _stop.Token);
    }

    /// <summary>True if the last list seen revokes this key id.</summary>
    public bool Contains(string keyId) => _ids.Contains(keyId);

    /// <summary>The ids currently revoked by the online list.</summary>
    public IReadOnlyCollection<string> Ids => _ids;

    /// <summary>Fetches the list now. Returns false, keeping the previous
    /// list, when it can't be fetched or doesn't look like the list.</summary>
    public async Task<bool> RefreshAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(_url, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var ids = Parse(text) ?? throw new FormatException("the response is not a revoked-key list");
            _ids = ids;
            LastFetchedUtc = DateTime.UtcNow;
            LastError = null;
            SaveCache(text);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or IOException)
        {
            if (ct.IsCancellationRequested) throw;
            if (LastError == null)
                _log?.Invoke($"Revoked-key list not fetched from {_url} ({ex.Message}); keeping the last copy ({_ids.Count} revoked).");
            LastError = ex.Message;
            return false;
        }
    }

    /// <summary>The ids in a list, or null if the text isn't one.</summary>
    public static HashSet<string>? Parse(string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        if (lines.Length == 0 || lines[0].Trim() != Header) return null;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in lines.Skip(1))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var id = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0];
            if (id.Length == 16 && id.All(Uri.IsHexDigit)) ids.Add(id);
        }
        return ids;
    }

    private async Task RunAsync(TimeSpan every, CancellationToken ct)
    {
        try
        {
            await RefreshAsync(ct).ConfigureAwait(false);
            using var timer = new PeriodicTimer(every);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                await RefreshAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }

    private void LoadCache()
    {
        if (_cachePath == null || !File.Exists(_cachePath)) return;
        try
        {
            if (Parse(File.ReadAllText(_cachePath)) is { } ids) _ids = ids;
        }
        catch (IOException) { }
    }

    private void SaveCache(string text)
    {
        if (_cachePath == null) return;
        try
        {
            var tmp = _cachePath + ".tmp";
            File.WriteAllText(tmp, text);
            File.Move(tmp, _cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"Revoked-key list not saved to {_cachePath}: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        if (_ownsHttp) _http.Dispose();
    }
}
