using MikuSB.Configuration;
using MikuSB.Internationalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using MikuSB.Util.Extensions;

namespace MikuSB.Util;

public static class ConfigManager
{
    public static readonly Logger Logger = new("ConfigManager");
    public static ConfigContainer Config { get; private set; } = new();
    private static readonly string ConfigFilePath = Config.Path.ConfigPath + "/Config.json";
    private static readonly string LocalConfigFilePath = Config.Path.ConfigPath + "/Config.Local.json";
    public static HotfixContainer Hotfix { get; private set; } = new();
    private static readonly string HotfixFilePath = Config.Path.ConfigPath + "/Hotfix.json";

    public static void LoadConfig()
    {
        LoadConfigData();
        //LoadHotfixData();
    }

    public static void SaveConfig()
    {
        SaveData(Config, ConfigFilePath);
    }

    /// <summary>
    ///     Config.Local.json is merged over Config.json on every <see cref="LoadConfig" /> call, so a value
    ///     written only into Config.json is invisible the moment the machine has a local override - the
    ///     wizard would report "applied", then launch whatever path the local file still names. The setup
    ///     flow therefore mirrors the loader answers it just saved into the local file as well. Nothing is
    ///     created when the file does not exist: without overrides Config.json alone is authoritative.
    /// </summary>
    /// <returns>True when the local file was rewritten, false when there was nothing to mirror into.</returns>
    public static bool MirrorLoaderToLocal()
    {
        if (!File.Exists(LocalConfigFilePath))
        {
            return false;
        }

        try
        {
            var root = JObject.Parse(File.ReadAllText(LocalConfigFilePath));
            var local = root["Loader"] as JObject ?? new JObject();
            local["Region"] = Config.Loader.Region;
            local["GamePath"] = Config.Loader.GamePath;
            local["InstallPath"] = Config.Loader.InstallPath;
            local["UserDir"] = Config.Loader.UserDir;
            local["Arguments"] = new JArray(Config.Loader.Arguments);
            local["PatchPaths"] = new JArray(Config.Loader.PatchPaths);
            local["SetAllProxy"] = Config.Loader.SetAllProxy;
            local["ManageCnHosts"] = Config.Loader.ManageCnHosts;
            local["CnLaunchMode"] = Config.Loader.CnLaunchMode;
            root["Loader"] = local;

            SaveData(root, LocalConfigFilePath);
            Logger.Info($"[setup] mirrored loader overrides into {LocalConfigFilePath}");
            return true;
        }
        catch (Exception ex)
        {
            // A malformed local file must not fail the wizard: the config is already saved, and the next
            // launch will simply keep using whatever that file parses to.
            Logger.Warn($"[setup] could not mirror loader overrides into {LocalConfigFilePath}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    ///     Reads the configured language straight out of Config.json (with the Config.Local.json override
    ///     applied) without touching <see cref="Config" />, so the boot banner can already be localized
    ///     before <see cref="LoadConfig" /> runs. Returns null when neither file carries a usable value.
    /// </summary>
    public static string? PeekLanguage()
    {
        try
        {
            var file = new FileInfo(ConfigFilePath);
            if (!file.Exists)
                return null;

            string json;
            using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream))
                json = reader.ReadToEnd();

            var language = JObject.Parse(json)["ServerOption"]?["Language"]?.ToString();

            if (string.IsNullOrWhiteSpace(language) && File.Exists(LocalConfigFilePath))
                language = JObject.Parse(File.ReadAllText(LocalConfigFilePath))["ServerOption"]?["Language"]
                    ?.ToString();

            return string.IsNullOrWhiteSpace(language) ? null : language;
        }
        catch
        {
            return null;
        }
    }

    private static void LoadConfigData()
    {
        var file = new FileInfo(ConfigFilePath);
        if (!file.Exists)
        {
            Config = new()
            {
                ServerOption =
                {
                    Language = Extensions.Extensions.GetCurrentLanguage()
                }
            };

            // First run: the language choice is only known as of here, so load it before anything is
            // printed in it. The line itself is logged once the config object exists (see below).
            I18NManager.LoadLanguage(Config.ServerOption.Language, announce: false);
            SaveData(Config, ConfigFilePath);
        }

        string json;
        using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var reader = new StreamReader(stream))
            json = reader.ReadToEnd();

        var hasLocalOverrides = File.Exists(LocalConfigFilePath);
        var root = JObject.Parse(json);
        if (hasLocalOverrides)
        {
            // Config.Local.json (untracked) carries machine-specific values - LAN addresses, the game
            // path, debug switches - so the tracked Config.json can stay publishable.
            root.Merge(JObject.Parse(File.ReadAllText(LocalConfigFilePath)),
                new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
            Logger.Info($"Applied local overrides from {LocalConfigFilePath}");
        }

        Config = root.ToObject<ConfigContainer>()!;
        Logger.Info(I18NManager.Translate("Server.ServerInfo.CurrentLanguage", Config.ServerOption.Language));

        Config.Loader.Arguments = NormalizeLoaderArguments(Config.Loader.Arguments);
        // Never write merged local overrides back into the tracked Config.json.
        if (!hasLocalOverrides)
            SaveData(Config, ConfigFilePath);
    }

    private static string[] NormalizeLoaderArguments(string[]? arguments)
    {
        // Verified 2026-10-05: Game.exe hangs inside GameBase.dll early init (44 MB, ~54 modules,
        // no UE4 modules, no window, no log, exits after ~2.5 min) whenever -userdir points at a
        // path other than the game's own root. The official launcher passes
        // -userdir="<GameDir>" (see the working Game.log "LogInit: Command Line:").
        // An explicitly configured -userdir therefore wins; only add a fallback when it is absent.
        var result = new List<string>(arguments ?? []);
        var existingIndex = result.FindIndex(x => x.StartsWith("-userdir=", StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
            return result.ToArray();

        var userDataDirectory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Client_User_Data"));
        Directory.CreateDirectory(userDataDirectory);
        result.Add($"-userdir={userDataDirectory}");

        return result.ToArray();
    }

    private static void LoadHotfixData()
    {
        var file = new FileInfo(HotfixFilePath);

        // Generate all necessary versions
        var verList = Extensions.Extensions.GetSupportVersions();

        Logger.Info(I18NManager.Translate("Server.ServerInfo.CurrentVersion",
            verList.Aggregate((current, next) => $"{current}, {next}")));

        if (!file.Exists)
        {
            Hotfix = new HotfixContainer();
            SaveData(Hotfix, HotfixFilePath);
            file.Refresh();
        }

        using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var reader = new StreamReader(stream))
        {
            var json = reader.ReadToEnd();
            Hotfix = JsonConvert.DeserializeObject<HotfixContainer>(json)!;
        }

        foreach (var version in verList)
            if (!Hotfix.Hotfixes.TryGetValue(version, out var _))
                Hotfix.Hotfixes[version] = new();

        SaveData(Hotfix, HotfixFilePath);
    }

    private static void SaveData(object data, string path)
    {
        var json = JsonConvert.SerializeObject(data, Formatting.Indented);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        using var writer = new StreamWriter(stream);
        writer.Write(json);
    }

    public static void InitDirectories()
    {
        foreach (var property in Config.Path.GetType().GetProperties())
        {
            var dir = property.GetValue(Config.Path)?.ToString();

            if (!string.IsNullOrEmpty(dir))
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
        }
    }
}
