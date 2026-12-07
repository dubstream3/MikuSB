using System.Text.Json;
using MikuSB.Util;

namespace MikuSB.SdkServer.Utils.Mods;

/// <summary>
/// Manages the project's <c>mod/</c> folder:
/// <list type="bullet">
///   <item><c>mod/catalog.json</c> — publishable preset catalog (strictly GitHub-linked entries only);</item>
///   <item><c>mod/catalog.local.json</c> — local/private preset entries without public GitHub links;</item>
///   <item><c>mod/registry.json</c> — custom zip+mod.json project metadata;</item>
///   <item><c>mod/temp/</c> — ephemeral scratch space for uploads and online downloads.</item>
/// </list>
/// </summary>
public static class ModCatalogStore
{
    private static readonly Logger Logger = new("ModStore");
    private static readonly object Gate = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true
    };

    public static string LocalModRoot
    {
        get
        {
            var configured = ConfigManager.Config.Path.ModPath;
            if (string.IsNullOrWhiteSpace(configured))
                configured = "mod";
            return Path.IsPathRooted(configured)
                ? Path.GetFullPath(configured)
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configured));
        }
    }

    public static string CatalogFile => Path.Combine(LocalModRoot, "catalog.json");
    public static string LocalCatalogFile => Path.Combine(LocalModRoot, "catalog.local.json");
    public static string RegistryFile => Path.Combine(LocalModRoot, "registry.json");
    public static string TempDir => Path.Combine(LocalModRoot, "temp");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(LocalModRoot);
        Directory.CreateDirectory(TempDir);

        if (!File.Exists(CatalogFile))
            WriteJsonAtomic(CatalogFile, BuildDefaultPublicCatalog());
    }

    public static IReadOnlyList<ModCatalogEntry> LoadCatalog()
    {
        lock (Gate)
        {
            EnsureDirectories();

            var merged = new Dictionary<string, ModCatalogEntry>(StringComparer.OrdinalIgnoreCase);

            // Always start from built-in defaults so a fresh build or trimmed catalog still knows core rules.
            foreach (var entry in BuildDefaultPublicCatalog().Mods)
                merged[entry.Id] = entry;

            foreach (var entry in ReadCatalogFile(CatalogFile))
            {
                if (!string.IsNullOrWhiteSpace(entry.Id))
                    merged[entry.Id] = entry;
            }

            foreach (var entry in ReadCatalogFile(LocalCatalogFile))
            {
                if (!string.IsNullOrWhiteSpace(entry.Id))
                    merged[entry.Id] = entry;
            }

            return merged.Values
                .OrderBy(item => item.Priority)
                .ThenBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public static ModRegistryDocument LoadRegistry()
    {
        lock (Gate)
        {
            EnsureDirectories();
            if (!File.Exists(RegistryFile))
                return new ModRegistryDocument();

            try
            {
                var doc = JsonSerializer.Deserialize<ModRegistryDocument>(File.ReadAllText(RegistryFile), JsonOptions);
                return doc ?? new ModRegistryDocument();
            }
            catch (Exception ex)
            {
                Logger.Warn($"Failed to read {RegistryFile}: {ex.Message}");
                return new ModRegistryDocument();
            }
        }
    }

    public static void SaveRegistry(ModRegistryDocument registry)
    {
        lock (Gate)
        {
            EnsureDirectories();
            WriteJsonAtomic(RegistryFile, registry);
        }
    }

    public static void UpsertRegisteredProject(ModRegisteredProject project)
    {
        lock (Gate)
        {
            var registry = LoadRegistry();
            registry.Projects.RemoveAll(item => string.Equals(item.Id, project.Id, StringComparison.OrdinalIgnoreCase));
            registry.Projects.Add(project);
            WriteJsonAtomic(RegistryFile, registry);
        }
    }

    public static bool RemoveRegisteredProject(string projectId)
    {
        lock (Gate)
        {
            var registry = LoadRegistry();
            var removed = registry.Projects.RemoveAll(item =>
                string.Equals(item.Id, projectId, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
                WriteJsonAtomic(RegistryFile, registry);
            return removed > 0;
        }
    }

    public static bool IsGitHubSource(ModSourceInfo? source)
    {
        if (source is null)
            return false;
        if (!string.Equals(source.Type, "github", StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.IsNullOrWhiteSpace(source.Url))
            return false;
        return Uri.TryCreate(source.Url.Trim(), UriKind.Absolute, out var uri)
               && (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                   || uri.Host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<ModCatalogEntry> ReadCatalogFile(string path)
    {
        if (!File.Exists(path))
            return [];

        try
        {
            var doc = JsonSerializer.Deserialize<ModCatalogDocument>(File.ReadAllText(path), JsonOptions);
            return doc?.Mods ?? [];
        }
        catch (Exception ex)
        {
            Logger.Warn($"Failed to read mod catalog {path}: {ex.Message}");
            return [];
        }
    }

    private static void WriteJsonAtomic<T>(string path, T payload)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(payload, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// Built-in publishable catalog: strictly contains entries with verified public GitHub links.
    /// Non-GitHub / unreleased entries are kept in <c>mod/catalog.local.json</c>.
    /// </summary>
    public static ModCatalogDocument BuildDefaultPublicCatalog() => new()
    {
        SchemaVersion = 1,
        Mods =
        [
            new ModCatalogEntry
            {
                Id = "dlc1-4-extend",
                Name = "DLC1-4-Extend",
                DisplayName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["zh_CN"] = "DLC1-4 补充包",
                    ["zh_TW"] = "DLC1-4 補充包",
                    ["en_US"] = "DLC 1-4 Extension Pack"
                },
                Category = "dlc_extend",
                Description = "Restores retired DLC 1-4 UI/level/fishing/DarkZone assets for 3.6 clients. Enabling this pack automatically unlocks DLC 1-4 era replay.",
                Version = "DLC1-4",
                Priority = 20,
                ExpectedFileCount = 1,
                UnlocksRetiredDlcEras = true,
                Source = new ModSourceInfo
                {
                    Type = "github",
                    Url = "https://github.com/dubstream3/MikuSB-Resource/releases/tag/DLC1-4",
                    Repo = "dubstream3/MikuSB-Resource",
                    Label = "GitHub Release"
                },
                OnlineDownload = new ModOnlineDownloadInfo
                {
                    Enabled = true,
                    Provider = "github",
                    Repo = "dubstream3/MikuSB-Resource",
                    Tag = "DLC1-4",
                    ReleaseUrl = "https://github.com/dubstream3/MikuSB-Resource/releases/tag/DLC1-4",
                    AssetPattern = @"^Patch_DLC1-4_Extend.*_P\.pak$",
                    DownloadUrl = "https://github.com/dubstream3/MikuSB-Resource/releases/download/DLC1-4/Patch_DLC1-4_Extend_100_P.pak",
                    DownloadUrls =
                    [
                        "https://github.com/dubstream3/MikuSB-Resource/releases/download/DLC1-4/Patch_DLC1-4_Extend_100_P.pak",
                        "https://github.com/dubstream3/MikuSB-Resource/releases/download/DLC1-4/Patch_DLC1-4_Extend.pak"
                    ],
                    PlaceholderNote = ""
                },
                Match = new ModMatchRules
                {
                    FilePatterns =
                    [
                        @"^Patch_DLC1-4_Extend.*\.pak$",
                        @"^MIKU_DLC14_.*\.pak$"
                    ],
                    ExcludeFilePatterns = [],
                    ContentAnyPatterns =
                    [
                        @"^Game/Content/UI/UMG/DLC[1-4]/",
                        @"^Game/Content/Blueprints/LevelTask/Level/DLC[1-4]Level/",
                        @"^Game/Content/Settings/dlc/dlc3/fishing/"
                    ],
                    ContentExcludePatterns = [],
                    MinContentMatches = 1
                }
            },
            new ModCatalogEntry
            {
                Id = "anti-amend",
                Name = "Snowbreak-AnitAmend",
                DisplayName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["zh_CN"] = "反和谐补丁",
                    ["zh_TW"] = "反和諧補丁",
                    ["en_US"] = "Anti-Amend Patch"
                },
                Category = "anti_amend",
                Description = "Snowbreak Anti-Amend multi-module pak suite (Basic / Model / 2D / Plot / Scene / House / Login). Managed as a single toggle.",
                Version = "2026-12-01",
                Priority = 30,
                ExpectedFileCount = 7,
                Source = new ModSourceInfo
                {
                    Type = "github",
                    Url = "https://github.com/dubstream3/Snowbreak-AnitAmend/releases/tag/AntiAmend-2026-12-01-19-16-25",
                    Repo = "dubstream3/Snowbreak-AnitAmend",
                    Label = "GitHub Release"
                },
                OnlineDownload = new ModOnlineDownloadInfo
                {
                    Enabled = true,
                    Provider = "github",
                    Repo = "dubstream3/Snowbreak-AnitAmend",
                    Tag = "AntiAmend-2026-12-01-19-16-25",
                    ReleaseUrl = "https://github.com/dubstream3/Snowbreak-AnitAmend/releases/tag/AntiAmend-2026-12-01-19-16-25",
                    AssetPattern = @"^Patch_Xpand_AntiAmend_.*_P\.pak$",
                    DownloadUrls =
                    [
                        "https://github.com/dubstream3/Snowbreak-AnitAmend/releases/download/AntiAmend-2026-12-01-19-16-25/Patch_Xpand_AntiAmend_2D-WindowsNoEditor_100_P.pak",
                        "https://github.com/dubstream3/Snowbreak-AnitAmend/releases/download/AntiAmend-2026-12-01-19-16-25/Patch_Xpand_AntiAmend_Basic-Universal_100_P.pak",
                        "https://github.com/dubstream3/Snowbreak-AnitAmend/releases/download/AntiAmend-2026-12-01-19-16-25/Patch_Xpand_AntiAmend_House-Universal_100_P.pak",
                        "https://github.com/dubstream3/Snowbreak-AnitAmend/releases/download/AntiAmend-2026-12-01-19-16-25/Patch_Xpand_AntiAmend_Login-Universal_100_P.pak",
                        "https://github.com/dubstream3/Snowbreak-AnitAmend/releases/download/AntiAmend-2026-12-01-19-16-25/Patch_Xpand_AntiAmend_Model-WindowsNoEditor_100_P.pak",
                        "https://github.com/dubstream3/Snowbreak-AnitAmend/releases/download/AntiAmend-2026-12-01-19-16-25/Patch_Xpand_AntiAmend_Plot-Universal_100_P.pak",
                        "https://github.com/dubstream3/Snowbreak-AnitAmend/releases/download/AntiAmend-2026-12-01-19-16-25/Patch_Xpand_AntiAmend_Scene-Universal_100_P.pak"
                    ],
                    PlaceholderNote = ""
                },
                Match = new ModMatchRules
                {
                    FilePatterns =
                    [
                        @"^Patch_Xpand_AntiAmend_(Basic|House|Login|Plot|Riki|Scene|2D|Model)-.*_P\.pak$"
                    ],
                    ExcludeFilePatterns =
                    [
                        @"ZDorm"
                    ],
                    ContentAnyPatterns =
                    [
                        @"^Game/Content/Script/Resource/ResourceAmend\.lua$",
                        @"^Game/Content/Spine/Hero/Girl\d+",
                        @"^Game/Content/Characters/Girl/girl\d+.*_d\.(uasset|uexp|ubulk)$",
                        @"^Game/Content/Blueprints/House/Character/HouseCharacterTemplate\.",
                        @"^Game/Content/Plot/CgPlot/Login_Plots/",
                        @"^Game/Content/Blueprints/Plot/Plots/",
                        @"^Game/Content/Settings/riki/Riki\.txt$",
                        @"^Game/Content/Blueprints/Character/InteractionShow/"
                    ],
                    ContentExcludePatterns =
                    [
                        @"^Game/Content/Characters/Girl/girl\d+_01[a-z]?/girl\d+_01[a-z]?_body01_skm\.",
                        @"^Game/Content/UI/UMG/DLC[1-4]/",
                        @"^Game/Content/Blueprints/LevelTask/Level/DLC[1-4]Level/"
                    ],
                    MinContentMatches = 1
                }
            }
        ]
    };
}
