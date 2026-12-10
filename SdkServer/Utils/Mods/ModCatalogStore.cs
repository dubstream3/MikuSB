using System.Security.Cryptography;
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
                if (string.IsNullOrWhiteSpace(entry.Id))
                    continue;

                // Preserve built-in checksums when an older on-disk catalog.json lacks them
                // and still points at the same download URLs.
                if (merged.TryGetValue(entry.Id, out var builtin)
                    && entry.OnlineDownload is { Checksums.Count: 0 } dl
                    && builtin.OnlineDownload is { Checksums.Count: > 0 } builtinDl
                    && SameDownloadTargets(dl, builtinDl))
                {
                    dl.Checksums = new Dictionary<string, ModAssetChecksum>(builtinDl.Checksums, StringComparer.OrdinalIgnoreCase);
                }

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

    public static string NormalizeSha256(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["sha256:".Length..].Trim();
        return trimmed.ToLowerInvariant();
    }

    public static string ComputeFileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool VerifyFileChecksum(string path, ModAssetChecksum expected, out string error)
    {
        var fileName = Path.GetFileName(path);
        if (expected.Size > 0)
        {
            var actualSize = new FileInfo(path).Length;
            if (actualSize != expected.Size)
            {
                error = $"Size mismatch for {fileName}: expected {expected.Size} bytes, got {actualSize} bytes.";
                return false;
            }
        }

        var expectedSha = NormalizeSha256(expected.Sha256);
        if (!string.IsNullOrEmpty(expectedSha))
        {
            var actualSha = ComputeFileSha256(path);
            if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                error = $"SHA-256 mismatch for {fileName}: expected {expectedSha}, got {actualSha}.";
                return false;
            }
        }

        error = "";
        return true;
    }

    public static List<string> ResolveDownloadUrls(
        ModOnlineDownloadInfo? dl,
        int expectedFileCount = 0,
        string? regionOverride = null)
    {
        var list = new List<string>();
        if (dl is null)
            return list;

        if (dl.RegionDownloadUrls is { Count: > 0 })
        {
            var region = SetupService.NormalizeRegionOrNull(regionOverride)
                ?? SetupService.ResolveRegion(ConfigManager.Config.Loader.Region, ConfigManager.Config.Loader.Arguments)
                ?? "global";

            List<string>? selected = null;
            if (dl.RegionDownloadUrls.TryGetValue(region, out var exact) && exact is { Count: > 0 })
                selected = exact;
            else if (dl.RegionDownloadUrls.TryGetValue("global", out var fallback) && fallback is { Count: > 0 })
                selected = fallback;
            else
                selected = dl.RegionDownloadUrls.Values.FirstOrDefault(v => v is { Count: > 0 });

            if (selected is not null)
            {
                foreach (var raw in selected)
                {
                    var trimmed = raw?.Trim();
                    if (!string.IsNullOrWhiteSpace(trimmed))
                        list.Add(trimmed);
                }
                if (list.Count > 0)
                    return list;
            }
        }

        // Single-file catalog entries sometimes list historical filename aliases in download_urls;
        // when download_url is explicitly set and expected_file_count == 1, download only that file
        // instead of treating aliases as a multi-file bundle.
        if (expectedFileCount == 1 && !string.IsNullOrWhiteSpace(dl.DownloadUrl))
        {
            list.Add(dl.DownloadUrl.Trim());
            return list;
        }

        if (dl.DownloadUrls is { Count: > 0 })
        {
            foreach (var raw in dl.DownloadUrls)
            {
                var trimmed = raw?.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed))
                    list.Add(trimmed);
            }
        }

        if (list.Count == 0 && !string.IsNullOrWhiteSpace(dl.DownloadUrl))
            list.Add(dl.DownloadUrl.Trim());

        return list;
    }

    private static bool SameDownloadTargets(ModOnlineDownloadInfo a, ModOnlineDownloadInfo b)
    {
        if (!string.Equals(a.DownloadUrl.Trim(), b.DownloadUrl.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        if (a.DownloadUrls.Count != b.DownloadUrls.Count)
            return false;
        for (var i = 0; i < a.DownloadUrls.Count; i++)
        {
            if (!string.Equals(a.DownloadUrls[i].Trim(), b.DownloadUrls[i].Trim(), StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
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
                    Checksums = new Dictionary<string, ModAssetChecksum>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Patch_DLC1-4_Extend_100_P.pak"] = new()
                        {
                            Size = 293337491,
                            Sha256 = "73e5d1086469782dff65b7f30eb838974ff7545e64aba0835d3d2bc0dcb69f06"
                        }
                    },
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
                Id = "mail-archive",
                Name = "MailArchive",
                DisplayName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["zh_CN"] = "收藏邮件离线恢复包",
                    ["zh_TW"] = "收藏郵件離線恢復包",
                    ["en_US"] = "Offline Favorite Mail Archive"
                },
                Category = "mail_archive",
                Description = "Restores all 247 archived favorite mails (text, original PNG illustrations, and multi-language voice audio) completely offline without CDN access. Automatically selects the CN or Global pak based on your configured client region.",
                Version = "MailArchive",
                Priority = 25,
                ExpectedFileCount = 1,
                Source = new ModSourceInfo
                {
                    Type = "github",
                    Url = "https://github.com/dubstream3/MikuSB-Resource/releases/tag/MailArchive",
                    Repo = "dubstream3/MikuSB-Resource",
                    Label = "GitHub Release"
                },
                OnlineDownload = new ModOnlineDownloadInfo
                {
                    Enabled = true,
                    Provider = "github",
                    Repo = "dubstream3/MikuSB-Resource",
                    Tag = "MailArchive",
                    ReleaseUrl = "https://github.com/dubstream3/MikuSB-Resource/releases/tag/MailArchive",
                    AssetPattern = @"^Patch_Xpand_MailArchive_(CN|Global).*_P\.pak$",
                    DownloadUrl = "https://github.com/dubstream3/MikuSB-Resource/releases/download/MailArchive/Patch_Xpand_MailArchive_Global_100_P.pak",
                    DownloadUrls =
                    [
                        "https://github.com/dubstream3/MikuSB-Resource/releases/download/MailArchive/Patch_Xpand_MailArchive_Global_100_P.pak"
                    ],
                    RegionDownloadUrls = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["cn"] =
                        [
                            "https://github.com/dubstream3/MikuSB-Resource/releases/download/MailArchive/Patch_Xpand_MailArchive_CN_100_P.pak"
                        ],
                        ["global"] =
                        [
                            "https://github.com/dubstream3/MikuSB-Resource/releases/download/MailArchive/Patch_Xpand_MailArchive_Global_100_P.pak"
                        ]
                    },
                    Checksums = new Dictionary<string, ModAssetChecksum>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Patch_Xpand_MailArchive_CN_100_P.pak"] = new()
                        {
                            Size = 348149342,
                            Sha256 = "1ef62b94022e92e879b2f2af81ca80f7fedce27fe511832625207ed743e7be8c"
                        },
                        ["Patch_Xpand_MailArchive_Global_100_P.pak"] = new()
                        {
                            Size = 402738366,
                            Sha256 = "ac6d6e1e03951f8ad954496cb821ac525b32f44f18e8baa6ef813cd292b99b22"
                        }
                    },
                    PlaceholderNote = ""
                },
                Match = new ModMatchRules
                {
                    FilePatterns =
                    [
                        @"^Patch_Xpand_MailArchive_(CN|Global).*\.pak$"
                    ],
                    ExcludeFilePatterns = [],
                    ContentAnyPatterns =
                    [
                        @"^Game/Content/MailArchive/favorMails\.json$"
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
                    Checksums = new Dictionary<string, ModAssetChecksum>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Patch_Xpand_AntiAmend_2D-WindowsNoEditor_100_P.pak"] = new()
                        {
                            Size = 34186774,
                            Sha256 = "5cb88f762eb6d9b9aee742d5b47b77a5f3daad8b34e0e8010b6e15f4f517b170"
                        },
                        ["Patch_Xpand_AntiAmend_Basic-Universal_100_P.pak"] = new()
                        {
                            Size = 26282,
                            Sha256 = "be80626f9c49219c7877d4372db3775cb22b027d02b0633eba6b43b55e00fbaa"
                        },
                        ["Patch_Xpand_AntiAmend_House-Universal_100_P.pak"] = new()
                        {
                            Size = 184176,
                            Sha256 = "67f5bfb1f51e586c3657f6dac4008ac9320548d8b87ddf49133821d79aa4733e"
                        },
                        ["Patch_Xpand_AntiAmend_Login-Universal_100_P.pak"] = new()
                        {
                            Size = 2257,
                            Sha256 = "616abaf0720090d39edacafdbc0369299c9f39304067a2e3c3dcb28bf614b01e"
                        },
                        ["Patch_Xpand_AntiAmend_Model-WindowsNoEditor_100_P.pak"] = new()
                        {
                            Size = 211583257,
                            Sha256 = "2cbee0cea70ecda69802825cf2f93980a97562399140419b2a46c7a1cfa7d1df"
                        },
                        ["Patch_Xpand_AntiAmend_Plot-Universal_100_P.pak"] = new()
                        {
                            Size = 2566902,
                            Sha256 = "8c66c9052dc4b398342bf500241be261e4e559d047efd5f601212d86d0df9e13"
                        },
                        ["Patch_Xpand_AntiAmend_Scene-Universal_100_P.pak"] = new()
                        {
                            Size = 136663,
                            Sha256 = "d783d381ad7a41a5d800e7a9cdeedd3a057e675168ff804541dd9cad48302eb2"
                        }
                    },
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
