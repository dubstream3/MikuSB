using System.Text.Json.Serialization;

namespace MikuSB.SdkServer.Utils.Mods;

/// <summary>
/// Source reference for a mod project. Only entries with <c>Type == "github"</c> and a non-empty
/// GitHub URL are kept in the public <c>mod/catalog.json</c>; local/other entries live in
/// <c>mod/catalog.local.json</c> (gitignored and excluded by mikusync).
/// </summary>
public sealed class ModSourceInfo
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "other";

    [JsonPropertyName("url")]
    public string Url { get; set; } = "";

    [JsonPropertyName("repo")]
    public string Repo { get; set; } = "";

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";
}

/// <summary>
/// Online release/download metadata. Empty <see cref="Repo"/> and <see cref="DownloadUrl"/> mean
/// "placeholder only, online link not published yet" — the UI surfaces the slot without pretending
/// an active download exists, and once filled in <see cref="ModOnlineDownloadService"/> fetches it
/// through <see cref="MikuSB.Net.GitHubApi"/> with the full mirror list.
/// </summary>
public sealed class ModAssetChecksum
{
    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";
}

public sealed class ModReleaseVariant
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("label")]
    public Dictionary<string, string> Label { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("tag")]
    public string Tag { get; set; } = "";

    [JsonPropertyName("release_url")]
    public string ReleaseUrl { get; set; } = "";

    [JsonPropertyName("download_urls")]
    public List<string> DownloadUrls { get; set; } = [];

    [JsonPropertyName("checksums")]
    public Dictionary<string, ModAssetChecksum> Checksums { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ModOnlineDownloadInfo
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = "github";

    [JsonPropertyName("repo")]
    public string Repo { get; set; } = "";

    [JsonPropertyName("tag")]
    public string Tag { get; set; } = "";

    [JsonPropertyName("release_url")]
    public string ReleaseUrl { get; set; } = "";

    [JsonPropertyName("asset_pattern")]
    public string AssetPattern { get; set; } = "";

    [JsonPropertyName("download_url")]
    public string DownloadUrl { get; set; } = "";

    [JsonPropertyName("download_urls")]
    public List<string> DownloadUrls { get; set; } = [];

    [JsonPropertyName("region_download_urls")]
    public Dictionary<string, List<string>> RegionDownloadUrls { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("checksums")]
    public Dictionary<string, ModAssetChecksum> Checksums { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("default_variant")]
    public string DefaultVariant { get; set; } = "";

    [JsonPropertyName("variants")]
    public List<ModReleaseVariant> Variants { get; set; } = [];

    [JsonPropertyName("placeholder_note")]
    public string PlaceholderNote { get; set; } = "";
}

/// <summary>
/// L1 (filename regex) + L2 (unencrypted UE4 pak internal asset path regex) recognition rules.
/// </summary>
public sealed class ModMatchRules
{
    [JsonPropertyName("file_patterns")]
    public List<string> FilePatterns { get; set; } = [];

    [JsonPropertyName("exclude_file_patterns")]
    public List<string> ExcludeFilePatterns { get; set; } = [];

    [JsonPropertyName("content_any_patterns")]
    public List<string> ContentAnyPatterns { get; set; } = [];

    [JsonPropertyName("content_exclude_patterns")]
    public List<string> ContentExcludePatterns { get; set; } = [];

    [JsonPropertyName("min_content_matches")]
    public int MinContentMatches { get; set; } = 1;
}

/// <summary>
/// Unified mod project descriptor shared by <c>mod/catalog.json</c>, <c>mod/catalog.local.json</c>,
/// and user-supplied <c>mod.json</c> manifests packaged inside custom <c>.zip</c> archives.
/// </summary>
public sealed class ModCatalogEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("display_name")]
    public Dictionary<string, string> DisplayName { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("category")]
    public string Category { get; set; } = "custom";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("priority")]
    public int Priority { get; set; } = 100;

    [JsonPropertyName("source")]
    public ModSourceInfo Source { get; set; } = new();

    [JsonPropertyName("online_download")]
    public ModOnlineDownloadInfo? OnlineDownload { get; set; }

    [JsonPropertyName("match")]
    public ModMatchRules Match { get; set; } = new();

    /// <summary>
    /// When true, having this mod installed and enabled lifts <see cref="MikuSB.Data.DlcEraPolicy"/>
    /// retirement for DLC eras 1-4 so the replay page unlocks them immediately.
    /// </summary>
    [JsonPropertyName("unlocks_retired_dlc_eras")]
    public bool UnlocksRetiredDlcEras { get; set; }

    [JsonPropertyName("expected_file_count")]
    public int ExpectedFileCount { get; set; }
}

public sealed class ModCatalogDocument
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("mods")]
    public List<ModCatalogEntry> Mods { get; set; } = [];
}

/// <summary>
/// Unified <c>mod.json</c> manifest that a user can pack inside a <c>.zip</c> archive so all
/// <c>.pak</c> files in that archive are grouped as a single managed project.
/// </summary>
public sealed class ModArchiveManifest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("display_name")]
    public Dictionary<string, string> DisplayName { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("category")]
    public string Category { get; set; } = "custom";

    [JsonPropertyName("source")]
    public ModSourceInfo? Source { get; set; }

    [JsonPropertyName("files")]
    public List<string> Files { get; set; } = [];
}

/// <summary>
/// Local registry persisted in <c>mod/registry.json</c> for custom projects imported via zip+json.
/// Game-side files under <c>Game\Content\Paks\mods</c> remain the source of truth; this file only
/// supplies project grouping and metadata for custom multi-file bundles.
/// </summary>
public sealed class ModRegistryDocument
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 1;

    [JsonPropertyName("projects")]
    public List<ModRegisteredProject> Projects { get; set; } = [];

    [JsonPropertyName("selected_variants")]
    public Dictionary<string, string> SelectedVariants { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ModRegisteredProject
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("display_name")]
    public Dictionary<string, string> DisplayName { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("category")]
    public string Category { get; set; } = "custom";

    [JsonPropertyName("source")]
    public ModSourceInfo Source { get; set; } = new();

    /// <summary>Canonical active filenames (ending with <c>.pak</c>, without <c>.bak</c>).</summary>
    [JsonPropertyName("files")]
    public List<string> Files { get; set; } = [];

    [JsonPropertyName("installed_at")]
    public long InstalledAtUnix { get; set; }
}

public sealed record PakInspectionResult(
    bool Valid,
    bool IsEncrypted,
    uint Version,
    string MountPoint,
    int EntryCount,
    IReadOnlyList<string> SamplePaths,
    IReadOnlyList<string> AllPaths,
    string Error);

public sealed record ModFileView(
    string FileName,
    string ActiveName,
    bool Enabled,
    long SizeBytes,
    long ModifiedUnix,
    bool PakValid,
    bool PakEncrypted,
    uint PakVersion,
    string MountPoint,
    int EntryCount,
    string MatchMethod,
    string ParseError,
    IReadOnlyList<string> SamplePaths,
    bool ChecksumVerified = false,
    bool ChecksumMismatch = false);

public sealed record ModConflictView(
    string WithProjectId,
    string WithProjectName,
    int OverlapCount,
    IReadOnlyList<string> SamplePaths);

public sealed record ModReleaseVariantView(
    string Id,
    string Label,
    string Version,
    string Tag,
    string ReleaseUrl,
    int FileCount,
    long TotalSizeBytes);

public sealed record ModOnlineStatusView(
    bool Configured,
    bool Placeholder,
    string Provider,
    string Repo,
    string Url,
    string ReleaseUrl,
    int FileCount,
    string Note,
    string SelectedVariant = "",
    IReadOnlyList<ModReleaseVariantView>? Variants = null);

public sealed record ModProjectView(
    string Id,
    string Name,
    string DisplayName,
    string Category,
    string Description,
    string Version,
    bool Preset,
    bool Installed,
    bool Enabled,
    bool Partial,
    string MatchMethod,
    bool UnlocksRetiredDlcEras,
    int ExpectedFileCount,
    long TotalSizeBytes,
    int TotalEntries,
    bool HasEncryptedPak,
    bool HasInvalidPak,
    ModSourceInfo Source,
    ModOnlineStatusView Online,
    IReadOnlyList<ModFileView> Files,
    IReadOnlyList<ModConflictView> Conflicts,
    bool HasOutdatedPak = false);

public sealed record ModSnapshot(
    bool Ready,
    bool SetupConfigured,
    string GamePath,
    string GameModsDir,
    bool GameModsDirExists,
    string LocalModDir,
    bool GameRunning,
    [property: JsonPropertyName("dlc14_unlocked")] bool Dlc1To4Unlocked,
    [property: JsonPropertyName("dlc14_mod_installed")] bool Dlc1To4ModInstalled,
    [property: JsonPropertyName("dlc14_mod_enabled")] bool Dlc1To4ModEnabled,
    int TotalFiles,
    int EnabledFiles,
    long TotalSizeBytes,
    IReadOnlyList<ModProjectView> Projects,
    IReadOnlyList<string> IgnoredFiles);

public sealed record ModImportResult(
    bool Ok,
    string Kind,
    bool HasManifest,
    string ProjectId,
    string ProjectName,
    IReadOnlyList<string> InstalledFiles,
    IReadOnlyList<string> SkippedFiles,
    string Message,
    ModSnapshot Snapshot);

public sealed record ModDownloadStatus(
    string State,
    string ProjectId,
    string Message,
    string Host,
    bool IsMirror,
    long Bytes,
    long TotalBytes,
    long UpdatedUnix,
    int FileIndex = 0,
    int FileCount = 0,
    string CurrentFile = "");
