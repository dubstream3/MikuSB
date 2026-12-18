using System.Diagnostics;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using MikuSB.Util;

namespace MikuSB.SdkServer.Utils.Mods;

public sealed class ModOperationException : Exception
{
    public ModOperationException(string code, string message, int statusCode = 400)
        : base(message)
    {
        Code = code;
        StatusCode = statusCode;
    }

    public string Code { get; }
    public int StatusCode { get; }
}

/// <summary>
/// Core mod manager bound to the configured client's <c>Game\Content\Paks\mods</c> directory
/// (unified across CN and global installs). Game-side files are the authoritative store; the
/// server's <c>mod/</c> folder only stores JSON catalogs/registry and ephemeral temp files.
/// </summary>
public static class ModManagerService
{
    private static readonly Logger Logger = new("ModManager");
    private static readonly object OpGate = new();
    private static readonly ConcurrentDictionary<string, (long Size, long ModifiedUnix, string Sha256)> Sha256Cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly RegexOptions RxOpts = RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static volatile bool _dlc1To4Active;
    private static long _dlcProbeTicks;

    public static void Initialize()
    {
        ModCatalogStore.EnsureDirectories();
        TryEnsureGameModsDirectory();
        RefreshDlc1To4Status();
    }

    /// <summary>
    /// Called after <c>POST /api/setup/apply</c> confirms a valid client path: creates
    /// <c>Game\Content\Paks\mods</c> if missing and refreshes mod / DLC1-4 state.
    /// </summary>
    public static (bool Ready, string GameModsDir, bool Created) EnsureInitializedForConfiguredGame()
    {
        ModCatalogStore.EnsureDirectories();
        var (ready, modsDir, created) = TryEnsureGameModsDirectory();
        RefreshDlc1To4Status();
        return (ready, modsDir, created);
    }

    /// <summary>
    /// Fast runtime probe wired into <see cref="MikuSB.Data.DlcEraPolicy.IsRetiredErasModEnabled"/>.
    /// Re-checks the game's mods folder at most once every two seconds when not explicitly invalidated.
    /// </summary>
    public static bool IsDlc1To4ModActive()
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _dlcProbeTicks) > 2000)
            RefreshDlc1To4Status();
        return _dlc1To4Active;
    }

    public static void InvalidateCache()
    {
        Interlocked.Exchange(ref _dlcProbeTicks, 0);
    }

    /// <summary>
    /// Opens the configured game's <c>Game\Content\Paks\mods</c> directory in the OS file explorer
    /// (<c>explorer.exe</c> on Windows). Ensures the directory exists first when a client path is configured.
    /// </summary>
    public static string OpenGameModsDirectory()
    {
        var env = ResolveEnvironment(createDirIfConfigured: true);
        if (!env.Ready || !env.GameModsDirExists || string.IsNullOrWhiteSpace(env.GameModsDir))
            throw new ModOperationException("mods_dir_unavailable", "Game mods directory is not configured or unavailable.", 400);

        var fullPath = Path.GetFullPath(env.GameModsDir);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{fullPath}\"",
                    UseShellExecute = true
                });
            }
            else if (OperatingSystem.IsMacOS())
            {
                System.Diagnostics.Process.Start("open", fullPath);
            }
            else
            {
                System.Diagnostics.Process.Start("xdg-open", fullPath);
            }
        }
        catch (Exception ex)
        {
            throw new ModOperationException("open_dir_failed", $"Failed to open mods directory: {ex.Message}", 500);
        }

        return fullPath;
    }

    public static ModSnapshot GetSnapshot(string? lang = null, bool createDirIfConfigured = true)
    {
        lock (OpGate)
        {
            ModCatalogStore.EnsureDirectories();
            var env = ResolveEnvironment(createDirIfConfigured);
            var catalog = ModCatalogStore.LoadCatalog();
            var registry = ModCatalogStore.LoadRegistry();
            var locale = NormalizeLocale(lang);

            if (!env.Ready || !env.GameModsDirExists)
            {
                _dlc1To4Active = false;
                Interlocked.Exchange(ref _dlcProbeTicks, Environment.TickCount64);

                var emptyPresets = catalog.Select(entry => BuildUninstalledPreset(entry, locale)).ToList();
                return new ModSnapshot(
                    Ready: false,
                    SetupConfigured: env.SetupConfigured,
                    GamePath: env.GamePath,
                    GameModsDir: env.GameModsDir,
                    GameModsDirExists: env.GameModsDirExists,
                    LocalModDir: ModCatalogStore.LocalModRoot,
                    GameRunning: env.GameRunning,
                    Dlc1To4Unlocked: ConfigManager.Config.ServerOption.ServeRetiredDlcEras,
                    Dlc1To4ModInstalled: false,
                    Dlc1To4ModEnabled: false,
                    TotalFiles: 0,
                    EnabledFiles: 0,
                    TotalSizeBytes: 0,
                    Projects: emptyPresets,
                    IgnoredFiles: []);
            }

            var scanned = ScanGameModsDir(env.GameModsDir);
            var compiledCatalog = catalog.Select(entry => new CompiledCatalogRule(entry)).ToList();

            // Index custom registered files (active pak filename -> project).
            var registeredByFile = new Dictionary<string, ModRegisteredProject>(StringComparer.OrdinalIgnoreCase);
            foreach (var reg in registry.Projects)
            {
                foreach (var f in reg.Files)
                {
                    if (!string.IsNullOrWhiteSpace(f))
                        registeredByFile[f.Trim()] = reg;
                }
            }

            var presetBuckets = new Dictionary<string, List<ScannedModEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in catalog)
                presetBuckets[entry.Id] = [];

            var registeredBuckets = new Dictionary<string, List<ScannedModEntry>>(StringComparer.OrdinalIgnoreCase);
            var looseEntries = new List<ScannedModEntry>();

            foreach (var item in scanned.Files)
            {
                // 1. Explicit custom zip+mod.json registration takes precedence.
                if (registeredByFile.TryGetValue(item.ActiveName, out var regProject))
                {
                    item.MatchMethod = "manifest";
                    if (!registeredBuckets.TryGetValue(regProject.Id, out var list))
                        registeredBuckets[regProject.Id] = list = [];
                    list.Add(item);
                    continue;
                }

                // 2. Preset catalog matching: L1 filename patterns first, then L2 unencrypted pak asset paths.
                CompiledCatalogRule? matchedRule = null;
                var matchMethod = "";
                foreach (var rule in compiledCatalog)
                {
                    if (rule.MatchesFilename(item.ActiveName))
                    {
                        matchedRule = rule;
                        matchMethod = "filename";
                        break;
                    }
                }

                if (matchedRule is null && item.Inspection.Valid && !item.Inspection.IsEncrypted)
                {
                    foreach (var rule in compiledCatalog)
                    {
                        if (rule.MatchesContent(item.ActiveName, item.Inspection.AllPaths))
                        {
                            matchedRule = rule;
                            matchMethod = "pak_content";
                            break;
                        }
                    }
                }

                if (matchedRule is not null)
                {
                    item.MatchMethod = matchMethod;
                    presetBuckets[matchedRule.Entry.Id].Add(item);
                    continue;
                }

                // 3. Unmatched loose pak file => single-file custom entry.
                item.MatchMethod = "loose";
                looseEntries.Add(item);
            }

            // Build preliminary project records together with their enabled asset sets for L2 conflict analysis.
            var rawProjects = new List<RawProject>();

            foreach (var entry in catalog)
            {
                var files = presetBuckets[entry.Id];
                var activeVariant = ModCatalogStore.ResolveActiveVariant(entry);
                var effectiveVersion = !string.IsNullOrWhiteSpace(activeVariant?.Version) ? activeVariant.Version : entry.Version;
                var effectiveSource = ResolveEffectiveSource(entry.Source, activeVariant);
                var effectiveChecksums = activeVariant is { Checksums.Count: > 0 }
                    ? activeVariant.Checksums
                    : entry.OnlineDownload?.Checksums;

                rawProjects.Add(new RawProject(
                    Id: entry.Id,
                    Name: entry.Name,
                    DisplayName: ResolveDisplayName(entry.DisplayName, entry.Name, locale),
                    Category: entry.Category,
                    Description: entry.Description,
                    Version: effectiveVersion,
                    Preset: true,
                    UnlocksRetiredDlcEras: entry.UnlocksRetiredDlcEras,
                    ExpectedFileCount: entry.ExpectedFileCount,
                    Source: effectiveSource,
                    Online: BuildOnlineStatus(entry.OnlineDownload, entry.ExpectedFileCount, activeVariant, locale),
                    Files: files,
                    Checksums: effectiveChecksums));
            }

            foreach (var reg in registry.Projects)
            {
                if (!registeredBuckets.TryGetValue(reg.Id, out var files) || files.Count == 0)
                    continue;

                rawProjects.Add(new RawProject(
                    Id: reg.Id,
                    Name: reg.Name,
                    DisplayName: ResolveDisplayName(reg.DisplayName, reg.Name, locale),
                    Category: string.IsNullOrWhiteSpace(reg.Category) ? "custom" : reg.Category,
                    Description: reg.Description,
                    Version: reg.Version,
                    Preset: false,
                    UnlocksRetiredDlcEras: false,
                    ExpectedFileCount: reg.Files.Count,
                    Source: reg.Source ?? new ModSourceInfo { Type = "other", Label = "Local" },
                    Online: EmptyOnlineStatus(),
                    Files: files));
            }

            foreach (var loose in looseEntries.OrderBy(item => item.ActiveName, StringComparer.OrdinalIgnoreCase))
            {
                var baseName = Path.GetFileNameWithoutExtension(loose.ActiveName);
                rawProjects.Add(new RawProject(
                    Id: MakeLooseId(loose.ActiveName),
                    Name: baseName,
                    DisplayName: baseName,
                    Category: "custom",
                    Description: "",
                    Version: "",
                    Preset: false,
                    UnlocksRetiredDlcEras: false,
                    ExpectedFileCount: 1,
                    Source: new ModSourceInfo { Type = "other", Label = "Local" },
                    Online: EmptyOnlineStatus(),
                    Files: [loose]));
            }

            // L2 cross-project asset overlap detection across enabled valid paks.
            var conflictsByProject = ComputeAssetConflicts(rawProjects);

            var projectViews = new List<ModProjectView>(rawProjects.Count);
            var dlcInstalled = false;
            var dlcEnabled = false;

            foreach (var proj in rawProjects)
            {
                var orderedFiles = proj.Files
                    .OrderBy(f => f.ActiveName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var installed = orderedFiles.Count > 0;
                var enabledCount = orderedFiles.Count(f => f.Enabled);
                var enabled = installed && enabledCount == orderedFiles.Count;
                var partial = installed && enabledCount > 0 && enabledCount < orderedFiles.Count;

                var hasEncrypted = orderedFiles.Any(f => f.Inspection.IsEncrypted);
                var hasInvalid = orderedFiles.Any(f => !f.Inspection.Valid);

                if (proj.UnlocksRetiredDlcEras && installed)
                {
                    dlcInstalled = true;
                    // Active when all files belonging to the DLC1-4 pack are enabled and valid/unencrypted.
                    if (enabled && !hasEncrypted && !hasInvalid)
                        dlcEnabled = true;
                }

                var methods = orderedFiles.Select(f => f.MatchMethod).Where(m => m.Length > 0).Distinct().ToList();
                var methodSummary = methods.Count == 0 ? "none" : string.Join(",", methods);

                var fileViews = orderedFiles.Select(f =>
                {
                    var (checksumVerified, checksumMismatch) = EvaluateFileChecksum(f, proj.Checksums);
                    return new ModFileView(
                        FileName: f.FileName,
                        ActiveName: f.ActiveName,
                        Enabled: f.Enabled,
                        SizeBytes: f.SizeBytes,
                        ModifiedUnix: f.ModifiedUnix,
                        PakValid: f.Inspection.Valid,
                        PakEncrypted: f.Inspection.IsEncrypted,
                        PakVersion: f.Inspection.Version,
                        MountPoint: f.Inspection.MountPoint,
                        EntryCount: f.Inspection.EntryCount,
                        MatchMethod: f.MatchMethod,
                        ParseError: f.Inspection.Error,
                        SamplePaths: f.Inspection.SamplePaths,
                        ChecksumVerified: checksumVerified,
                        ChecksumMismatch: checksumMismatch);
                }).ToList();

                var hasOutdated = fileViews.Any(f => f.ChecksumMismatch);

                conflictsByProject.TryGetValue(proj.Id, out var conflicts);
                projectViews.Add(new ModProjectView(
                    Id: proj.Id,
                    Name: proj.Name,
                    DisplayName: proj.DisplayName,
                    Category: proj.Category,
                    Description: proj.Description,
                    Version: proj.Version,
                    Preset: proj.Preset,
                    Installed: installed,
                    Enabled: enabled,
                    Partial: partial,
                    MatchMethod: methodSummary,
                    UnlocksRetiredDlcEras: proj.UnlocksRetiredDlcEras,
                    ExpectedFileCount: proj.ExpectedFileCount,
                    TotalSizeBytes: orderedFiles.Sum(f => f.SizeBytes),
                    TotalEntries: orderedFiles.Sum(f => f.Inspection.EntryCount),
                    HasEncryptedPak: hasEncrypted,
                    HasInvalidPak: hasInvalid,
                    Source: proj.Source,
                    Online: proj.Online,
                    Files: fileViews,
                    Conflicts: conflicts ?? [],
                    HasOutdatedPak: hasOutdated));
            }

            _dlc1To4Active = dlcEnabled;
            Interlocked.Exchange(ref _dlcProbeTicks, Environment.TickCount64);

            return new ModSnapshot(
                Ready: true,
                SetupConfigured: env.SetupConfigured,
                GamePath: env.GamePath,
                GameModsDir: env.GameModsDir,
                GameModsDirExists: env.GameModsDirExists,
                LocalModDir: ModCatalogStore.LocalModRoot,
                GameRunning: env.GameRunning,
                Dlc1To4Unlocked: dlcEnabled || ConfigManager.Config.ServerOption.ServeRetiredDlcEras,
                Dlc1To4ModInstalled: dlcInstalled,
                Dlc1To4ModEnabled: dlcEnabled,
                TotalFiles: scanned.Files.Count,
                EnabledFiles: scanned.Files.Count(f => f.Enabled),
                TotalSizeBytes: scanned.Files.Sum(f => f.SizeBytes),
                Projects: projectViews,
                IgnoredFiles: scanned.IgnoredFiles);
        }
    }

    /// <summary>
    /// Master switch for a mod project: enables by stripping <c>.bak</c> from all project files,
    /// disables by appending <c>.bak</c> to all project files (atomic rollback on partial failure).
    /// </summary>
    public static ModSnapshot SetProjectEnabled(string projectId, bool enabled, string? lang = null)
    {
        if (string.IsNullOrWhiteSpace(projectId))
            throw new ModOperationException("invalid_arguments", "project id is required");

        lock (OpGate)
        {
            var before = GetSnapshot(lang, createDirIfConfigured: true);
            if (!before.Ready)
                throw new ModOperationException("setup_required", "Game path is not configured yet.");

            var project = before.Projects.FirstOrDefault(p =>
                string.Equals(p.Id, projectId, StringComparison.OrdinalIgnoreCase));
            if (project is null)
                throw new ModOperationException("not_found", $"Mod project '{projectId}' was not found.", 404);
            if (!project.Installed || project.Files.Count == 0)
                throw new ModOperationException("not_installed", $"Mod project '{project.DisplayName}' is not installed.");

            var moves = new List<(string Src, string Dst)>();
            foreach (var file in project.Files)
            {
                var currentPath = Path.Combine(before.GameModsDir, file.FileName);
                var targetName = enabled ? file.ActiveName : file.ActiveName + ".bak";
                var targetPath = Path.Combine(before.GameModsDir, targetName);
                if (string.Equals(currentPath, targetPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                moves.Add((currentPath, targetPath));
            }

            var completed = new List<(string Src, string Dst)>();
            try
            {
                foreach (var (src, dst) in moves)
                {
                    if (!File.Exists(src))
                        continue;
                    File.Move(src, dst, overwrite: true);
                    completed.Add((src, dst));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best-effort rollback so multi-pak presets like Anti-Amend do not end up half-toggled.
                for (var i = completed.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (File.Exists(completed[i].Dst))
                            File.Move(completed[i].Dst, completed[i].Src, overwrite: true);
                    }
                    catch
                    {
                        // Ignore secondary rollback failures.
                    }
                }

                var running = IsGameProcessRunning(before.GamePath);
                throw new ModOperationException(
                    running ? "game_running" : "file_locked",
                    running
                        ? "Game.exe is currently running and holds a lock on the pak file. Close the game first."
                        : $"Could not rename mod file: {ex.Message}",
                    409);
            }

            Logger.Info($"[mods] {(enabled ? "enabled" : "disabled")} project={project.Id} files={completed.Count}");
            InvalidateCache();
            return GetSnapshot(lang, createDirIfConfigured: true);
        }
    }

    /// <summary>
    /// Permanently deletes all files belonging to a mod project from the game's <c>mods</c> directory
    /// and removes its custom registry entry if applicable.
    /// </summary>
    public static ModSnapshot DeleteProject(string projectId, string? lang = null)
    {
        if (string.IsNullOrWhiteSpace(projectId))
            throw new ModOperationException("invalid_arguments", "project id is required");

        lock (OpGate)
        {
            var before = GetSnapshot(lang, createDirIfConfigured: true);
            if (!before.Ready)
                throw new ModOperationException("setup_required", "Game path is not configured yet.");

            var project = before.Projects.FirstOrDefault(p =>
                string.Equals(p.Id, projectId, StringComparison.OrdinalIgnoreCase));
            if (project is null)
                throw new ModOperationException("not_found", $"Mod project '{projectId}' was not found.", 404);
            if (!project.Installed || project.Files.Count == 0)
            {
                ModCatalogStore.RemoveRegisteredProject(project.Id);
                return GetSnapshot(lang, createDirIfConfigured: true);
            }

            var deleted = 0;
            try
            {
                foreach (var file in project.Files)
                {
                    var path = Path.Combine(before.GameModsDir, file.FileName);
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                        deleted++;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var running = IsGameProcessRunning(before.GamePath);
                throw new ModOperationException(
                    running ? "game_running" : "file_locked",
                    running
                        ? "Game.exe is currently running and holds a lock on the pak file. Close the game first."
                        : $"Could not delete mod file: {ex.Message}",
                    409);
            }

            if (!project.Preset)
                ModCatalogStore.RemoveRegisteredProject(project.Id);

            Logger.Info($"[mods] deleted project={project.Id} files={deleted}");
            InvalidateCache();
            return GetSnapshot(lang, createDirIfConfigured: true);
        }
    }

    /// <summary>
    /// Imports a web-uploaded <c>.pak</c> or <c>.zip</c> stream into the game's <c>mods</c> folder,
    /// using <c>mod/temp/</c> strictly as ephemeral staging that is always cleaned up afterwards.
    /// </summary>
    public static async Task<ModImportResult> ImportStreamAsync(
        string originalFileName,
        Stream content,
        string? lang = null,
        CancellationToken cancellationToken = default)
    {
        ModCatalogStore.EnsureDirectories();
        var env = ResolveEnvironment(createDirIfConfigured: true);
        if (!env.Ready || !env.GameModsDirExists)
            throw new ModOperationException("setup_required", "Game path is not configured yet.");

        var safeName = SanitizeFileName(originalFileName);
        if (safeName.Length == 0)
            throw new ModOperationException("invalid_file", "File name is empty.");

        var ext = Path.GetExtension(safeName).ToLowerInvariant();
        if (ext is not (".pak" or ".zip"))
            throw new ModOperationException("unsupported_format", "Only .pak and .zip files are supported.");

        var workDir = Path.Combine(ModCatalogStore.TempDir, "imp-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(workDir);
        var tempFile = Path.Combine(workDir, safeName);

        try
        {
            await using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await content.CopyToAsync(fs, cancellationToken);
            }

            return ImportPreparedFile(tempFile, safeName, lang);
        }
        finally
        {
            TryDeleteDirectory(workDir);
        }
    }

    /// <summary>
    /// Imports a locally staged <c>.pak</c> or <c>.zip</c> file (used by online mirror downloads).
    /// </summary>
    public static ModImportResult ImportPreparedFile(string stagedFilePath, string originalFileName, string? lang = null)
    {
        var safeName = SanitizeFileName(originalFileName);
        var ext = Path.GetExtension(safeName).ToLowerInvariant();
        if (ext is not (".pak" or ".zip"))
            throw new ModOperationException("unsupported_format", "Only .pak and .zip files are supported.");

        lock (OpGate)
        {
            var env = ResolveEnvironment(createDirIfConfigured: true);
            if (!env.Ready || !env.GameModsDirExists)
                throw new ModOperationException("setup_required", "Game path is not configured yet.");

            if (ext == ".pak")
                return ImportSinglePakLocked(stagedFilePath, safeName, env, lang);

            return ImportZipArchiveLocked(stagedFilePath, safeName, env, lang);
        }
    }

    private static ModImportResult ImportSinglePakLocked(
        string stagedPakPath,
        string safeFileName,
        ModEnvironment env,
        string? lang)
    {
        var inspection = Ue4PakInspector.Inspect(stagedPakPath);
        if (inspection.IsEncrypted)
            throw new ModOperationException("encrypted_pak", $"'{safeFileName}' has an encrypted pak index. Only unencrypted mod paks are supported.");
        if (!inspection.Valid)
            throw new ModOperationException("invalid_pak", $"'{safeFileName}' is not a valid UE4 pak file: {inspection.Error}");

        var destPath = Path.Combine(env.GameModsDir, safeFileName);
        var bakPath = destPath + ".bak";
        CopyOverwriteWithLockCheck(stagedPakPath, destPath, bakPath, env.GamePath);

        Logger.Info($"[mods] imported pak={safeFileName} entries={inspection.EntryCount} ver={inspection.Version}");
        InvalidateCache();
        var snapshot = GetSnapshot(lang, createDirIfConfigured: true);

        var matched = snapshot.Projects.FirstOrDefault(p =>
            p.Files.Any(f => string.Equals(f.ActiveName, safeFileName, StringComparison.OrdinalIgnoreCase)));

        return new ModImportResult(
            Ok: true,
            Kind: "pak",
            HasManifest: false,
            ProjectId: matched?.Id ?? MakeLooseId(safeFileName),
            ProjectName: matched?.DisplayName ?? Path.GetFileNameWithoutExtension(safeFileName),
            InstalledFiles: [safeFileName],
            SkippedFiles: [],
            Message: $"Imported {safeFileName} ({inspection.EntryCount} entries).",
            Snapshot: snapshot);
    }

    private static ModImportResult ImportZipArchiveLocked(
        string zipFilePath,
        string zipFileName,
        ModEnvironment env,
        string? lang)
    {
        var extractDir = Path.Combine(Path.GetDirectoryName(zipFilePath)!, "extract");
        Directory.CreateDirectory(extractDir);

        var extractedPaks = new List<(string SafeName, string FullPath, PakInspectionResult Inspection)>();
        var skippedFiles = new List<string>();
        string? manifestPath = null;

        try
        {
            using var archive = ZipFile.OpenRead(zipFilePath);
            var fullExtractRoot = Path.GetFullPath(extractDir) + Path.DirectorySeparatorChar;
            var index = 0;

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name))
                    continue; // Directory entry.

                // Normalize relative path and guard against Zip Slip.
                var normalizedRel = entry.FullName.Replace('\\', '/').TrimStart('/');
                if (normalizedRel.Contains("../", StringComparison.Ordinal) || normalizedRel.StartsWith("..", StringComparison.Ordinal))
                    throw new ModOperationException("invalid_archive", $"Archive contains unsafe path '{entry.FullName}'.");

                var fileName = SanitizeFileName(entry.Name);
                if (fileName.Length == 0)
                    continue;

                var lower = fileName.ToLowerInvariant();
                if (lower == "mod.json")
                {
                    var depth = normalizedRel.Count(c => c == '/');
                    if (depth <= 1 && manifestPath is null)
                    {
                        var target = Path.GetFullPath(Path.Combine(extractDir, "mod.json"));
                        if (!target.StartsWith(fullExtractRoot, StringComparison.OrdinalIgnoreCase))
                            throw new ModOperationException("invalid_archive", "Unsafe manifest path.");
                        entry.ExtractToFile(target, overwrite: true);
                        manifestPath = target;
                    }
                    continue;
                }

                if (!lower.EndsWith(".pak", StringComparison.Ordinal))
                {
                    skippedFiles.Add(entry.FullName);
                    continue;
                }

                var staged = Path.GetFullPath(Path.Combine(extractDir, $"{index++:D4}_{fileName}"));
                if (!staged.StartsWith(fullExtractRoot, StringComparison.OrdinalIgnoreCase))
                    throw new ModOperationException("invalid_archive", "Unsafe pak extraction path.");

                entry.ExtractToFile(staged, overwrite: true);
                var inspection = Ue4PakInspector.Inspect(staged);
                if (inspection.IsEncrypted)
                    throw new ModOperationException("encrypted_pak", $"Archive contains encrypted pak '{fileName}'. Only unencrypted mod paks are supported.");
                if (!inspection.Valid)
                    throw new ModOperationException("invalid_pak", $"Archive contains invalid UE4 pak '{fileName}': {inspection.Error}");

                // Deduplicate identical target pak names inside the same zip (last wins).
                extractedPaks.RemoveAll(item => string.Equals(item.SafeName, fileName, StringComparison.OrdinalIgnoreCase));
                extractedPaks.Add((fileName, staged, inspection));
            }
        }
        catch (InvalidDataException ex)
        {
            throw new ModOperationException("invalid_archive", $"Invalid zip archive: {ex.Message}");
        }

        if (extractedPaks.Count == 0)
            throw new ModOperationException("no_paks_found", "The zip archive does not contain any valid unencrypted .pak files.");

        ModArchiveManifest? manifest = null;
        if (manifestPath is not null)
        {
            try
            {
                manifest = JsonSerializer.Deserialize<ModArchiveManifest>(File.ReadAllText(manifestPath), ManifestJsonOptions);
            }
            catch (Exception ex)
            {
                throw new ModOperationException("invalid_manifest", $"Failed to parse mod.json inside zip: {ex.Message}");
            }

            if (manifest is null || (string.IsNullOrWhiteSpace(manifest.Id) && string.IsNullOrWhiteSpace(manifest.Name)))
                throw new ModOperationException("invalid_manifest", "mod.json must declare at least 'id' or 'name'.");
        }

        var installedNames = new List<string>(extractedPaks.Count);
        foreach (var pak in extractedPaks)
        {
            var destPath = Path.Combine(env.GameModsDir, pak.SafeName);
            var bakPath = destPath + ".bak";
            CopyOverwriteWithLockCheck(pak.FullPath, destPath, bakPath, env.GamePath);
            installedNames.Add(pak.SafeName);
        }

        var projectId = "";
        var projectName = "";
        if (manifest is not null)
        {
            var fallbackBase = Path.GetFileNameWithoutExtension(zipFileName);
            projectName = string.IsNullOrWhiteSpace(manifest.Name) ? fallbackBase : manifest.Name.Trim();
            projectId = Slugify(string.IsNullOrWhiteSpace(manifest.Id) ? projectName : manifest.Id);

            // Avoid colliding with built-in preset IDs unless the user intentionally names one.
            var catalog = ModCatalogStore.LoadCatalog();
            var isPresetId = catalog.Any(c => string.Equals(c.Id, projectId, StringComparison.OrdinalIgnoreCase));
            if (!isPresetId)
            {
                var registered = new ModRegisteredProject
                {
                    Id = projectId,
                    Name = projectName,
                    DisplayName = manifest.DisplayName ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    Version = manifest.Version?.Trim() ?? "",
                    Description = manifest.Description?.Trim() ?? "",
                    Category = string.IsNullOrWhiteSpace(manifest.Category) ? "custom" : manifest.Category.Trim(),
                    Source = manifest.Source ?? new ModSourceInfo { Type = "other", Label = "Local" },
                    Files = installedNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    InstalledAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                };
                ModCatalogStore.UpsertRegisteredProject(registered);
            }
        }

        Logger.Info($"[mods] imported zip={zipFileName} manifest={manifest is not null} paks={installedNames.Count}");
        InvalidateCache();
        var snapshot = GetSnapshot(lang, createDirIfConfigured: true);

        if (projectId.Length == 0)
        {
            var firstMatched = snapshot.Projects.FirstOrDefault(p =>
                p.Files.Any(f => installedNames.Contains(f.ActiveName, StringComparer.OrdinalIgnoreCase)));
            projectId = firstMatched?.Id ?? "";
            projectName = firstMatched?.DisplayName ?? Path.GetFileNameWithoutExtension(zipFileName);
        }

        return new ModImportResult(
            Ok: true,
            Kind: "zip",
            HasManifest: manifest is not null,
            ProjectId: projectId,
            ProjectName: projectName,
            InstalledFiles: installedNames,
            SkippedFiles: skippedFiles,
            Message: manifest is not null
                ? $"Imported project '{projectName}' ({installedNames.Count} pak file(s))."
                : $"Extracted {installedNames.Count} pak file(s) into mods folder.",
            Snapshot: snapshot);
    }

    private static void CopyOverwriteWithLockCheck(string src, string destPak, string destBak, string gamePath)
    {
        try
        {
            File.Copy(src, destPak, overwrite: true);
            if (File.Exists(destBak))
                File.Delete(destBak);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var running = IsGameProcessRunning(gamePath);
            throw new ModOperationException(
                running ? "game_running" : "file_locked",
                running
                    ? "Game.exe is currently running and holds a lock on the target pak file. Close the game first."
                    : $"Could not write mod file '{Path.GetFileName(destPak)}': {ex.Message}",
                409);
        }
    }

    private static void RefreshDlc1To4Status()
    {
        try
        {
            var snapshot = GetSnapshot(null, createDirIfConfigured: false);
            _dlc1To4Active = snapshot.Dlc1To4ModEnabled;
            Interlocked.Exchange(ref _dlcProbeTicks, Environment.TickCount64);
        }
        catch
        {
            Interlocked.Exchange(ref _dlcProbeTicks, Environment.TickCount64);
        }
    }

    private sealed record ModEnvironment(
        bool Ready,
        bool SetupConfigured,
        string GamePath,
        string GameModsDir,
        bool GameModsDirExists,
        bool GameRunning);

    private static ModEnvironment ResolveEnvironment(bool createDirIfConfigured)
    {
        var config = ConfigManager.Config;
        var gamePath = config.Loader.GamePath ?? "";
        var probe = SetupService.Probe(gamePath);
        var region = SetupService.ResolveRegion(config.Loader.Region, config.Loader.Arguments);
        var setupConfigured = SetupService.IsConfigured(region, gamePath) && probe.Valid;

        // Unified across CN and global clients: <UserDir>\Game\Content\Paks\mods
        var modsDir = probe.Valid && !string.IsNullOrWhiteSpace(probe.Paks)
            ? Path.Combine(probe.Paks, "mods")
            : "";

        var exists = modsDir.Length > 0 && Directory.Exists(modsDir);
        if (setupConfigured && modsDir.Length > 0 && !exists && createDirIfConfigured)
        {
            try
            {
                Directory.CreateDirectory(modsDir);
                exists = true;
                Logger.Info($"[mods] created game mods directory: {modsDir}");
            }
            catch (Exception ex)
            {
                Logger.Warn($"[mods] could not create game mods directory {modsDir}: {ex.Message}");
            }
        }

        return new ModEnvironment(
            Ready: setupConfigured && modsDir.Length > 0,
            SetupConfigured: setupConfigured,
            GamePath: probe.Exe.Length > 0 ? probe.Exe : gamePath,
            GameModsDir: modsDir,
            GameModsDirExists: exists,
            GameRunning: probe.Exe.Length > 0 && IsGameProcessRunning(probe.Exe));
    }

    private static (bool Ready, string ModsDir, bool Created) TryEnsureGameModsDirectory()
    {
        var config = ConfigManager.Config;
        var probe = SetupService.Probe(config.Loader.GamePath);
        var region = SetupService.ResolveRegion(config.Loader.Region, config.Loader.Arguments);
        if (!SetupService.IsConfigured(region, config.Loader.GamePath) || !probe.Valid || string.IsNullOrWhiteSpace(probe.Paks))
            return (false, "", false);

        var modsDir = Path.Combine(probe.Paks, "mods");
        if (Directory.Exists(modsDir))
            return (true, modsDir, false);

        try
        {
            Directory.CreateDirectory(modsDir);
            Logger.Info($"[mods] created game mods directory: {modsDir}");
            return (true, modsDir, true);
        }
        catch (Exception ex)
        {
            Logger.Warn($"[mods] could not create game mods directory {modsDir}: {ex.Message}");
            return (false, modsDir, false);
        }
    }

    private sealed class ScannedModEntry
    {
        public required string FileName { get; init; }
        public required string ActiveName { get; init; }
        public required string FullPath { get; init; }
        public required bool Enabled { get; init; }
        public required long SizeBytes { get; init; }
        public required long ModifiedUnix { get; init; }
        public required PakInspectionResult Inspection { get; init; }
        public string MatchMethod { get; set; } = "";
    }

    private sealed record ScanResult(List<ScannedModEntry> Files, List<string> IgnoredFiles);

    private static ScanResult ScanGameModsDir(string modsDir)
    {
        var files = new List<ScannedModEntry>();
        var ignored = new List<string>();

        if (!Directory.Exists(modsDir))
            return new ScanResult(files, ignored);

        foreach (var path in Directory.EnumerateFiles(modsDir, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(path);
            if (name.Equals("Patch_MikuEra_Overlay_200_P.pak", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Patch_MikuEra_Overlay_200_P.pak.tmp", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Patch_MikuEra_Login_100_P.pak", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Patch_MikuEra_Login_100_P.pak.tmp", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            bool enabled;
            string activeName;

            if (name.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))
            {
                enabled = true;
                activeName = name;
            }
            else if (name.EndsWith(".pak.bak", StringComparison.OrdinalIgnoreCase))
            {
                enabled = false;
                activeName = name[..^4];
            }
            else
            {
                ignored.Add(name);
                continue;
            }

            var info = new FileInfo(path);
            var inspection = Ue4PakInspector.Inspect(path);
            files.Add(new ScannedModEntry
            {
                FileName = name,
                ActiveName = activeName,
                FullPath = path,
                Enabled = enabled,
                SizeBytes = info.Exists ? info.Length : 0,
                ModifiedUnix = info.Exists ? new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeSeconds() : 0,
                Inspection = inspection
            });
        }

        return new ScanResult(files, ignored);
    }

    private sealed class CompiledCatalogRule
    {
        public ModCatalogEntry Entry { get; }
        private readonly List<Regex> _fileIncludes;
        private readonly List<Regex> _fileExcludes;
        private readonly List<Regex> _contentIncludes;
        private readonly List<Regex> _contentExcludes;
        private readonly int _minContentMatches;

        public CompiledCatalogRule(ModCatalogEntry entry)
        {
            Entry = entry;
            _fileIncludes = CompileList(entry.Match?.FilePatterns);
            _fileExcludes = CompileList(entry.Match?.ExcludeFilePatterns);
            _contentIncludes = CompileList(entry.Match?.ContentAnyPatterns);
            _contentExcludes = CompileList(entry.Match?.ContentExcludePatterns);
            _minContentMatches = Math.Max(1, entry.Match?.MinContentMatches ?? 1);
        }

        public bool IsFileExcluded(string activeFileName) =>
            _fileExcludes.Any(rx => rx.IsMatch(activeFileName));

        public bool MatchesFilename(string activeFileName)
        {
            if (_fileIncludes.Count == 0)
                return false;
            if (IsFileExcluded(activeFileName))
                return false;
            return _fileIncludes.Any(rx => rx.IsMatch(activeFileName));
        }

        public bool MatchesContent(string activeFileName, IReadOnlyList<string> paths)
        {
            if (IsFileExcluded(activeFileName))
                return false;
            if (_contentIncludes.Count == 0 || paths.Count == 0)
                return false;

            if (_contentExcludes.Count > 0)
            {
                foreach (var path in paths)
                {
                    if (_contentExcludes.Any(rx => rx.IsMatch(path)))
                        return false;
                }
            }

            var hits = 0;
            foreach (var path in paths)
            {
                if (_contentIncludes.Any(rx => rx.IsMatch(path)))
                {
                    hits++;
                    if (hits >= _minContentMatches)
                        return true;
                }
            }

            return false;
        }

        private static List<Regex> CompileList(List<string>? patterns)
        {
            var list = new List<Regex>();
            if (patterns is null) return list;
            foreach (var pattern in patterns)
            {
                if (string.IsNullOrWhiteSpace(pattern)) continue;
                try
                {
                    list.Add(new Regex(pattern, RxOpts));
                }
                catch
                {
                    // Skip malformed regex entries so one bad rule never breaks scanning.
                }
            }
            return list;
        }
    }

    private sealed record RawProject(
        string Id,
        string Name,
        string DisplayName,
        string Category,
        string Description,
        string Version,
        bool Preset,
        bool UnlocksRetiredDlcEras,
        int ExpectedFileCount,
        ModSourceInfo Source,
        ModOnlineStatusView Online,
        List<ScannedModEntry> Files,
        IReadOnlyDictionary<string, ModAssetChecksum>? Checksums = null);

    private static (bool Verified, bool Mismatch) EvaluateFileChecksum(
        ScannedModEntry file,
        IReadOnlyDictionary<string, ModAssetChecksum>? checksums)
    {
        if (checksums is null || !checksums.TryGetValue(file.ActiveName, out var expected))
            return (false, false);

        if (expected.Size > 0 && file.SizeBytes != expected.Size)
            return (false, true);

        var expectedSha = ModCatalogStore.NormalizeSha256(expected.Sha256);
        if (string.IsNullOrEmpty(expectedSha))
            return (expected.Size > 0, false);

        if (!Sha256Cache.TryGetValue(file.FullPath, out var cached)
            || cached.Size != file.SizeBytes
            || cached.ModifiedUnix != file.ModifiedUnix)
        {
            var actualSha = ModCatalogStore.ComputeFileSha256(file.FullPath);
            cached = (file.SizeBytes, file.ModifiedUnix, actualSha);
            Sha256Cache[file.FullPath] = cached;
        }

        return string.Equals(cached.Sha256, expectedSha, StringComparison.OrdinalIgnoreCase)
            ? (true, false)
            : (false, true);
    }

    private static Dictionary<string, List<ModConflictView>> ComputeAssetConflicts(List<RawProject> projects)
    {
        var result = new Dictionary<string, List<ModConflictView>>(StringComparer.OrdinalIgnoreCase);

        // Map normalized UE asset path -> list of enabled projects touching that path.
        var pathOwners = new Dictionary<string, List<RawProject>>(StringComparer.OrdinalIgnoreCase);
        foreach (var proj in projects)
        {
            var seenInProj = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in proj.Files)
            {
                if (!file.Enabled || !file.Inspection.Valid || file.Inspection.IsEncrypted)
                    continue;
                foreach (var assetPath in file.Inspection.AllPaths)
                {
                    if (!seenInProj.Add(assetPath))
                        continue;
                    if (!pathOwners.TryGetValue(assetPath, out var owners))
                        pathOwners[assetPath] = owners = [];
                    owners.Add(proj);
                }
            }
        }

        var pairOverlaps = new Dictionary<(string A, string B), List<string>>();
        var projectById = projects.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var (assetPath, owners) in pathOwners)
        {
            if (owners.Count < 2)
                continue;
            for (var i = 0; i < owners.Count; i++)
            {
                for (var j = i + 1; j < owners.Count; j++)
                {
                    var a = owners[i].Id;
                    var b = owners[j].Id;
                    var key = string.Compare(a, b, StringComparison.OrdinalIgnoreCase) < 0 ? (a, b) : (b, a);
                    if (!pairOverlaps.TryGetValue(key, out var list))
                        pairOverlaps[key] = list = [];
                    list.Add(assetPath);
                }
            }
        }

        foreach (var ((a, b), paths) in pairOverlaps)
        {
            var sample = paths.Take(8).ToArray();
            AddConflict(result, a, b, projectById[b].DisplayName, paths.Count, sample);
            AddConflict(result, b, a, projectById[a].DisplayName, paths.Count, sample);
        }

        return result;
    }

    private static void AddConflict(
        Dictionary<string, List<ModConflictView>> map,
        string ownerId,
        string otherId,
        string otherName,
        int count,
        IReadOnlyList<string> sample)
    {
        if (!map.TryGetValue(ownerId, out var list))
            map[ownerId] = list = [];
        list.Add(new ModConflictView(otherId, otherName, count, sample));
    }

    private static ModProjectView BuildUninstalledPreset(ModCatalogEntry entry, string locale)
    {
        var activeVariant = ModCatalogStore.ResolveActiveVariant(entry);
        var effectiveVersion = !string.IsNullOrWhiteSpace(activeVariant?.Version) ? activeVariant.Version : entry.Version;
        var effectiveSource = ResolveEffectiveSource(entry.Source, activeVariant);
        return new(
            Id: entry.Id,
            Name: entry.Name,
            DisplayName: ResolveDisplayName(entry.DisplayName, entry.Name, locale),
            Category: entry.Category,
            Description: entry.Description,
            Version: effectiveVersion,
            Preset: true,
            Installed: false,
            Enabled: false,
            Partial: false,
            MatchMethod: "none",
            UnlocksRetiredDlcEras: entry.UnlocksRetiredDlcEras,
            ExpectedFileCount: entry.ExpectedFileCount,
            TotalSizeBytes: 0,
            TotalEntries: 0,
            HasEncryptedPak: false,
            HasInvalidPak: false,
            Source: effectiveSource,
            Online: BuildOnlineStatus(entry.OnlineDownload, entry.ExpectedFileCount, activeVariant, locale),
            Files: [],
            Conflicts: []);
    }

    private static ModSourceInfo ResolveEffectiveSource(ModSourceInfo? source, ModReleaseVariant? variant)
    {
        var baseSource = source ?? new ModSourceInfo();
        if (variant is null || string.IsNullOrWhiteSpace(variant.ReleaseUrl))
            return baseSource;
        return new ModSourceInfo
        {
            Type = baseSource.Type,
            Url = variant.ReleaseUrl,
            Repo = baseSource.Repo,
            Label = baseSource.Label
        };
    }

    private static ModOnlineStatusView BuildOnlineStatus(
        ModOnlineDownloadInfo? info,
        int expectedFileCount = 0,
        ModReleaseVariant? activeVariant = null,
        string locale = "zh_CN")
    {
        if (info is null)
            return EmptyOnlineStatus();

        var urls = ModCatalogStore.ResolveDownloadUrls(info, expectedFileCount, variant: activeVariant);
        var hasDirect = urls.Count > 0;
        var hasRepo = !string.IsNullOrWhiteSpace(info.Repo) && !string.IsNullOrWhiteSpace(info.AssetPattern);
        var configured = info.Enabled && (hasDirect || hasRepo);
        var primaryUrl = urls.Count > 0 ? urls[0] : (info.DownloadUrl ?? "");
        var fileCount = urls.Count;
        var releaseUrl = !string.IsNullOrWhiteSpace(activeVariant?.ReleaseUrl)
            ? activeVariant.ReleaseUrl
            : (info.ReleaseUrl ?? "");

        IReadOnlyList<ModReleaseVariantView>? variantViews = null;
        if (info.Variants is { Count: > 0 })
        {
            variantViews = info.Variants.Select(v => new ModReleaseVariantView(
                Id: v.Id,
                Label: ResolveDisplayName(v.Label, string.IsNullOrWhiteSpace(v.Version) ? v.Id : v.Version, locale),
                Version: v.Version,
                Tag: v.Tag,
                ReleaseUrl: v.ReleaseUrl,
                FileCount: v.DownloadUrls?.Count ?? 0,
                TotalSizeBytes: v.Checksums?.Values.Sum(c => c.Size) ?? 0L)).ToList();
        }

        return new ModOnlineStatusView(
            Configured: configured,
            Placeholder: !configured,
            Provider: info.Provider ?? "github",
            Repo: info.Repo ?? "",
            Url: primaryUrl,
            ReleaseUrl: releaseUrl,
            FileCount: fileCount,
            Note: info.PlaceholderNote ?? "",
            SelectedVariant: activeVariant?.Id ?? "",
            Variants: variantViews);
    }

    private static ModOnlineStatusView EmptyOnlineStatus() =>
        new(false, false, "", "", "", "", 0, "");

    private static string ResolveDisplayName(Dictionary<string, string>? names, string fallback, string locale)
    {
        if (names is not null && names.Count > 0)
        {
            if (names.TryGetValue(locale, out var exact) && !string.IsNullOrWhiteSpace(exact))
                return exact;
            if (locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase) &&
                names.TryGetValue("zh_CN", out var zh) && !string.IsNullOrWhiteSpace(zh))
                return zh;
            if (names.TryGetValue("en_US", out var en) && !string.IsNullOrWhiteSpace(en))
                return en;
            var first = names.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            if (first is not null)
                return first;
        }
        return fallback;
    }

    private static string NormalizeLocale(string? lang)
    {
        if (string.IsNullOrWhiteSpace(lang)) return "zh_CN";
        var s = lang.Trim();
        if (s.StartsWith("zh_tw", StringComparison.OrdinalIgnoreCase) || s.StartsWith("zh-tw", StringComparison.OrdinalIgnoreCase))
            return "zh_TW";
        if (s.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            return "zh_CN";
        return "en_US";
    }

    private static string MakeLooseId(string activeName) => "file:" + activeName.ToLowerInvariant();

    private static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "";
        var clean = Path.GetFileName(name.Trim());
        foreach (var bad in Path.GetInvalidFileNameChars())
            clean = clean.Replace(bad, '_');
        return clean.Trim();
    }

    private static string Slugify(string raw)
    {
        var chars = raw.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        return slug.Length == 0 ? "custom-" + Guid.NewGuid().ToString("N")[..8] : slug;
    }

    private static bool IsGameProcessRunning(string gameExePath)
    {
        if (string.IsNullOrWhiteSpace(gameExePath))
            return false;

        try
        {
            var targetFull = Path.GetFullPath(gameExePath);
            var procName = Path.GetFileNameWithoutExtension(targetFull);
            if (string.IsNullOrWhiteSpace(procName))
                return false;

            foreach (var proc in Process.GetProcessesByName(procName))
            {
                try
                {
                    var mainPath = proc.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(mainPath) &&
                        string.Equals(Path.GetFullPath(mainPath), targetFull, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch
                {
                    // Process might belong to another elevation level; fall back to matching name.
                    return true;
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore process enumeration errors.
        }

        return false;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }
}
