using MikuSB.Util;
using System.Security.Cryptography;
using System.Text;

namespace MikuSB.GameServer.Game.Dlc;

/// <summary>
/// Maps each playable DLC era to its dynamic login scene (under
/// <c>/Game/Plot/CgPlot/Login_Plots/PoltAsset/Scene/</c>), Startup theme BGM &amp; key art, and
/// verified full-screen 16:9 loading screen resource IDs, and maintains an uncompressed UE4 V8A
/// overlay pak (<c>Patch_MikuEra_Overlay_200_P.pak</c>) in <c>Paks\mods</c>:
/// <list type="bullet">
///   <item>Overrides <c>Game/Content/Startup/Settings/login.txt</c> (used by 3.6 cold boot) and
///         <c>Game/Content/Settings/function/loginscreen.txt</c> so the title screen plays the exact
///         era's dynamic login scene and theme music.</item>
///   <item>When DLC 2 (1.2) is pinned, bundles PC 1.4's authentic <c>OpenMap/Dark01</c> radar &amp;
///         bigmap textures (<c>Resources/Dlc2Orig/</c>) without touching VirCapture.</item>
///   <item>When DLC 3 (1.3) is pinned, bundles PC 1.4's authentic 1.3 plots, dialogue, and
///         <c>OpenMap/Dlc03</c> island radar &amp; bigmap textures (<c>Resources/Dlc3Orig/</c>) so
///         neither 3.1 remaster nor VirCapture (<c>palwild_01</c>) is affected.</item>
/// </list>
/// </summary>
public static class EraLoginPakService
{
    public const string PakFileName = "Patch_MikuEra_Overlay_200_P.pak";
    public const string LegacyPakFileName = "Patch_MikuEra_Login_100_P.pak";
    private const uint PakMagic = 0x5A6F12E1u;
    private const int PakVersionV8A = 8;
    private const string MountPoint = "../../../";
    private const string StartupLoginEntryPath = "Game/Content/Startup/Settings/login.txt";
    private const string LoadingEntryPath = "Game/Content/Settings/chapter/loading.txt";
    private const string MapConfigEntryPath = "Game/Content/Settings/map/map.txt";
    private const string LegacyLoginEntryPath = "Game/Content/Settings/function/loginscreen.txt";

    private static readonly Logger Log = new(nameof(EraLoginPakService));

    private readonly record struct EraLoginMeta(string Label, string Scene, string Picture, string Music);

    private static readonly Dictionary<uint, EraLoginMeta> EraLogins = new()
    {
        [1]  = new("DLC1.1", "login_dlc01_01", "pic_login_dlc01_01", "BGM_DLC01_Theme"),
        [2]  = new("DLC1.2", "login_bg002",    "pic_login_dlc02_01", "BGM_DLC02_Theme"),
        [3]  = new("DLC1.3", "login_bg004",    "pic_login_dlc03_01", "BGM_DLC03_Theme"),
        [4]  = new("DLC1.4", "login_bg005",    "pic_login_dlc04_01", "BGM_DLC04_Theme"),
        [5]  = new("DLC1.5", "login_bg006",    "pic_login_dlc05_01", "BGM_DLC05_Theme"),
        [6]  = new("DLC1.6", "login_bg007",    "pic_login_dlc06_01", "BGM_DLC06_Theme"),
        [7]  = new("DLC1.7", "login_bg008",    "pic_login_dlc07_01", "BGM_DLC07_Theme"),
        [8]  = new("DLC1.8", "login_bg009",    "pic_login_dlc08_01", "BGM_DLC08_Theme"),
        [9]  = new("DLC2.0", "login_bg010",    "pic_login_dlc09_01", "BGM_DLC09_Theme"),
        [10] = new("DLC2.1", "login_bg011",    "pic_login_dlc10_01", "BGM_DLC10_Theme"),
        [11] = new("DLC2.2", "login_bg012",    "pic_login_dlc11_01", "BGM_DLC11_Theme"),
        [23] = new("DLC2.3", "login_bg013",    "pic_login_bg001",    "BGM_DLC12_Theme"),
        [24] = new("DLC2.4", "login_bg014",    "pic_login_dlc13_01", "BGM_DLC13_Theme"),
        [25] = new("DLC2.5", "login_bg015",    "pic_login_bg001",    "BGM_DLC14_Theme"),
        [26] = new("DLC2.6", "login_bg016",    "pic_login_dlc15_01", "BGM_DLC15_Theme"),
        [27] = new("DLC2.7", "login_bg017",    "pic_login_bg001",    "BGM_DLC16_Theme"),
        [28] = new("DLC2.8", "login_bg018",    "pic_login_bg001",    "BGM_DLC17_Theme"),
        [30] = new("DLC3.0", "login_bg019",    "pic_login_bg001",    "BGM_DLC18_Theme"),
        [31] = new("DLC3.1", "login_bg020",    "pic_login_bg001",    "BGM_DLC19_Theme"),
        [32] = new("DLC3.2", "login_bg021",    "pic_login_dlc21_01", "BGM_DLC20_Theme"),
        [33] = new("DLC3.3", "login_bg022",    "pic_login_dlc22_01", "BGM_DLC21_Theme"),
        [34] = new("DLC3.4", "login_bg023",    "pic_login_dlc23_01", "BGM_DLC22_Theme"),
        [35] = new("DLC3.5", "login_bg024",    "pic_login_dlc24_01", "BGM_DLC23_Theme"),
        [36] = new("DLC3.6", "login_bg025",    "pic_login_dlc24_01", "BGM_DLC24_Theme"),
    };

    // Every ID below is verified on PC 3.6 to be a full-screen 16:9 Dialogue/Loading texture
    // (uexp >= 500 KB, never a cropped Picture/RikiCG thumbnail).
    private static readonly Dictionary<uint, int[]> EraLoadingPictures = new()
    {
        [1]  = [3501436, 1501004, 1501005],
        [2]  = [1501006, 1501007, 1501009, 1501010],
        [3]  = [3501431, 3501432],
        [4]  = [3501066, 3501065, 3501096, 3501448, 3501458],
        [5]  = [3501097, 3501498, 3501499],
        [6]  = [3501068, 1501096, 3501088, 3501460],
        [7]  = [3501090, 3501099, 3501430],
        [8]  = [3501447, 1501112],
        [9]  = [3501427, 3501428, 3501429, 3501091, 1501118],
        [10] = [3501434, 3501109, 3501110, 3501435, 3501112],
        [11] = [3501425, 3501426, 3501116, 3501117, 3501118],
        [23] = [3501422, 3501421, 3501133, 3501135],
        [24] = [3501160, 3501161, 3501162],
        [25] = [3501446, 1501181, 3501169, 3501170, 3501172],
        [26] = [3501445, 3501457, 3501178],
        [27] = [3501191, 3501193, 3501194, 3501443, 3501195],
        [28] = [3501420, 1501257, 1501259],
        [30] = [3501442, 3501419, 3501418, 3501248, 3501250],
        [31] = [3501416, 3501417, 1501279, 3501265, 3501267],
        [32] = [3501507, 3501506, 3501296, 3501297, 3501298],
        [33] = [1501327, 3501433, 3501330, 3501331, 3501332],
        [34] = [1501341, 3501356, 3501357, 3501358, 3501359],
        [35] = [3501378, 3501379, 3501380, 3501381, 3501382],
        [36] = [1501390, 1501391, 1501392, 1501393, 1501394],
    };

    /// <summary>Full UE4 object path of the era's dynamic login scene, or null when unmapped/off.</summary>
    public static string? GetLoginScenePath(uint eraId)
    {
        if (eraId == 0 || !EraLogins.TryGetValue(eraId, out var meta))
            return null;
        return $"/Game/Plot/CgPlot/Login_Plots/PoltAsset/Scene/{meta.Scene}.{meta.Scene}";
    }

    /// <summary>Verified full-screen Resource.txt picture IDs for the era's loading screen rotation.</summary>
    public static IReadOnlyList<int> GetLoadingPictureIds(uint eraId)
    {
        if (eraId == 0 || !EraLoadingPictures.TryGetValue(eraId, out var ids))
            return Array.Empty<int>();
        return ids;
    }

    /// <summary>
    /// Writes or deletes <c>Patch_MikuEra_Overlay_200_P.pak</c> inside the configured game client's
    /// <c>Paks\mods</c> folder. Safe no-op when <c>Loader.InstallPath</c> is unset or missing, and
    /// degrades gracefully when the game currently holds a file lock on the pak.
    /// </summary>
    public static void SyncLoginPak(uint eraId)
    {
        string? tmpPath = null;
        try
        {
            var loader = ConfigManager.Config.Loader;
            var paksDir = ResolvePaksDir(loader?.UserDir, loader?.InstallPath);
            if (paksDir is null)
            {
                if (!string.IsNullOrWhiteSpace(loader?.UserDir) || !string.IsNullOrWhiteSpace(loader?.InstallPath))
                    Log.Warn($"Skipped syncing {PakFileName}: Game\\Content\\Paks not found under UserDir='{loader?.UserDir}' or InstallPath='{loader?.InstallPath}'.");
                return;
            }

            var modsDir = Path.Combine(paksDir, "mods");
            var legacyPak = Path.Combine(modsDir, LegacyPakFileName);
            if (File.Exists(legacyPak))
            {
                try { File.Delete(legacyPak); } catch { /* ignore if locked */ }
            }

            var pakPath = Path.Combine(modsDir, PakFileName);
            if (eraId == 0 || !EraLogins.TryGetValue(eraId, out var meta))
            {
                if (File.Exists(pakPath))
                {
                    File.Delete(pakPath);
                    Log.Info($"Removed {PakFileName} (DLC pinning off).");
                }
                return;
            }

            var scenePath = $"/Game/Plot/CgPlot/Login_Plots/PoltAsset/Scene/{meta.Scene}.{meta.Scene}";
            var picPath = $"/Game/Startup/UI/Picture/{meta.Picture}.{meta.Picture}";
            var musicPath = $"/Game/Startup/Music/{meta.Music}.{meta.Music}";

            Directory.CreateDirectory(modsDir);
            var entries = new List<(string EntryPath, byte[] Bytes)>
            {
                (StartupLoginEntryPath, Encoding.UTF8.GetBytes(BuildStartupLoginCsv(meta.Label, picPath, scenePath, musicPath))),
                (LegacyLoginEntryPath, Encoding.UTF8.GetBytes(BuildLegacyLoginScreenCsv(scenePath)))
            };

            var loadingPics = GetLoadingPictureIds(eraId);
            if (loadingPics.Count > 0)
            {
                entries.Add((LoadingEntryPath, Encoding.UTF8.GetBytes(BuildChapterLoadingCsv(loadingPics))));
            }

            // Keep MapId 11 (OWLevel_01) bound to BP_DarkZoneGameMode across every pinned era so hot-switching
            // via /dlc 2 from another era (e.g. DLC 1/3/35) while the game is already running still boots
            // DarkZoneGameMode instead of PC 3.6's BP_GameBaseMode (missing DarkFight HUD & ViewDistance fix).
            if (eraId != 2)
            {
                var mapFixRoot = ResolveResourceBundleRoot("Dlc2Orig");
                if (mapFixRoot is not null)
                {
                    var mapFixPath = Path.Combine(mapFixRoot, "Game", "Content", "Settings", "map", "map.txt");
                    if (File.Exists(mapFixPath))
                    {
                        entries.Add((MapConfigEntryPath, File.ReadAllBytes(mapFixPath)));
                    }
                }
            }

            // Era-specific isolated overrides (1.2 Dark01 map tiles, 1.3 original plots/dialogue + Dlc03 island map tiles)
            var bundleDirName = eraId switch
            {
                2 => "Dlc2Orig",
                3 => "Dlc3Orig",
                _ => null
            };
            if (bundleDirName is not null)
            {
                var origRoot = ResolveResourceBundleRoot(bundleDirName);
                if (origRoot is not null)
                {
                    foreach (var file in Directory.EnumerateFiles(origRoot, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(origRoot, file).Replace('\\', '/');
                        entries.Add((rel, File.ReadAllBytes(file)));
                    }
                }
            }

            var pakBytes = BuildPakV8A(entries);
            tmpPath = pakPath + ".tmp";
            File.WriteAllBytes(tmpPath, pakBytes);
            File.Move(tmpPath, pakPath, overwrite: true);
            tmpPath = null;
            Log.Info($"Synced {PakFileName} for DLC {eraId} -> {scenePath} ({entries.Count} file(s), {pakBytes.Length} bytes).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (tmpPath is not null && File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
            Log.Info($"Skipped overwriting {PakFileName} for DLC {eraId} while game is running; will sync on next launch.");
        }
        catch (Exception ex)
        {
            if (tmpPath is not null && File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { }
            }
            Log.Warn($"Failed to sync {PakFileName} for DLC {eraId}: {ex.Message}");
        }
    }

    private static string? ResolvePaksDir(string? userDir, string? installPath)
    {
        var candidates = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(userDir))
            candidates.Add(Path.Combine(userDir, "Game", "Content", "Paks"));
        if (!string.IsNullOrWhiteSpace(installPath))
        {
            candidates.Add(Path.Combine(installPath, "Game", "Content", "Paks"));
            candidates.Add(Path.Combine(installPath, "data", "game", "Game", "Content", "Paks"));
        }

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static string? ResolveResourceBundleRoot(string folderName)
    {
        var configured = ConfigManager.Config?.Path?.ResourcePath;
        var candidates = new List<string>
        {
            Path.Combine(Directory.GetCurrentDirectory(), "Resources", folderName),
            Path.Combine(AppContext.BaseDirectory, "Resources", folderName),
        };
        if (!string.IsNullOrWhiteSpace(configured))
            candidates.Insert(0, Path.Combine(configured, folderName));
        foreach (var dir in candidates)
        {
            if (Directory.Exists(Path.Combine(dir, "Game", "Content")))
                return dir;
        }
        return null;
    }

    private static string BuildStartupLoginCsv(string label, string picPath, string scenePath, string musicPath) =>
        "ID\tComment\tPicture\tPictureA\tSpine\tSpineA\tMusic\tStartTime\tOpenAnim\tStandAnim\tEndTime\r\n" +
        "ID\tcomment\tpicture\tpicture_a\tspine\tspine_a\tmusic\tstarttime\topenanim\tstandanim\tendtime\r\n" +
        $"1\t{label}\t{picPath}\t\t{scenePath}\t\t{musicPath}\t\t\t\t\r\n";

    private static string BuildLegacyLoginScreenCsv(string scenePath) =>
        "xxx_565120041\tA\tA\r\n" +
        "ID\tloginscreen\tmusic\r\n" +
        "1\t{2,'/Game/Plot/CgPlot/Login_Plots/PoltAsset/Scene/login_bg001.login_bg001'}\tBGM|UI|Login\r\n" +
        $"2\t{{2,'{scenePath}'}}\tBGM|UI|Login\r\n";

    private static string BuildChapterLoadingCsv(IReadOnlyList<int> picIds)
    {
        var sb = new StringBuilder();
        sb.Append("xxx_3211697152\tA\tA\tA\tA\tA\tA\tA\tA\tA\r\n");
        sb.Append("ID\tComment\tPicture\tTitle\tContent\tCondition\tRate\tTipsPos\tRandomDesGroup\tFightID\r\n");
        for (var i = 0; i < picIds.Count; i++)
        {
            var id = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var picId = picIds[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
            sb.Append(id).Append('\t').Append(id).Append('\t').Append(picId).Append("\t\t\t\t50\t\t\t\r\n");
        }
        return sb.ToString();
    }

    private static byte[] BuildPakV8A(IReadOnlyList<(string EntryPath, byte[] Bytes)> entries)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

        var records = new List<(string EntryPath, long Offset, int Size, byte[] Sha1)>(entries.Count);
        foreach (var (entryPath, fileBytes) in entries)
        {
            var sha1 = SHA1.HashData(fileBytes);
            var offset = ms.Position;
            WritePakEntryV8A(bw, 0L, fileBytes.Length, sha1);
            bw.Write(fileBytes);
            records.Add((entryPath, offset, fileBytes.Length, sha1));
        }

        var indexOffset = ms.Position;
        using var idxMs = new MemoryStream();
        using (var idxBw = new BinaryWriter(idxMs, Encoding.UTF8, leaveOpen: true))
        {
            WriteFString(idxBw, MountPoint);
            idxBw.Write(records.Count);
            foreach (var rec in records)
            {
                WriteFString(idxBw, rec.EntryPath);
                WritePakEntryV8A(idxBw, rec.Offset, rec.Size, rec.Sha1);
            }
        }
        var indexBytes = idxMs.ToArray();
        var indexHash = SHA1.HashData(indexBytes);
        bw.Write(indexBytes);

        // V8A Footer (221 bytes)
        bw.Write(new byte[16]); // EncryptionKeyGuid
        bw.Write((byte)0);      // bEncryptedIndex
        bw.Write(PakMagic);
        bw.Write(PakVersionV8A);
        bw.Write(indexOffset);
        bw.Write((long)indexBytes.Length);
        bw.Write(indexHash);
        bw.Write(new byte[5 * 32]); // CompressionMethods

        bw.Flush();
        return ms.ToArray();
    }

    private static void WritePakEntryV8A(BinaryWriter bw, long pos, long size, byte[] sha1)
    {
        bw.Write(pos);
        bw.Write(size);
        bw.Write(size);
        bw.Write(0u);       // CompressionMethodIndex = 0 (uncompressed)
        bw.Write(sha1);     // 20 bytes
        bw.Write((byte)0);  // Flags = 0
        bw.Write(0u);       // CompressionBlockSize = 0
    }

    private static void WriteFString(BinaryWriter bw, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        bw.Write(bytes.Length + 1);
        bw.Write(bytes);
        bw.Write((byte)0);
    }
}
