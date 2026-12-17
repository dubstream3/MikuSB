using System.Text.RegularExpressions;
using MikuSB.Net;
using MikuSB.Util;

namespace MikuSB.SdkServer.Utils.Mods;

/// <summary>
/// Online mod download pipeline backed by <see cref="GitHubApi"/> (sharing the exact mirror list,
/// speed watchdog, and slow-source fallback used by the main-mode downloader for patches and resources).
/// Supports both single-file (<c>download_url</c>) and multi-file (<c>download_urls</c>) release bundles.
/// </summary>
public static class ModOnlineDownloadService
{
    private static readonly Logger Logger = new("ModDownloader");
    private static readonly object StateGate = new();
    private static ModDownloadStatus _current = IdleStatus();
    private static bool _busy;

    public static ModDownloadStatus Status
    {
        get
        {
            lock (StateGate)
                return _current;
        }
    }

    public static async Task<(bool Accepted, string Code, string Message, ModDownloadStatus Status)> StartDownloadAsync(
        string projectId,
        string? lang = null,
        string? variantId = null)
    {
        var snap = ModManagerService.GetSnapshot(lang, createDirIfConfigured: true);
        if (!snap.Ready)
            return (false, "setup_required", "Game path is not configured yet. Complete Setup first.", Status);

        var catalog = ModCatalogStore.LoadCatalog();
        var entry = catalog.FirstOrDefault(item =>
            string.Equals(item.Id, projectId, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
            return (false, "not_found", $"Mod project '{projectId}' is not in the catalog.", Status);

        var dl = entry.OnlineDownload;
        var activeVariant = ModCatalogStore.ResolveActiveVariant(entry, variantId);
        if (!string.IsNullOrWhiteSpace(variantId) && activeVariant is not null)
            ModCatalogStore.SetSelectedVariant(entry.Id, activeVariant.Id);

        var directUrls = CollectDirectUrls(dl, entry.ExpectedFileCount, activeVariant);
        var hasDirect = directUrls.Count > 0;
        var hasRepo = !string.IsNullOrWhiteSpace(dl?.Repo) && !string.IsNullOrWhiteSpace(dl?.AssetPattern);
        if (dl is null || !dl.Enabled || (!hasDirect && !hasRepo))
        {
            var note = string.IsNullOrWhiteSpace(dl?.PlaceholderNote)
                ? "Online release link is not configured yet (placeholder). Please import the .pak/.zip file locally."
                : dl.PlaceholderNote;
            return (false, "online_not_configured", note, Status);
        }

        lock (StateGate)
        {
            if (_busy)
                return (false, "download_busy", $"Another download is already running ({_current.ProjectId}).", _current);
            _busy = true;
            _current = new ModDownloadStatus(
                State: "checking",
                ProjectId: entry.Id,
                Message: "Resolving download URL via GitHub mirror pool...",
                Host: "",
                IsMirror: false,
                Bytes: 0,
                TotalBytes: 0,
                UpdatedUnix: NowUnix(),
                FileIndex: 0,
                FileCount: directUrls.Count,
                CurrentFile: "");
        }

        _ = Task.Run(() => RunDownloadAsync(entry, lang, activeVariant));
        await Task.CompletedTask;
        return (true, "started", "Download started.", Status);
    }

    private static List<string> CollectDirectUrls(ModOnlineDownloadInfo? dl, int expectedFileCount = 0, ModReleaseVariant? variant = null) =>
        ModCatalogStore.ResolveDownloadUrls(dl, expectedFileCount, variant: variant);

    private static async Task RunDownloadAsync(ModCatalogEntry entry, string? lang, ModReleaseVariant? activeVariant = null)
    {
        var workDir = Path.Combine(ModCatalogStore.TempDir, "dl-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(workDir);

        try
        {
            var dl = entry.OnlineDownload!;
            var checksums = activeVariant is { Checksums.Count: > 0 } ? activeVariant.Checksums : dl.Checksums;
            var targets = new List<(string Url, string Name)>();

            var directUrls = CollectDirectUrls(dl, entry.ExpectedFileCount, activeVariant);
            if (directUrls.Count > 0)
            {
                foreach (var url in directUrls)
                {
                    var name = Path.GetFileName(Uri.UnescapeDataString(new Uri(url).AbsolutePath));
                    if (string.IsNullOrWhiteSpace(name))
                        name = entry.Id + ".pak";
                    targets.Add((url, name));
                }
            }
            else
            {
                var parts = dl.Repo.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2)
                    throw new InvalidOperationException($"Invalid GitHub repo '{dl.Repo}'.");

                using var client = GitHubApi.CreateClient("MikuSB-ModManager");
                var release = await GitHubApi.GetLatestReleaseAsync(
                    parts[0],
                    parts[1],
                    client,
                    TimeSpan.FromSeconds(20),
                    onUnavailable: (host, reason) => Logger.Debug($"[mods] release lookup {host}: {reason}"),
                    onSourceFailed: (host, reason) => Logger.Debug($"[mods] release lookup {host} failed: {reason}"));

                if (release is null)
                    throw new IOException($"Could not fetch latest release metadata for {dl.Repo} across all GitHub mirrors.");

                var rx = new Regex(dl.AssetPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                var matched = release.Assets
                    .Where(a => !string.IsNullOrWhiteSpace(a.DownloadUrl) && rx.IsMatch(a.Name))
                    .ToList();
                if (matched.Count == 0)
                    throw new FileNotFoundException($"No release asset matching '{dl.AssetPattern}' in {dl.Repo} ({release.TagName}).");

                foreach (var asset in matched)
                    targets.Add((asset.DownloadUrl, asset.Name));
            }

            var totalFiles = targets.Count;
            var installedFiles = new List<string>();

            for (var i = 0; i < totalFiles; i++)
            {
                var fileIndex = i + 1;
                var (downloadUrl, assetName) = targets[i];
                var destTemp = Path.Combine(workDir, assetName);
                var prefix = totalFiles > 1 ? $"[{fileIndex}/{totalFiles}] " : "";

                UpdateStatus("downloading", entry.Id, $"{prefix}Downloading {assetName}...", "", false, 0, 0, fileIndex, totalFiles, assetName);

                var options = new GitHubDownloadOptions
                {
                    TimeoutSeconds = 600,
                    OnAttempt = (host, isMirror, index, total) =>
                    {
                        var label = isMirror ? $"mirror {host} ({index}/{Math.Max(1, total - 1)})" : $"{host} (direct)";
                        UpdateStatus("downloading", entry.Id, $"{prefix}Trying {label} ({assetName})...", host, isMirror, 0, 0, fileIndex, totalFiles, assetName);
                    },
                    OnProgress = (host, bytes, total) =>
                    {
                        UpdateStatus("downloading", entry.Id, $"{prefix}Downloading {assetName}...", host, host != "github.com", bytes, total, fileIndex, totalFiles, assetName);
                    },
                    OnAttemptFailed = (host, reason) =>
                        Logger.Warn($"[mods] download {entry.Id} ({assetName}) from {host} failed: {reason}"),
                    OnMirrorFallback = (source, count, attributionUrl) =>
                    {
                        Logger.Warn($"[mods] built-in mirrors did not meet requirements; switching to {count} {source} node(s) ({attributionUrl}).");
                        UpdateStatus("downloading", entry.Id, $"{prefix}Switching to {source} fallback nodes ({count}, {attributionUrl})...", source, true, 0, 0, fileIndex, totalFiles, assetName);
                    },
                    OnSucceeded = (host, isMirror) =>
                        Logger.Info($"[mods] downloaded {assetName} via {(isMirror ? "mirror " : "")}{host}")
                };

                await GitHubApi.DownloadAsync(downloadUrl, destTemp, options);

                if (checksums.TryGetValue(assetName, out var expectedChecksum))
                {
                    UpdateStatus("installing", entry.Id, $"{prefix}Verifying checksum for {assetName}...", _current.Host, _current.IsMirror, _current.Bytes, _current.TotalBytes, fileIndex, totalFiles, assetName);
                    if (!ModCatalogStore.VerifyFileChecksum(destTemp, expectedChecksum, out var checksumError))
                    {
                        try
                        {
                            if (File.Exists(destTemp))
                                File.Delete(destTemp);
                        }
                        catch
                        {
                            // Ignore scratch cleanup failure.
                        }
                        throw new InvalidDataException(checksumError);
                    }
                }

                UpdateStatus("installing", entry.Id, $"{prefix}Verifying and installing {assetName}...", _current.Host, _current.IsMirror, _current.Bytes, _current.TotalBytes, fileIndex, totalFiles, assetName);
                var import = ModManagerService.ImportPreparedFile(destTemp, assetName, lang);
                installedFiles.AddRange(import.InstalledFiles);

                try
                {
                    if (File.Exists(destTemp))
                        File.Delete(destTemp);
                }
                catch
                {
                    // Ignore per-file scratch cleanup failure.
                }
            }

            ModManagerService.InvalidateCache();
            var summary = totalFiles > 1
                ? $"Installed {installedFiles.Count} file(s) ({totalFiles}/{totalFiles})."
                : $"Installed {string.Join(", ", installedFiles)}.";
            UpdateStatus("done", entry.Id, summary, _current.Host, _current.IsMirror, _current.Bytes, _current.TotalBytes, totalFiles, totalFiles, "");
        }
        catch (Exception ex)
        {
            Logger.Warn($"[mods] online download failed for {entry.Id}: {ex.Message}");
            UpdateStatus("failed", entry.Id, ex.Message, _current.Host, _current.IsMirror, _current.Bytes, _current.TotalBytes, _current.FileIndex, _current.FileCount, _current.CurrentFile);
        }
        finally
        {
            try
            {
                if (Directory.Exists(workDir))
                    Directory.Delete(workDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }

            lock (StateGate)
                _busy = false;
        }
    }

    private static void UpdateStatus(
        string state,
        string projectId,
        string message,
        string host,
        bool isMirror,
        long bytes,
        long totalBytes,
        int fileIndex = 0,
        int fileCount = 0,
        string currentFile = "")
    {
        lock (StateGate)
        {
            _current = new ModDownloadStatus(state, projectId, message, host, isMirror, bytes, totalBytes, NowUnix(), fileIndex, fileCount, currentFile);
        }
    }

    private static ModDownloadStatus IdleStatus() =>
        new("idle", "", "", "", false, 0, 0, 0, 0, 0, "");

    private static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}
