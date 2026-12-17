using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikuSB.Util;

namespace MikuSB.Net;

/// <summary>
///     One asset attached to a GitHub release, as returned by the releases API.
/// </summary>
public sealed class GitHubAsset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("browser_download_url")]
    public string DownloadUrl { get; set; } = "";

    [JsonPropertyName("size")]
    public long Size { get; set; }
}

/// <summary>
///     The subset of a GitHub release this server cares about.
/// </summary>
public sealed class GitHubRelease
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("body")]
    public string Body { get; set; } = "";

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("published_at")]
    public DateTimeOffset? PublishedAt { get; set; }

    [JsonPropertyName("assets")]
    public List<GitHubAsset> Assets { get; set; } = [];
}

public enum GitHubDownloadFailure
{
    /// <summary>The attempt never produced an HTTP response inside the header budget.</summary>
    NoResponse,

    /// <summary>The body stopped moving for a whole progress window.</summary>
    Stalled,

    /// <summary>The overall per-source deadline expired.</summary>
    TimedOut,

    /// <summary>The source answered with a non-success status.</summary>
    Http,

    /// <summary>The source answered 200 but sent no bytes.</summary>
    Empty,

    /// <summary>Anything else (DNS, TLS, socket).</summary>
    Other
}

/// <summary>
///     Carries the reason a single download source was dropped, so the caller can keep its own
///     localized wording instead of parsing exception messages.
/// </summary>
public sealed class GitHubDownloadException : Exception
{
    public GitHubDownloadException(GitHubDownloadFailure failure, string host, string message, Exception? inner = null)
        : base(message, inner)
    {
        Failure = failure;
        Host = host;
    }

    public GitHubDownloadFailure Failure { get; }
    public string Host { get; }
}

/// <summary>
///     What one source delivered before it was dropped. The slow-network fallback ranks these by
///     <see cref="Completion" /> rather than raw speed, because a source that sprints for three seconds
///     and then dies is worse than one that keeps moving slowly for the whole window.
/// </summary>
public sealed class SourceProbe
{
    public SourceProbe(string candidate, bool isMirror)
    {
        Candidate = candidate;
        Host = new Uri(candidate).Host;
        IsMirror = isMirror;
    }

    public string Candidate { get; }
    public string Host { get; }
    public bool IsMirror { get; }

    /// <summary>Bytes on disk when the attempt ended (whole file when <see cref="Succeeded" />).</summary>
    public long Bytes { get; set; }

    /// <summary>Length announced by the source, 0 when it did not say.</summary>
    public long TotalBytes { get; set; }

    /// <summary>How long the attempt ran before it was dropped.</summary>
    public TimeSpan Elapsed { get; set; }

    public bool Succeeded { get; set; }

    /// <summary>Share of the file this source completed, 0 when the length is unknown.</summary>
    public double Completion => TotalBytes > 0 ? Math.Min(1d, (double)Bytes / TotalBytes) : 0d;

    public double BytesPerSecond
    {
        get
        {
            var seconds = Elapsed.TotalSeconds;
            return seconds > 0.05 ? Bytes / seconds : 0d;
        }
    }
}

/// <summary>
///     Everything the download loop needs to report back. Callbacks are optional: the caller decides
///     how a mirror attempt or a progress tick should be phrased.
/// </summary>
public sealed class GitHubDownloadOptions
{
    public int TimeoutSeconds { get; init; } = 300;
    public int HeaderTimeoutSeconds { get; init; } = 10;
    public int WindowSeconds { get; init; } = 10;
    public long WindowBytes { get; init; } = 1024 * 1024;
    public int DirectAttempts { get; init; } = 1;

    /// <summary>
    ///     Whether to use <c>aria2c</c> for segmented multi-thread downloads when available. Defaults to
    ///     true; tiny checksum/metadata downloads can set this to false to avoid spawning a subprocess.
    /// </summary>
    public bool UseAria2 { get; init; } = true;

    /// <summary>
    ///     Number of concurrent connections/splits per server passed to <c>aria2c</c> (<c>-x</c>/<c>-s</c>).
    ///     Defaults to 3; overridable with <c>MIKUSB_ARIA2_THREADS</c>.
    /// </summary>
    public int Aria2Threads { get; init; } = Aria2Downloader.DefaultThreads;

    /// <summary>
    ///     When every source misses <see cref="WindowBytes" /> inside one window, keep the source that
    ///     got furthest instead of failing. A 40 KB/s mirror still delivers the file, only later, and
    ///     the caller can tell the user why. Turn it off for callers that would rather give up than crawl.
    /// </summary>
    public bool SlowSourceFallback { get; init; } = true;

    /// <summary>(host, bytes, totalBytes, bytesPerSecond) once the fallback picked a source under the floor.</summary>
    public Action<string, long, long, double>? OnSlowSource { get; init; }

    /// <summary>(host, isMirror, index, total) before an attempt starts.</summary>
    public Action<string, bool, int, int>? OnAttempt { get; init; }

    /// <summary>(host, bytes, totalBytes) roughly every two seconds; total is 0 when unknown.</summary>
    public Action<string, long, long>? OnProgress { get; init; }

    /// <summary>(host, reason) when a source is dropped.</summary>
    public Action<string, string>? OnAttemptFailed { get; init; }

    /// <summary>(host, isMirror) once a source delivered the whole file.</summary>
    public Action<string, bool>? OnSucceeded { get; init; }

    /// <summary>
    ///     (sourceName, nodeCount, attributionUrl) when built-in mirrors are exhausted or below the speed
    ///     floor and the download switches to dynamic fallback nodes (e.g. MirrorHub).
    /// </summary>
    public Action<string, int, string>? OnMirrorFallback { get; init; }
}

/// <summary>
///     The single place that talks to GitHub. Release lookups, the resource archive, the patch DLL and
///     the in-game console bundle all go through here, so the mirror list and the stall watchdog apply
///     everywhere instead of only to whichever downloads happened to grow their own copy.
/// </summary>
public static class GitHubApi
{
    public const string MirrorHubName = "MirrorHub";
    public const string MirrorHubAttributionUrl = "https://github.com/mihsian77/MirrorHub";

    private static readonly Logger Logger = new("GitHub");
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly Lazy<string[]> LazyMirrors = new(ResolveMirrors);
    private static readonly SemaphoreSlim MirrorHubGate = new(1, 1);
    private static readonly TimeSpan MirrorHubSuccessCacheTtl = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan MirrorHubFailureCacheTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MirrorHubAttemptTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MirrorHubOverallTimeout = TimeSpan.FromSeconds(25);
    private static MirrorHubCacheEntry? _mirrorHubCache;

    /// <summary>
    ///     Reverse proxies that serve <c>https://&lt;mirror&gt;/https://github.com/...</c> verbatim.
    ///     Override with <c>MIKUSB_GITHUB_MIRRORS</c> (semicolon separated); the older
    ///     <c>MIKUSB_RESOURCE_MIRRORS</c> name still works so existing deployments keep their list.
    /// </summary>
    public static IReadOnlyList<string> Mirrors => LazyMirrors.Value;

    /// <summary>
    ///     Whether dynamic MirrorHub fallback is enabled after the built-in mirrors fail or miss the
    ///     speed floor. Enabled by default; disable with <c>MIKUSB_MIRRORHUB_ENABLED=0</c>.
    /// </summary>
    public static bool IsMirrorHubFallbackEnabled
    {
        get
        {
            var raw = Environment.GetEnvironmentVariable("MIKUSB_MIRRORHUB_ENABLED")?.Trim();
            if (string.IsNullOrEmpty(raw))
                return true;

            return !raw.Equals("0", StringComparison.OrdinalIgnoreCase)
                   && !raw.Equals("false", StringComparison.OrdinalIgnoreCase)
                   && !raw.Equals("no", StringComparison.OrdinalIgnoreCase)
                   && !raw.Equals("off", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    ///     api.github.com, unchanged. The release lookup is only a fallback for repositories we do not
    ///     control (the in-game console bundle); our own update check reads version.txt instead, which
    ///     needs no API quota and no token.
    /// </summary>
    private const string ApiBaseUrl = "https://api.github.com";

    public static HttpClient CreateClient(string productName)
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(productName, BuildVersion.Current));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>
    ///     The direct URL first (when <paramref name="directAttempts" /> is 1), then every mirror, which
    ///     is exactly the order the download loop walks.
    /// </summary>
    public static List<string> Candidates(string url, int directAttempts = 1)
    {
        var candidates = new List<string>(Math.Max(0, directAttempts) + Mirrors.Count);
        for (var attempt = 0; attempt < directAttempts; attempt++)
            candidates.Add(url);

        foreach (var mirror in Mirrors)
            candidates.Add(mirror + url);

        return candidates;
    }

    /// <summary>
    ///     Latest published release, or null when no source could answer. A 404/401/403 is reported through
    ///     <paramref name="onUnavailable" /> but does <b>not</b> end the search: the mirrors are independent
    ///     HTTP proxies, not replicas of one answer — measured 2026-11, 8 of the 10 default mirrors answer
    ///     403/404 for this API path while 2 answer 200. Stopping at the first refusal is why a rate-limited
    ///     direct call (403, unauthenticated quota is 60/h per IP) used to fail the whole lookup.
    /// </summary>
    public static Task<GitHubRelease?> GetLatestReleaseAsync(
        string owner,
        string repository,
        HttpClient client,
        TimeSpan timeout,
        Action<string, string>? onUnavailable = null,
        Action<string, string>? onSourceFailed = null,
        CancellationToken cancellationToken = default) =>
        GetReleaseByApiPathAsync(
            owner,
            repository,
            $"{ApiBaseUrl}/repos/{owner}/{repository}/releases/latest",
            "latest release",
            client,
            timeout,
            onUnavailable,
            onSourceFailed,
            cancellationToken);

    /// <summary>
    ///     Fetches release metadata for a specific <paramref name="tag" /> using the same mirror pool
    ///     fallback as <see cref="GetLatestReleaseAsync" />.
    /// </summary>
    public static Task<GitHubRelease?> GetReleaseByTagAsync(
        string owner,
        string repository,
        string tag,
        HttpClient client,
        TimeSpan timeout,
        Action<string, string>? onUnavailable = null,
        Action<string, string>? onSourceFailed = null,
        CancellationToken cancellationToken = default) =>
        GetReleaseByApiPathAsync(
            owner,
            repository,
            $"{ApiBaseUrl}/repos/{owner}/{repository}/releases/tags/{Uri.EscapeDataString(tag)}",
            $"release '{tag}'",
            client,
            timeout,
            onUnavailable,
            onSourceFailed,
            cancellationToken);

    private static async Task<GitHubRelease?> GetReleaseByApiPathAsync(
        string owner,
        string repository,
        string apiUrl,
        string releaseLabel,
        HttpClient client,
        TimeSpan timeout,
        Action<string, string>? onUnavailable,
        Action<string, string>? onSourceFailed,
        CancellationToken cancellationToken)
    {
        var refusals = 0;
        var lastRefusal = "";

        async Task<GitHubRelease?> TryCandidatesAsync(IEnumerable<string> urls)
        {
            foreach (var candidate in urls)
            {
                var host = new Uri(candidate).Host;
                try
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeoutCts.CancelAfter(timeout);
                    using var response = await client.GetAsync(candidate, timeoutCts.Token);

                    if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized
                        or HttpStatusCode.Forbidden)
                    {
                        // This host's answer says nothing about the next one: try it before giving up.
                        refusals++;
                        lastRefusal = $"{host} {response.StatusCode}";
                        onUnavailable?.Invoke(host, response.StatusCode.ToString());
                        continue;
                    }

                    response.EnsureSuccessStatusCode();
                    await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
                    var release = await JsonSerializer.DeserializeAsync<GitHubRelease>(stream, JsonOptions, timeoutCts.Token);
                    if (release != null)
                        return release;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    onSourceFailed?.Invoke(host, ex.Message);
                }
            }

            return null;
        }

        var found = await TryCandidatesAsync(Candidates(apiUrl));
        if (found != null)
            return found;

        var fallbackMirrors = await ResolveFallbackMirrorsAsync(apiUrl, client, cancellationToken);
        if (fallbackMirrors.Count > 0)
        {
            Logger.Warn(
                $"Built-in mirrors could not query {owner}/{repository}'s {releaseLabel}; "
                + $"trying {fallbackMirrors.Count} dynamic node(s) from {MirrorHubName} ({MirrorHubAttributionUrl}).");
            found = await TryCandidatesAsync(fallbackMirrors.Select(mirror => mirror + apiUrl));
            if (found != null)
                return found;
        }

        if (refusals > 0)
            Logger.Warn(
                $"No GitHub source returned {owner}/{repository}'s {releaseLabel} "
                + $"({refusals} refused, last: {lastRefusal}).");

        return null;
    }

    /// <summary>
    ///     Downloads <paramref name="url" /> to <paramref name="destinationPath" />, walking the direct
    ///     source, the built-in mirrors, and (when none meet the speed/availability bar) the dynamic
    ///     MirrorHub node pool. Each source gets <see cref="GitHubDownloadOptions.TimeoutSeconds" />
    ///     overall and has to move <see cref="GitHubDownloadOptions.WindowBytes" /> inside every
    ///     <see cref="GitHubDownloadOptions.WindowSeconds" /> window, which also catches a connection that
    ///     answers the handshake and then goes silent.
    /// </summary>
    public static async Task DownloadAsync(
        string url,
        string destinationPath,
        GitHubDownloadOptions options,
        HttpClient? client = null,
        CancellationToken cancellationToken = default)
    {
        var owned = client == null;
        client ??= CreateClient("MikuSB-Downloader");

        try
        {
            var candidates = Candidates(url, options.DirectAttempts);
            var probes = new List<SourceProbe>(candidates.Count);
            Exception? lastError = null;
            var notFoundCount = 0;

            for (var index = 0; index < candidates.Count; index++)
            {
                var candidate = candidates[index];
                var probe = new SourceProbe(candidate, index >= options.DirectAttempts);
                probes.Add(probe);
                options.OnAttempt?.Invoke(probe.Host, probe.IsMirror, index, candidates.Count);

                try
                {
                    await DownloadOnceAsync(client, candidate, destinationPath, options, probe, cancellationToken);
                    options.OnSucceeded?.Invoke(probe.Host, probe.IsMirror);
                    return;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    options.OnAttemptFailed?.Invoke(probe.Host, ex.Message);
                    if (IsNotFoundError(ex) && ++notFoundCount >= 3)
                    {
                        Logger.Warn($"Stopping mirror retries for {UrlPath(url)}: {notFoundCount} sources returned 404 Not Found.");
                        throw lastError;
                    }
                }
            }

            // Phase 2: every built-in source failed or fell short of the speed floor. Pull the dynamic
            // MirrorHub node list (trying direct Pages/Raw and then the built-in mirrors for the small
            // JSON feed) and walk the unseen compatible nodes under the same watchdog before giving up
            // on speed and entering SlowSourceFallback.
            var fallbackUrls = await ResolveFallbackCandidateUrlsAsync(url, client, cancellationToken);
            if (fallbackUrls.Count > 0)
            {
                Logger.Warn(
                    $"Built-in GitHub mirrors did not meet requirements; switching to {fallbackUrls.Count} "
                    + $"dynamic node(s) from {MirrorHubName} ({MirrorHubAttributionUrl}).");
                options.OnMirrorFallback?.Invoke(MirrorHubName, fallbackUrls.Count, MirrorHubAttributionUrl);

                var totalCount = candidates.Count + fallbackUrls.Count;
                for (var i = 0; i < fallbackUrls.Count; i++)
                {
                    var candidate = fallbackUrls[i];
                    var index = candidates.Count + i;
                    var probe = new SourceProbe(candidate, isMirror: true);
                    probes.Add(probe);
                    options.OnAttempt?.Invoke(probe.Host, true, index, totalCount);

                    try
                    {
                        await DownloadOnceAsync(client, candidate, destinationPath, options, probe, cancellationToken);
                        options.OnSucceeded?.Invoke(probe.Host, true);
                        return;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                        options.OnAttemptFailed?.Invoke(probe.Host, ex.Message);
                        if (IsNotFoundError(ex) && ++notFoundCount >= 3)
                        {
                            Logger.Warn($"Stopping mirror retries for {UrlPath(url)}: {notFoundCount} sources returned 404 Not Found.");
                            throw lastError;
                        }
                    }
                }
            }

            // Every source failed the speed floor or the connection outright. Rather than telling the
            // user "no update today", retry the source that completed the largest share across both the
            // built-in list and any dynamic MirrorHub nodes: a mirror that crawls still finishes, and
            // the caller can say why it is slow.
            if (options.SlowSourceFallback)
            {
                var best = probes
                    .Where(probe => probe.Bytes > 0)
                    .OrderByDescending(probe => probe.Completion)
                    .ThenByDescending(probe => probe.BytesPerSecond)
                    .FirstOrDefault();

                if (best != null)
                {
                    var relaxed = Relax(options, best);
                    Logger.Warn(
                        $"No source reached {FormatSize(options.WindowBytes)} per {options.WindowSeconds}s; "
                        + $"retrying {best.Host} ({best.Bytes}/{best.TotalBytes} bytes) with a "
                        + $"{FormatSize(relaxed.WindowBytes)}/{relaxed.WindowSeconds}s floor and a {relaxed.TimeoutSeconds}s deadline.");
                    options.OnSlowSource?.Invoke(best.Host, best.Bytes, best.TotalBytes, best.BytesPerSecond);

                    try
                    {
                        await DownloadOnceAsync(client, best.Candidate, destinationPath, relaxed, best, cancellationToken);
                        options.OnSucceeded?.Invoke(best.Host, best.IsMirror);
                        return;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                        options.OnAttemptFailed?.Invoke(best.Host, ex.Message);
                    }
                }
            }

            throw lastError ?? new IOException($"Failed to download {url}.");
        }
        finally
        {
            if (owned)
                client.Dispose();
        }
    }

    /// <summary>
    ///     Fetches a small text file (version.txt) through the mirror list, falling back to MirrorHub
    ///     when every built-in source fails. No temp file and no progress plumbing: a version string is
    ///     a few bytes, so this walks the candidates until one answers.
    ///
    ///     Dropped sources are collected, not logged one by one: on a restricted network the direct URL is
    ///     expected to fail and the first mirror to answer, and a "could not fetch ... SSL connection could
    ///     not be established" line per candidate made a perfectly successful check read like an error.
    ///     A fetch that ends up served by a mirror is one informational line; a fetch that fails everywhere
    ///     is one line with the last reason, and the caller adds its own warning.
    /// </summary>
    public static async Task<string?> ReadTextAsync(
        string url,
        GitHubDownloadOptions? options = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default,
        Func<string, bool>? validate = null)
    {
        options ??= new GitHubDownloadOptions();
        var owned = client == null;
        client ??= CreateClient("MikuSB-Updater");
        var failures = new List<string>();

        try
        {
            var timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));

            async Task<string?> TryCandidatesAsync(IEnumerable<string> urls)
            {
                foreach (var candidate in urls)
                {
                    var host = new Uri(candidate).Host;
                    try
                    {
                        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        timeoutCts.CancelAfter(timeout);
                        using var request = new HttpRequestMessage(HttpMethod.Get, candidate);
                        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
                        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead,
                            timeoutCts.Token);
                        if (!response.IsSuccessStatusCode)
                            throw new GitHubDownloadException(GitHubDownloadFailure.Http, host,
                                $"{host} answered {(int)response.StatusCode} {response.StatusCode}.");

                        var text = await response.Content.ReadAsStringAsync(timeoutCts.Token);
                        if (string.IsNullOrWhiteSpace(text))
                            throw new GitHubDownloadException(GitHubDownloadFailure.Empty, host, $"{host} returned an empty file.");

                        if (validate != null && !validate(text))
                            throw new GitHubDownloadException(GitHubDownloadFailure.Other, host, $"{host} returned an invalid text payload.");

                        options.OnSucceeded?.Invoke(host, true);
                        if (failures.Count > 0)
                            Logger.Debug($"Read {host}{UrlPath(url)} through a fallback source " +
                                         $"({failures.Count} source(s) unreachable).");
                        return text;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        failures.Add($"{host}: {ex.Message}");
                        options.OnAttemptFailed?.Invoke(host, ex.Message);
                    }
                }

                return null;
            }

            var text = await TryCandidatesAsync(Candidates(url, options.DirectAttempts));
            if (text != null)
                return text;

            var fallbackUrls = await ResolveFallbackCandidateUrlsAsync(url, client, cancellationToken);
            if (fallbackUrls.Count > 0)
            {
                Logger.Debug(
                    $"Built-in mirrors could not serve{UrlPath(url)}; trying {fallbackUrls.Count} "
                    + $"dynamic node(s) from {MirrorHubName} ({MirrorHubAttributionUrl}).");
                options.OnMirrorFallback?.Invoke(MirrorHubName, fallbackUrls.Count, MirrorHubAttributionUrl);

                text = await TryCandidatesAsync(fallbackUrls);
                if (text != null)
                    return text;
            }

            if (failures.Count > 0)
                Logger.Debug($"No source could serve{UrlPath(url)}; last failure was {failures[^1]}.");

            return null;
        }
        finally
        {
            if (owned)
                client.Dispose();
        }
    }

    /// <summary>Path part of a URL, so a log line names version.txt instead of the whole mirror URL.</summary>
    private static string UrlPath(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var parsed) ? parsed.AbsolutePath : url;

    private static async Task DownloadOnceAsync(
        HttpClient client,
        string downloadUrl,
        string destinationPath,
        GitHubDownloadOptions options,
        SourceProbe probe,
        CancellationToken cancellationToken)
    {
        if (options.UseAria2 && Aria2Downloader.IsEnabled)
        {
            var aria2Path = await Aria2Downloader.EnsureExecutableAsync(cancellationToken);
            if (!string.IsNullOrEmpty(aria2Path))
            {
                var progress = new ProgressState(probe.Host);
                var handled = await Aria2Downloader.TryDownloadAsync(
                    aria2Path,
                    downloadUrl,
                    destinationPath,
                    options,
                    progress,
                    probe,
                    ResolveUserAgent(client),
                    cancellationToken);
                if (handled)
                    return;
            }
        }

        await DownloadOnceWithHttpClientAsync(client, downloadUrl, destinationPath, options, probe, cancellationToken);
    }

    private static string ResolveUserAgent(HttpClient client)
    {
        var ua = client.DefaultRequestHeaders.UserAgent.ToString();
        return string.IsNullOrWhiteSpace(ua) ? $"MikuSB-Downloader/{BuildVersion.Current}" : ua;
    }

    private static async Task DownloadOnceWithHttpClientAsync(
        HttpClient client,
        string downloadUrl,
        string destinationPath,
        GitHubDownloadOptions options,
        SourceProbe probe,
        CancellationToken cancellationToken)
    {
        var host = probe.Host;
        var timeoutSeconds = Math.Max(1, options.TimeoutSeconds);
        var stopwatch = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);
        using var watchdogStop = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token);

        var progress = new ProgressState(host);
        var buffer = ArrayPool<byte>.Shared.Rent(81_920);
        Task? watchdog = null;

        try
        {
            using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(attemptCts.Token);
            headerCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, options.HeaderTimeoutSeconds)));

            HttpResponseMessage response;
            try
            {
                response = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, headerCts.Token);
            }
            catch (OperationCanceledException) when (!timeoutCts.IsCancellationRequested
                                                      && !cancellationToken.IsCancellationRequested)
            {
                throw new GitHubDownloadException(GitHubDownloadFailure.NoResponse, host,
                    $"{host} sent no response within {options.HeaderTimeoutSeconds}s.");
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                    throw new GitHubDownloadException(GitHubDownloadFailure.Http, host,
                        $"{host} answered {(int)response.StatusCode} {response.StatusCode}.");

                progress.TotalBytes = response.Content.Headers.ContentLength ?? 0;
                progress.Restart();
                if (options.OnProgress != null)
                    options.OnProgress(host, 0, progress.TotalBytes);

                watchdog = WatchAsync(progress, options, attemptCts, watchdogStop.Token);

                await using var source = await response.Content.ReadAsStreamAsync(attemptCts.Token);
                await using var destination = File.Create(destinationPath);

                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(), attemptCts.Token)) > 0)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, read), attemptCts.Token);
                    progress.Add(read);
                    options.OnProgress?.Invoke(host, progress.Bytes, progress.TotalBytes);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            throw new GitHubDownloadException(GitHubDownloadFailure.TimedOut, host,
                $"{host} did not finish within {timeoutSeconds}s.");
        }
        catch (OperationCanceledException)
        {
            throw new GitHubDownloadException(progress.StallKind, host,
                progress.Stall ?? $"{host} stopped sending data.");
        }
        finally
        {
            probe.Bytes = progress.Bytes;
            probe.TotalBytes = progress.TotalBytes;
            probe.Elapsed = stopwatch.Elapsed;
            watchdogStop.Cancel();
            ArrayPool<byte>.Shared.Return(buffer);
            if (watchdog != null)
            {
                try
                {
                    await watchdog;
                }
                catch (OperationCanceledException)
                {
                    // Expected: the watchdog ends on the stop token.
                }
            }
        }

        if (progress.Bytes == 0)
            throw new GitHubDownloadException(GitHubDownloadFailure.Empty, host, $"{host} returned an empty body.");

        probe.Succeeded = true;
    }

    /// <summary>
    ///     The watchdog settings for a second chance at a source that missed the speed floor: the floor
    ///     drops to half of what it actually delivered, and the deadline stretches to roughly three times
    ///     the time the whole file needs at that measured speed (capped so a dead transfer does not hang
    ///     forever).
    /// </summary>
    private static GitHubDownloadOptions Relax(GitHubDownloadOptions options, SourceProbe probe)
    {
        var speed = Math.Max(1d, probe.BytesPerSecond);
        var estimate = probe.TotalBytes > 0 ? probe.TotalBytes / speed : options.TimeoutSeconds * 4d;
        var timeout = (int)Math.Clamp(Math.Max(options.TimeoutSeconds, estimate * 3d), options.TimeoutSeconds,
            4 * 3600);

        return new GitHubDownloadOptions
        {
            TimeoutSeconds = timeout,
            HeaderTimeoutSeconds = options.HeaderTimeoutSeconds,
            WindowSeconds = options.WindowSeconds,
            WindowBytes = Math.Max(8 * 1024, probe.Bytes / 2),
            DirectAttempts = 0,
            SlowSourceFallback = false,
            UseAria2 = options.UseAria2,
            Aria2Threads = options.Aria2Threads,
            OnAttempt = options.OnAttempt,
            OnProgress = options.OnProgress,
            OnAttemptFailed = options.OnAttemptFailed,
            OnSucceeded = options.OnSucceeded,
            OnSlowSource = options.OnSlowSource
        };
    }

    internal static async Task WatchAsync(
        ProgressState progress,
        GitHubDownloadOptions options,
        CancellationTokenSource attemptCts,
        CancellationToken stopToken)
    {
        var lastBytes = 0L;
        try
        {
            while (!stopToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.WindowSeconds)), stopToken);

                var current = progress.Bytes;
                var windowBytes = current - lastBytes;
                if (windowBytes < options.WindowBytes)
                {
                    progress.StallKind = GitHubDownloadFailure.Stalled;
                    progress.Stall =
                        $"{progress.Host} moved only {FormatSize(windowBytes)} in {options.WindowSeconds}s "
                        + $"(needs {FormatSize(options.WindowBytes)}).";
                    attemptCts.Cancel();
                    return;
                }

                lastBytes = current;
            }
        }
        catch (OperationCanceledException)
        {
            // Finished or unwinding; the caller already has the outcome.
        }
        catch (ObjectDisposedException)
        {
            // Same as above.
        }
    }

    private static string FormatSize(long bytes)
        => bytes >= 1024L * 1024
            ? (bytes / 1024d / 1024d).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " MB"
            : (bytes / 1024d).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " KB";

    internal sealed class ProgressState(string host)
    {
        private readonly Stopwatch _stopwatch = new();
        private long _bytes;
        private long _totalBytes;

        public string Host { get; } = host;

        public long TotalBytes
        {
            get => Interlocked.Read(ref _totalBytes);
            set => Interlocked.Exchange(ref _totalBytes, value);
        }

        public long Bytes => Interlocked.Read(ref _bytes);
        public string? Stall { get; set; }
        public GitHubDownloadFailure StallKind { get; set; } = GitHubDownloadFailure.Stalled;

        public void Restart() => _stopwatch.Restart();

        public void Add(int count) => Interlocked.Add(ref _bytes, count);

        public void Set(long bytes, long totalBytes)
        {
            if (totalBytes > 0)
                Interlocked.Exchange(ref _totalBytes, totalBytes);

            while (true)
            {
                var current = Interlocked.Read(ref _bytes);
                if (bytes <= current)
                    break;
                if (Interlocked.CompareExchange(ref _bytes, bytes, current) == current)
                    break;
            }
        }
    }

    /// <summary>
    ///     Clears the in-memory MirrorHub node cache so the next fallback re-fetches active-nodes.json.
    /// </summary>
    public static void ResetMirrorHubCache()
    {
        Volatile.Write(ref _mirrorHubCache, null);
    }

    /// <summary>
    ///     Parses a MirrorHub <c>active-nodes.json</c> payload into normalized <c>https://&lt;domain&gt;/</c>
    ///     mirror prefixes, keeping only verified <c>universal_proxy</c> nodes matching
    ///     <paramref name="requiredCapability" /> and excluding any mirrors already present in
    ///     <paramref name="excludeMirrors" />.
    /// </summary>
    public static IReadOnlyList<string> ParseMirrorHubNodes(
        string json,
        string? requiredCapability = null,
        IEnumerable<string>? excludeMirrors = null)
    {
        var nodes = ParseMirrorHubFeed(json);
        return nodes is { Count: > 0 }
            ? FilterMirrorHubNodes(nodes, requiredCapability, excludeMirrors ?? [])
            : [];
    }

    private static async Task<IReadOnlyList<string>> ResolveFallbackMirrorsAsync(
        string targetUrl,
        HttpClient client,
        CancellationToken cancellationToken)
    {
        if (!IsMirrorHubFallbackEnabled)
            return [];

        var nodes = await GetMirrorHubNodesAsync(client, cancellationToken);
        if (nodes.Count == 0)
            return [];

        var capability = InferRequiredCapability(targetUrl);
        return FilterMirrorHubNodes(nodes, capability, Mirrors);
    }

    private static async Task<IReadOnlyList<string>> ResolveFallbackCandidateUrlsAsync(
        string targetUrl,
        HttpClient client,
        CancellationToken cancellationToken)
    {
        if (!IsMirrorHubFallbackEnabled)
            return [];

        var nodes = await GetMirrorHubNodesAsync(client, cancellationToken);
        if (nodes.Count == 0)
            return [];

        var capability = InferRequiredCapability(targetUrl);
        var prefixes = FilterMirrorHubNodes(nodes, capability, Mirrors);
        var urls = new List<string>(prefixes.Count + 4);
        foreach (var prefix in prefixes)
            urls.Add(prefix + targetUrl);

        if (string.Equals(capability, "raw", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var node in nodes)
            {
                if (!string.Equals(node.Category, "cdn_raw", StringComparison.OrdinalIgnoreCase))
                    continue;

                var cdnDomain = NormalizeMirrorDomain(node.Domain ?? node.Url);
                if (cdnDomain != null && Uri.TryCreate(cdnDomain, UriKind.Absolute, out var cdnUri))
                {
                    var cdnUrl = TryBuildCdnRawUrl(targetUrl, cdnUri.Host);
                    if (cdnUrl != null && !urls.Contains(cdnUrl, StringComparer.OrdinalIgnoreCase))
                        urls.Add(cdnUrl);
                }
            }
        }

        return urls;
    }

    private static bool IsNotFoundError(Exception ex)
    {
        if (ex is not GitHubDownloadException { Failure: GitHubDownloadFailure.Http } dl)
            return false;

        return dl.Message.Contains("404", StringComparison.OrdinalIgnoreCase)
               || dl.Message.Contains("Resource not found", StringComparison.OrdinalIgnoreCase)
               || dl.Message.Contains("NotFound", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<IReadOnlyList<MirrorHubNode>> GetMirrorHubNodesAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var cached = Volatile.Read(ref _mirrorHubCache);
        if (IsCacheFresh(cached))
            return cached!.Nodes;

        await MirrorHubGate.WaitAsync(cancellationToken);
        try
        {
            cached = Volatile.Read(ref _mirrorHubCache);
            if (IsCacheFresh(cached))
                return cached!.Nodes;

            var feedUrls = ResolveMirrorHubFeedUrls();
            if (feedUrls.Length == 0)
                return [];

            using var overallCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            overallCts.CancelAfter(MirrorHubOverallTimeout);

            var deadMirrors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var attempts = 0;
            var lastError = "";

            foreach (var step in BuildMirrorHubFeedSteps(feedUrls, Mirrors))
            {
                if (overallCts.IsCancellationRequested)
                    break;

                if (step.MirrorPrefix != null && deadMirrors.Contains(step.MirrorPrefix))
                    continue;

                attempts++;
                var (nodes, transportFailure, error) = await TryFetchMirrorHubFeedAsync(
                    client, step.CandidateUrl, overallCts.Token, cancellationToken);

                if (nodes is { Count: > 0 })
                {
                    var via = step.MirrorPrefix == null
                        ? $"{new Uri(step.CandidateUrl).Host} (direct)"
                        : $"{new Uri(step.MirrorPrefix).Host} -> {new Uri(step.FeedUrl).Host}";
                    Logger.Info(
                        $"Loaded {nodes.Count} verified node(s) from {MirrorHubName} via {via} "
                        + $"({MirrorHubAttributionUrl}).");
                    Volatile.Write(ref _mirrorHubCache, new MirrorHubCacheEntry(nodes, Environment.TickCount64, true));
                    return nodes;
                }

                if (transportFailure && step.MirrorPrefix != null)
                    deadMirrors.Add(step.MirrorPrefix);

                if (!string.IsNullOrEmpty(error))
                    lastError = error;
            }

            if (cancellationToken.IsCancellationRequested)
                cancellationToken.ThrowIfCancellationRequested();

            Logger.Warn(
                $"Could not fetch {MirrorHubName} active-nodes.json after {attempts} attempt(s)"
                + (string.IsNullOrEmpty(lastError) ? "." : $" (last: {lastError})."));
            Volatile.Write(ref _mirrorHubCache, new MirrorHubCacheEntry([], Environment.TickCount64, false));
            return [];
        }
        finally
        {
            MirrorHubGate.Release();
        }
    }

    private static bool IsCacheFresh(MirrorHubCacheEntry? entry)
    {
        if (entry is null)
            return false;

        var ttl = entry.Succeeded ? MirrorHubSuccessCacheTtl : MirrorHubFailureCacheTtl;
        var ageMs = Environment.TickCount64 - entry.FetchedTicks;
        return ageMs >= 0 && ageMs < (long)ttl.TotalMilliseconds;
    }

    /// <summary>
    ///     Orders MirrorHub feed attempts:
    ///     1) Direct feed URLs (GitHub Pages first, then raw.githubusercontent.com);
    ///     2) Built-in mirrors proxying GitHub-hosted feed URLs (raw.githubusercontent.com / github.com),
    ///        which gh-proxy style mirrors reliably serve even when they were too slow for large zips;
    ///     3) Built-in mirrors proxying remaining feed URLs (e.g. github.io) for custom generic proxies.
    /// </summary>
    private static IEnumerable<MirrorHubFeedStep> BuildMirrorHubFeedSteps(
        IReadOnlyList<string> feedUrls,
        IReadOnlyList<string> mirrors)
    {
        foreach (var feedUrl in feedUrls)
            yield return new MirrorHubFeedStep(feedUrl, feedUrl, null);

        var githubFeeds = feedUrls.Where(IsGitHubProxyFriendlyFeedUrl).ToArray();
        var otherFeeds = feedUrls.Where(url => !IsGitHubProxyFriendlyFeedUrl(url)).ToArray();

        foreach (var feedUrl in githubFeeds)
        {
            foreach (var mirror in mirrors)
                yield return new MirrorHubFeedStep(mirror + feedUrl, feedUrl, mirror);
        }

        foreach (var feedUrl in otherFeeds)
        {
            foreach (var mirror in mirrors)
                yield return new MirrorHubFeedStep(mirror + feedUrl, feedUrl, mirror);
        }
    }

    private static bool IsGitHubProxyFriendlyFeedUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        return uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
               || uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<(List<MirrorHubNode>? Nodes, bool TransportFailure, string Error)> TryFetchMirrorHubFeedAsync(
        HttpClient client,
        string candidateUrl,
        CancellationToken overallToken,
        CancellationToken callerToken)
    {
        var host = Uri.TryCreate(candidateUrl, UriKind.Absolute, out var uri) ? uri.Host : candidateUrl;
        try
        {
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(overallToken);
            attemptCts.CancelAfter(MirrorHubAttemptTimeout);

            using var request = new HttpRequestMessage(HttpMethod.Get, candidateUrl);
            request.Headers.Accept.Clear();
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, attemptCts.Token);
            if (!response.IsSuccessStatusCode)
                return (null, false, $"{host} HTTP {(int)response.StatusCode}");

            var body = await response.Content.ReadAsStringAsync(attemptCts.Token);
            var nodes = ParseMirrorHubFeed(body);
            if (nodes is not { Count: > 0 })
                return (null, false, $"{host} returned invalid or empty MirrorHub JSON");

            return (nodes, false, "");
        }
        catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return (null, true, $"{host} timed out");
        }
        catch (Exception ex)
        {
            return (null, true, $"{host}: {ex.Message}");
        }
    }

    private static List<MirrorHubNode>? ParseMirrorHubFeed(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            var feed = JsonSerializer.Deserialize<MirrorHubFeed>(json, JsonOptions);
            if (feed?.Nodes is not { Count: > 0 })
                return null;

            return feed.Nodes
                .Where(node => node.Verified != false
                               && (!string.IsNullOrWhiteSpace(node.Domain) || !string.IsNullOrWhiteSpace(node.Url))
                               && (string.Equals(node.Category, "universal_proxy", StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(node.Category, "cdn_raw", StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<string> FilterMirrorHubNodes(
        IReadOnlyList<MirrorHubNode> nodes,
        string? requiredCapability,
        IEnumerable<string> excludeMirrors)
    {
        var excludedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in excludeMirrors)
        {
            if (Uri.TryCreate(existing, UriKind.Absolute, out var existingUri) && !string.IsNullOrWhiteSpace(existingUri.Host))
                excludedHosts.Add(existingUri.Host);
        }

        var primary = new List<string>(nodes.Count);
        var ipv6Tier = new List<string>();
        var seenHosts = new HashSet<string>(excludedHosts, StringComparer.OrdinalIgnoreCase);

        foreach (var node in nodes)
        {
            if (node.Verified == false || !string.Equals(node.Category, "universal_proxy", StringComparison.OrdinalIgnoreCase))
                continue;

            if (requiredCapability != null && node.Capabilities is { Count: > 0 }
                && !node.Capabilities.Any(cap => string.Equals(cap, requiredCapability, StringComparison.OrdinalIgnoreCase)))
                continue;

            var prefix = NormalizeMirrorDomain(node.Domain ?? node.Url);
            if (prefix == null)
                continue;

            var host = new Uri(prefix).Host;
            if (!seenHosts.Add(host))
                continue;

            // MirrorHub's dual-stack probe ranks v6.* nodes high, but IPv4-only clients frequently
            // stall at 0 KB/s on them; keep them as last-resort nodes behind IPv4-friendly proxies.
            if (host.StartsWith("v6.", StringComparison.OrdinalIgnoreCase))
                ipv6Tier.Add(prefix);
            else
                primary.Add(prefix);
        }

        primary.AddRange(ipv6Tier);
        return primary;
    }

    private static string? TryBuildCdnRawUrl(string targetUrl, string cdnHost)
    {
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri))
            return null;

        if (!uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            return null;

        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 4)
            return null;

        var owner = segments[0];
        var repo = segments[1];
        string branch;
        int pathStart;

        if (segments.Length >= 6
            && segments[2].Equals("refs", StringComparison.OrdinalIgnoreCase)
            && segments[3].Equals("heads", StringComparison.OrdinalIgnoreCase))
        {
            branch = segments[4];
            pathStart = 5;
        }
        else
        {
            branch = segments[2];
            pathStart = 3;
        }

        if (pathStart >= segments.Length)
            return null;

        var path = string.Join('/', segments.Skip(pathStart));
        return $"https://{cdnHost}/gh/{owner}/{repo}@{branch}/{path}";
    }

    private static string? NormalizeMirrorDomain(string? rawDomain)
    {
        if (string.IsNullOrWhiteSpace(rawDomain))
            return null;

        var domain = rawDomain.Trim().TrimEnd('/');
        if (domain.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            domain = domain["https://".Length..];
        else if (domain.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            domain = domain["http://".Length..];

        if (domain.Length == 0
            || domain.Contains("://", StringComparison.Ordinal)
            || domain.IndexOfAny(['/', '?', '#', '@', ' ', '\t', '\r', '\n']) >= 0)
            return null;

        var prefix = $"https://{domain}/";
        if (!Uri.TryCreate(prefix, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(uri.Host))
            return null;

        return prefix;
    }

    private static string? InferRequiredCapability(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;

        if (uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
            return "api";

        if (uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            return "raw";

        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            var path = uri.AbsolutePath;
            if (path.Contains("/releases/", StringComparison.OrdinalIgnoreCase)
                || path.Contains("/archive/", StringComparison.OrdinalIgnoreCase))
                return "release";

            if (path.Contains("/raw/", StringComparison.OrdinalIgnoreCase))
                return "raw";
        }

        return null;
    }

    private static string[] ResolveMirrorHubFeedUrls()
    {
        var configured = Environment.GetEnvironmentVariable("MIKUSB_MIRRORHUB_URLS");
        var urls = configured?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return urls is { Length: > 0 } ? urls : DefaultMirrorHubFeedUrls;
    }

    private sealed record MirrorHubCacheEntry(IReadOnlyList<MirrorHubNode> Nodes, long FetchedTicks, bool Succeeded);

    private readonly record struct MirrorHubFeedStep(string CandidateUrl, string FeedUrl, string? MirrorPrefix);

    private sealed class MirrorHubFeed
    {
        [JsonPropertyName("source")]
        public string? Source { get; set; }

        [JsonPropertyName("nodes")]
        public List<MirrorHubNode>? Nodes { get; set; }
    }

    private sealed class MirrorHubNode
    {
        [JsonPropertyName("domain")]
        public string? Domain { get; set; }

        [JsonPropertyName("url")]
        public string? Url { get; set; }

        [JsonPropertyName("apex")]
        public string? Apex { get; set; }

        [JsonPropertyName("category")]
        public string? Category { get; set; }

        [JsonPropertyName("latency_ms")]
        public double? LatencyMs { get; set; }

        [JsonPropertyName("bandwidth_mbps")]
        public double? BandwidthMbps { get; set; }

        [JsonPropertyName("capabilities")]
        public List<string>? Capabilities { get; set; }

        [JsonPropertyName("verified")]
        public bool? Verified { get; set; }
    }

    private static string[] ResolveMirrors()
    {
        var configured = Environment.GetEnvironmentVariable("MIKUSB_GITHUB_MIRRORS")
                         ?? Environment.GetEnvironmentVariable("MIKUSB_RESOURCE_MIRRORS");
        var mirrors = configured?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (mirrors is not { Length: > 0 })
            mirrors = DefaultMirrors;

        var resolved = mirrors.Select(mirror => mirror.EndsWith('/') ? mirror : mirror + "/").ToArray();
        Logger.Debug($"GitHub mirrors: {resolved.Length}");
        return resolved;
    }

    private static readonly string[] DefaultMirrorHubFeedUrls =
    [
        "https://mihsian77.github.io/MirrorHub/active-nodes.json",
        "https://raw.githubusercontent.com/mihsian77/MirrorHub/refs/heads/main/active-nodes.json",
        "https://mihsian77.github.io/MirrorHub/mirrors.json",
        "https://raw.githubusercontent.com/mihsian77/MirrorHub/refs/heads/main/mirrors.json"
    ];

    /// <summary>
    ///     Top multi-apex universal proxies verified by MirrorHub plus long-lived fallback mirrors.
    ///     Dead/retired nodes (git.669966.xyz, ghpxy.hwinzniej.top, gh.catmak.name) were replaced.
    /// </summary>
    private static readonly string[] DefaultMirrors =
    [
        "https://edgeone.gh-proxy.org/",
        "https://v4.gh-proxy.org/",
        "https://git.820828.xyz/",
        "https://github.880824.xyz/",
        "https://gp.871201.xyz/",
        "https://hub.ddayh.com/",
        "https://fastgit.cc/",
        "https://cdn.akaere.online/",
        "https://gh-proxy.com/",
        "https://ghproxy.imciel.com/"
    ];
}
