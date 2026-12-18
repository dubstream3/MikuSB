using System.Collections.Concurrent;
using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.Util;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Game.Admin;

internal sealed record CatalogEntry(string Category, string TemplateId, uint Genre, uint Detail, uint Particular,
    uint Level, string Name, string SubTitle, uint Color,
    [property: System.Text.Json.Serialization.JsonIgnore] string SearchAliases = "")
{
    public string Gdpl => $"{Genre}/{Detail}/{Particular}/{Level}";
    [System.Text.Json.Serialization.JsonIgnore]
    public ulong Id => GameResourceTemplateId.FromGdpl(Genre, Detail, Particular, Level);
    public bool Matches(string? query) => string.IsNullOrWhiteSpace(query) ||
        Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        SubTitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        SearchAliases.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        TemplateId.Contains(query) || Gdpl.Contains(query);
}

internal static class ItemNameCatalog
{
    private static readonly string[] SupportedLocales =
    [
        "zh_CN", "zh_TW", "ja_JP", "ko_KR", "en_US", "fr_FR", "es_ES", "de_DE", "th_TH", "id_ID"
    ];

    private static readonly ConcurrentDictionary<string, Dictionary<ulong, CatalogEntry>> ItemsByLang = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Dictionary<uint, string>> ChaptersByLang = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Dictionary<uint, string>> DlcChaptersByLang = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Dictionary<string, Dictionary<string, string>>> LanguageTables = new(StringComparer.Ordinal);

    public static string NormalizeLang(string? lang)
    {
        if (string.IsNullOrWhiteSpace(lang)) return "zh_CN";
        var normalized = lang.Trim().Replace('-', '_');
        foreach (var locale in SupportedLocales)
            if (string.Equals(locale, normalized, StringComparison.OrdinalIgnoreCase))
                return locale;
        var prefix = normalized.Length >= 2 ? normalized[..2] : normalized;
        foreach (var locale in SupportedLocales)
            if (locale.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return locale;
        return "zh_CN";
    }

    public static bool IsChinese(string? lang) => NormalizeLang(lang) is "zh_CN" or "zh_TW";

    public static CatalogEntry? Find(ulong id, string? lang = null) =>
        ItemsFor(NormalizeLang(lang)).GetValueOrDefault(id);

    public static string Name(ulong id, string? lang = null) =>
        Find(id, lang)?.Name ?? id.ToString();

    public static string Currency(uint id, string? lang = null)
    {
        var locale = NormalizeLang(lang);
        var cash = GameData.CashData.GetValueOrDefault(id);
        if (Text(cash?.Name, locale) is { } localized)
            return localized;
        if (IsChinese(locale))
            return CurrencyService.NameOrType(id);
        return !string.IsNullOrWhiteSpace(cash?.Type) ? cash.Type : $"Currency #{id}";
    }

    public static string ChapterName(string scope, uint id, string? lang = null)
    {
        var locale = NormalizeLang(lang);
        return scope switch
        {
            "chapter" => ChaptersFor(locale).GetValueOrDefault(id) ?? "",
            "dlc" => DlcChaptersFor(locale).GetValueOrDefault(id) ?? "",
            _ => ""
        };
    }

    public static string LevelName(string scope, uint id, string? lang = null)
    {
        var locale = NormalizeLang(lang);
        var file = scope == "role" ? "role" : "chapter";
        var chapter = ChapterName(scope, id, locale);
        var key = scope switch
        {
            "chapter" => GameData.ChapterLevelData.GetValueOrDefault(id)?.I18n,
            "dlc" => GameData.DlcChapterLevelData.GetValueOrDefault(id)?.I18n,
            _ => null
        };
        if (scope == "dlc" && chapter.StartsWith("DLC ", StringComparison.Ordinal))
            key ??= $"chapter.Dlc{chapter[4..]}_levelname_{id}";
        return Text(key, locale)
            ?? Text($"{file}.level_name_{id}", locale)
            ?? Text($"{file}.level_{id}", locale)
            ?? Text($"chapter.level_name_{id}", locale)
            ?? (chapter.Length > 0 ? $"{chapter} · {id}" : id.ToString());
    }

    public static IEnumerable<CatalogEntry> Search(string? category, string? query, int limit, string? lang = null)
    {
        var locale = NormalizeLang(lang);
        IEnumerable<CatalogEntry> entries = category switch
        {
            "currency" => CurrencyService.GetCatalog().Select(row =>
            {
                var name = Currency(row.Id, locale);
                var aliases = locale == "zh_CN" ? "" : Currency(row.Id, "zh_CN");
                return new CatalogEntry("currency", row.Id.ToString(), 0, 0, 0, 0, name, "", 0, aliases);
            }),
            "level" => new[] { "chapter", "dlc", "daily", "role" }.SelectMany(scope => LevelIds(scope).Select(id =>
            {
                var name = LevelName(scope, id, locale);
                var chapter = ChapterName(scope, id, locale);
                var aliases = locale == "zh_CN" ? "" : $"{LevelName(scope, id, "zh_CN")} {ChapterName(scope, id, "zh_CN")}";
                return new CatalogEntry("level", id.ToString(), 0, 0, 0, 0, name, chapter, 0, aliases);
            })),
            "items" => ItemsFor(locale).Values.Where(item => item.Category is "supply" or "ar" or "manifestation" or "dorm_gift" or "other" or "weapon_skin"),
            _ => ItemsFor(locale).Values.Where(item => string.IsNullOrEmpty(category) || item.Category == category)
        };
        return entries.Where(item => item.Matches(query?.Trim())).Take(Math.Clamp(limit, 1, 500));
    }

    public static IEnumerable<uint> LevelIds(string scope) => scope switch
    {
        "chapter" => GameData.ChapterLevelData.Keys,
        "dlc" => GameData.DlcChapterLevelData.Keys,
        "daily" => GameData.DailyLevelData.Keys,
        "role" => GameData.RoleLevelData.Keys,
        _ => []
    };

    private static Dictionary<ulong, CatalogEntry> ItemsFor(string locale) =>
        ItemsByLang.GetOrAdd(locale, BuildItems);

    private static Dictionary<uint, string> ChaptersFor(string locale) =>
        ChaptersByLang.GetOrAdd(locale, lang => GameData.ChapterData.Values
            .SelectMany(chapter => chapter.Level.Select(level => (Level: level, Name:
                Text("chapter.chapter_" + chapter.ID, lang) ?? $"Chapter {chapter.ID}")))
            .GroupBy(x => x.Level).ToDictionary(g => g.Key, g => g.First().Name));

    private static Dictionary<uint, string> DlcChaptersFor(string locale) =>
        DlcChaptersByLang.GetOrAdd(locale, lang => GameData.DlcChapterData.Values
            .SelectMany(chapter => (chapter.LevelsRaw as JArray ?? [])
                .Select(level => (Level: Number(level), Name:
                    Text($"chapter.Dlc{Number(chapter.DlcIdRaw)}_chaptername_{chapter.ID}", lang) ??
                    $"DLC {Number(chapter.DlcIdRaw)}")))
            .GroupBy(x => x.Level).ToDictionary(g => g.Key, g => g.First().Name));

    private static Dictionary<ulong, CatalogEntry> BuildItems(string locale)
    {
        var items = new Dictionary<ulong, CatalogEntry>();
        foreach (var row in GameData.CardData.Values)
            Add("character", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, row.Color);
        foreach (var row in GameData.CardSkinData.Values)
            Add("skin", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, row.Color);
        foreach (var row in GameData.WeaponData.Values)
            Add("weapon", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, (uint)Math.Max(0, row.Color));
        foreach (var row in GameData.WeaponSkinData.Values)
            Add("weapon_skin", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, row.Color);
        foreach (var row in GameData.SupportCardData)
            Add("support", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, row.Color);
        foreach (var row in GameData.AllSuppliesData)
            Add("supply", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, (uint)Math.Max(0, row.Color));
        foreach (var row in GameData.ArItemData.Values)
            Add("ar", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, row.Color);
        foreach (var row in GameData.ManifestationData.Values)
            Add("manifestation", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, row.Color);
        foreach (var row in GameData.DormGiftData.Values)
            Add("dorm_gift", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, row.Color);
        foreach (var row in GameData.OtherItemData.Values)
            Add("other", row.Genre, row.Detail, row.Particular, row.Level, row.I18n, row.Color);
        return items;

        void Add(string category, uint genre, uint detail, uint particular, uint level, string? key, uint color)
        {
            var id = GameResourceTemplateId.FromGdpl(genre, detail, particular, level);
            var name = Text(key, locale) ?? (string.IsNullOrWhiteSpace(key) ? $"{genre}/{detail}/{particular}/{level}" : key);
            var subtitle = category == "character"
                ? Text(key + "_title", locale) ?? Text(key + "_suits", locale)
                : null;
            var aliases = locale == "zh_CN"
                ? Text(key, "en_US") ?? ""
                : string.Join(' ', new[]
                    {
                        Text(key, "zh_CN"),
                        category == "character" ? Text(key + "_title", "zh_CN") : null,
                        category == "character" ? Text(key + "_suits", "zh_CN") : null
                    }
                    .Where(x => !string.IsNullOrWhiteSpace(x)));
            items.TryAdd(id, new CatalogEntry(category, id.ToString(), genre, detail, particular, level, name,
                subtitle == name ? "" : subtitle ?? "", color, aliases));
        }
    }

    public static IReadOnlyList<object> SupportAffixes(string? lang = null)
    {
        var locale = NormalizeLang(lang);
        return GameData.SupportAffixData.Values
            .OrderBy(row => row.Id)
            .Where(row => row.TierValues.Count > 0)
            .Select(row =>
            {
                var localized = !string.IsNullOrWhiteSpace(row.Sift)
                    ? Text("ui." + row.Sift, locale)
                    : null;
                var name = localized ?? row.AttributeKey;
                return (object)new
                {
                    id = row.Id,
                    name,
                    attr = row.AttributeKey,
                    tiers = row.TierValues
                };
            })
            .ToArray();
    }

    private static string? Text(string? key, string locale)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var split = key.IndexOf('.');
        if (split <= 0) return null;
        var file = key[..split];
        if (!file.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return null;

        var table = LoadLanguageTable(file);
        if (!table.TryGetValue(key[(split + 1)..], out var localized))
            return null;

        if (localized.TryGetValue(locale, out var direct) && !string.IsNullOrWhiteSpace(direct))
            return direct;
        if (locale is not ("zh_CN" or "zh_TW") &&
            localized.TryGetValue("en_US", out var english) && !string.IsNullOrWhiteSpace(english))
            return english;
        return localized.TryGetValue("zh_CN", out var chinese) && !string.IsNullOrWhiteSpace(chinese)
            ? chinese
            : null;
    }

    private static Dictionary<string, Dictionary<string, string>> LoadLanguageTable(string file)
    {
        lock (LanguageTables)
        {
            if (LanguageTables.TryGetValue(file, out var existing))
                return existing;

            var table = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            // Multi-locale tables live under all_language/ui; fall back to single-locale language/ for any gaps.
            MergeRows(table, $"all_language/ui/{file}.json");
            MergeRows(table, $"language/{file}.json");
            LanguageTables[file] = table;
            return table;
        }
    }

    private static void MergeRows(Dictionary<string, Dictionary<string, string>> table, string relativePath)
    {
        foreach (var row in Rows(relativePath))
        {
            if (row["Key"] is not { } rowKey) continue;
            var key = rowKey.ToString();
            if (string.IsNullOrWhiteSpace(key)) continue;

            if (!table.TryGetValue(key, out var entry))
            {
                entry = new Dictionary<string, string>(StringComparer.Ordinal);
                table[key] = entry;
            }

            foreach (var locale in SupportedLocales)
            {
                if (entry.ContainsKey(locale)) continue;
                var token = row[locale];
                if (token?.Type == JTokenType.String)
                {
                    var text = token.ToString();
                    if (!string.IsNullOrWhiteSpace(text))
                        entry[locale] = text;
                }
            }
        }
    }

    private static uint Number(JToken? token) => uint.TryParse(token?.ToString(), out var number) ? number : 0;

    private static IEnumerable<JObject> Rows(string path)
    {
        var file = Path.Combine(ConfigManager.Config.Path.ResourcePath, path);
        if (!File.Exists(file)) return [];
        var json = JToken.Parse(File.ReadAllText(file));
        return json is JObject obj ? obj.PropertyValues().OfType<JObject>() : json.OfType<JObject>();
    }
}
