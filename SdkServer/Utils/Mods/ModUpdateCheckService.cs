using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using MikuSB.Net;
using MikuSB.Util;

namespace MikuSB.SdkServer.Utils.Mods;

/// <summary>
/// Checks remote GitHub releases for built-in catalog mods as well as the built-in
/// Dorm Skins ("战斗皮肤进宿舍") module, sharing the same 5-minute cache window as
/// <see cref="MikuSB.MikuSB.Update.UpdateService"/>.
/// </summary>
public static class ModUpdateCheckService
{
    private const string DormSkinsId = "dorm-skins";
    private const string DormSkinsName = "战斗皮肤进宿舍 (Dorm Skins)";
    private const string DormSkinsRepo = "dubstream3/MikuSB-Resource";
    private const string DormSkinsTag = "dorm-skins";
    private const string DormSkinsManifestFile = "dorm-skins-manifest.json";
    private const int CheckCacheSeconds = 300;
    private static readonly TimeSpan ReleaseQueryTimeout = TimeSpan.FromSeconds(10);

    private static readonly Logger Logger = new("ModUpdater");
    private static readonly SemaphoreSlim CheckGate = new(1, 1);

    private static IReadOnlyList<InGameConsoleBridge.BuiltinModUpdateItem> _lastResults = [];
    private static long _lastCheckTicks;

    public static IReadOnlyList<InGameConsoleBridge.BuiltinModUpdateItem> LastResults => _lastResults;

    public static async Task<IReadOnlyList<InGameConsoleBridge.BuiltinModUpdateItem>> CheckAsync(
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        var age = Environment.TickCount64 - Interlocked.Read(ref _lastCheckTicks);
        if (!force && _lastResults.Count > 0 && age < CheckCacheSeconds * 1000L)
            return _lastResults;

        await CheckGate.WaitAsync(cancellationToken);
        try
        {
            age = Environment.TickCount64 - Interlocked.Read(ref _lastCheckTicks);
            if (!force && _lastResults.Count > 0 && age < CheckCacheSeconds * 1000L)
                return _lastResults;

            var catalog = ModCatalogStore.LoadCatalog();
            var snapshot = ModManagerService.GetSnapshot(createDirIfConfigured: false);
            var projectMap = snapshot.Projects.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

            var builtinEntries = catalog
                .Where(e => e.OnlineDownload is { Enabled: true } dl && !string.IsNullOrWhiteSpace(dl.Repo))
                .ToList();

            using var client = GitHubApi.CreateClient("MikuSB-ModUpdater");
            var releaseCache = new ConcurrentDictionary<string, Task<GitHubRelease?>>(StringComparer.OrdinalIgnoreCase);

            Task<GitHubRelease?> FetchReleaseAsync(string repo, string? tag, bool preferLatest)
            {
                var key = preferLatest ? $"{repo}::latest" : $"{repo}::tag::{tag}";
                return releaseCache.GetOrAdd(key, _ =>
                {
                    var parts = repo.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 2)
                        return Task.FromResult<GitHubRelease?>(null);

                    return preferLatest
                        ? GitHubApi.GetLatestReleaseAsync(
                            parts[0],
                            parts[1],
                            client,
                            ReleaseQueryTimeout,
                            onUnavailable: (host, reason) => Logger.Debug($"[mods] {repo} latest {host}: {reason}"),
                            onSourceFailed: (host, reason) => Logger.Debug($"[mods] {repo} latest {host} failed: {reason}"),
                            cancellationToken: cancellationToken)
                        : GitHubApi.GetReleaseByTagAsync(
                            parts[0],
                            parts[1],
                            tag!,
                            client,
                            ReleaseQueryTimeout,
                            onUnavailable: (host, reason) => Logger.Debug($"[mods] {repo}@{tag} {host}: {reason}"),
                            onSourceFailed: (host, reason) => Logger.Debug($"[mods] {repo}@{tag} {host} failed: {reason}"),
                            cancellationToken: cancellationToken);
                });
            }

            var tasks = builtinEntries.Select(entry =>
                CheckCatalogEntryAsync(entry, projectMap.GetValueOrDefault(entry.Id), FetchReleaseAsync))
                .ToList();
            tasks.Add(CheckDormSkinsAsync(snapshot, FetchReleaseAsync));

            var results = await Task.WhenAll(tasks);
            _lastResults = results;
            Interlocked.Exchange(ref _lastCheckTicks, Environment.TickCount64);
            return _lastResults;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Warn($"Built-in mod update check failed: {ex.Message}");
            return _lastResults;
        }
        finally
        {
            CheckGate.Release();
        }
    }

    private static async Task<InGameConsoleBridge.BuiltinModUpdateItem> CheckCatalogEntryAsync(
        ModCatalogEntry entry,
        ModProjectView? projectView,
        Func<string, string?, bool, Task<GitHubRelease?>> fetchRelease)
    {
        var dl = entry.OnlineDownload!;
        var activeVariant = ModCatalogStore.ResolveActiveVariant(entry);
        var effectiveTag = !string.IsNullOrWhiteSpace(activeVariant?.Tag) ? activeVariant.Tag : dl.Tag;
        var effectiveChecksums = activeVariant is { Checksums.Count: > 0 } ? activeVariant.Checksums : dl.Checksums;
        var installed = projectView?.Installed ?? false;
        var localVersion = !string.IsNullOrWhiteSpace(activeVariant?.Version)
            ? activeVariant.Version
            : (!string.IsNullOrWhiteSpace(entry.Version) ? entry.Version : effectiveTag);
        var hasLocalMismatch = projectView?.HasOutdatedPak ?? false;

        try
        {
            // Shared multi-mod repositories (e.g. MikuSB-Resource) host separate releases per tag,
            // so query the entry's dedicated tag when configured; single-mod repos use latest release
            // unless the user explicitly selected a non-default legacy variant.
            var isLegacyPin = activeVariant is not null
                && !string.IsNullOrWhiteSpace(dl.DefaultVariant)
                && !string.Equals(activeVariant.Id, dl.DefaultVariant, StringComparison.OrdinalIgnoreCase);
            var useLatest = !isLegacyPin
                && (string.IsNullOrWhiteSpace(effectiveTag)
                    || string.Equals(entry.Id, "anti-amend", StringComparison.OrdinalIgnoreCase));

            var release = await fetchRelease(dl.Repo, effectiveTag, useLatest);
            if (release is null)
            {
                return new InGameConsoleBridge.BuiltinModUpdateItem(
                    Id: entry.Id,
                    Name: entry.Name,
                    LocalVersion: localVersion,
                    RemoteVersion: null,
                    Installed: installed,
                    UpdateAvailable: hasLocalMismatch,
                    Error: "release_unavailable");
            }

            var remoteTag = !string.IsNullOrWhiteSpace(release.TagName) ? release.TagName : effectiveTag;
            var tagChanged = !string.IsNullOrWhiteSpace(effectiveTag)
                && !string.IsNullOrWhiteSpace(remoteTag)
                && !string.Equals(remoteTag, effectiveTag, StringComparison.OrdinalIgnoreCase);

            var assetChanged = false;
            if (!string.IsNullOrWhiteSpace(dl.AssetPattern) && release.Assets.Count > 0)
            {
                var rx = new Regex(dl.AssetPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                var matchedAssets = release.Assets.Where(a => rx.IsMatch(a.Name)).ToList();
                if (matchedAssets.Count > 0 && effectiveChecksums.Count > 0)
                {
                    foreach (var asset in matchedAssets)
                    {
                        if (effectiveChecksums.TryGetValue(asset.Name, out var expected)
                            && expected.Size > 0
                            && asset.Size > 0
                            && asset.Size != expected.Size)
                        {
                            assetChanged = true;
                            break;
                        }
                    }
                }
            }

            var updateAvailable = hasLocalMismatch || tagChanged || assetChanged;
            var remoteVersion = tagChanged ? remoteTag : (assetChanged ? $"{remoteTag}*" : remoteTag);

            return new InGameConsoleBridge.BuiltinModUpdateItem(
                Id: entry.Id,
                Name: entry.Name,
                LocalVersion: localVersion,
                RemoteVersion: remoteVersion,
                Installed: installed,
                UpdateAvailable: updateAvailable);
        }
        catch (Exception ex)
        {
            return new InGameConsoleBridge.BuiltinModUpdateItem(
                Id: entry.Id,
                Name: entry.Name,
                LocalVersion: localVersion,
                RemoteVersion: null,
                Installed: installed,
                UpdateAvailable: hasLocalMismatch,
                Error: ex.Message);
        }
    }

    private static async Task<InGameConsoleBridge.BuiltinModUpdateItem> CheckDormSkinsAsync(
        ModSnapshot snapshot,
        Func<string, string?, bool, Task<GitHubRelease?>> fetchRelease)
    {
        var cacheDir = Path.Combine(ModCatalogStore.LocalModRoot, DormSkinsId);
        var manifestPath = Path.Combine(cacheDir, DormSkinsManifestFile);
        var hasCachedManifest = File.Exists(manifestPath);
        var hasCachedPaks = Directory.Exists(cacheDir)
            && Directory.EnumerateFiles(cacheDir, "*.pak", SearchOption.TopDirectoryOnly).Any();
        var hasInstalledDorm = !string.IsNullOrWhiteSpace(snapshot.GameModsDir)
            && Directory.Exists(snapshot.GameModsDir)
            && Directory.EnumerateFiles(snapshot.GameModsDir, "ZDorm*", SearchOption.TopDirectoryOnly).Any();
        var installed = hasCachedPaks || hasInstalledDorm;

        string? localVersion = null;
        if (hasCachedManifest)
        {
            localVersion = File.GetLastWriteTimeUtc(manifestPath).ToString("yyyy-MM-dd");
        }

        try
        {
            var release = await fetchRelease(DormSkinsRepo, DormSkinsTag, false);
            if (release is null)
            {
                // Dorm skins release is optional / may not be published yet; do not surface as an error.
                return new InGameConsoleBridge.BuiltinModUpdateItem(
                    Id: DormSkinsId,
                    Name: DormSkinsName,
                    LocalVersion: localVersion,
                    RemoteVersion: null,
                    Installed: installed,
                    UpdateAvailable: false);
            }

            var manifestAsset = release.Assets.FirstOrDefault(a =>
                string.Equals(a.Name, DormSkinsManifestFile, StringComparison.OrdinalIgnoreCase));
            var remotePublished = release.PublishedAt?.UtcDateTime;
            var remoteVersion = remotePublished?.ToString("yyyy-MM-dd") ?? release.TagName;

            var updateAvailable = false;
            if (manifestAsset != null)
            {
                if (!hasCachedManifest)
                {
                    updateAvailable = true;
                }
                else
                {
                    var localInfo = new FileInfo(manifestPath);
                    if ((manifestAsset.Size > 0 && localInfo.Length != manifestAsset.Size)
                        || (remotePublished.HasValue && remotePublished.Value > localInfo.LastWriteTimeUtc.AddMinutes(1)))
                    {
                        updateAvailable = true;
                    }
                }
            }

            return new InGameConsoleBridge.BuiltinModUpdateItem(
                Id: DormSkinsId,
                Name: DormSkinsName,
                LocalVersion: localVersion,
                RemoteVersion: remoteVersion,
                Installed: installed,
                UpdateAvailable: updateAvailable);
        }
        catch (Exception ex)
        {
            return new InGameConsoleBridge.BuiltinModUpdateItem(
                Id: DormSkinsId,
                Name: DormSkinsName,
                LocalVersion: localVersion,
                RemoteVersion: null,
                Installed: installed,
                UpdateAvailable: false,
                Error: ex.Message);
        }
    }
}
