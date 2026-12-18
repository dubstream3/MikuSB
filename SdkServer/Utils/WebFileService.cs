using Microsoft.AspNetCore.Http;
using MikuSB.Util;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MikuSB.SdkServer.Utils;

/// <summary>
/// Serves the CDN-shaped files the client downloads directly instead of going through CallGS:
/// banner and announcement configs under /ob202307/webfile/. Those paths end in .json, so the
/// ASP.NET fallback endpoint (its pattern excludes file names) never sees them and every request
/// used to 404. A file under Config/WebFile/ wins; otherwise a built-in development payload is used.
/// </summary>
public static class WebFileService
{
    private const string Prefix = "/ob202307/webfile/";
    private static readonly Logger Logger = new("WebFile");
    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static bool Handles(string path)
        => path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static async Task HandleAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";
        var relative = path[Prefix.Length..].TrimStart('/');
        var candidate = ResolveStaticFile(relative);
        if (candidate != null)
        {
            context.Response.ContentType = GetContentType(candidate);
            await context.Response.SendFileAsync(candidate);
            return;
        }

        if (relative.Contains("announce/config/", StringComparison.OrdinalIgnoreCase))
        {
            Logger.Info($"Serving built-in announcement config for {relative}.");
            await WriteJsonAsync(context, BuildAnnouncements());
            return;
        }

        if (relative.Contains("banner/config/", StringComparison.OrdinalIgnoreCase))
        {
            Logger.Info($"Serving built-in banner config for {relative}.");
            await WriteJsonAsync(context, new { banner = Array.Empty<object>() });
            return;
        }

        if (relative.EndsWith("mail/favorMails.json", StringComparison.OrdinalIgnoreCase))
        {
            Logger.Info($"Serving empty fallback favorMails.json for {relative}.");
            await WriteJsonAsync(context, Array.Empty<object>());
            return;
        }

        Logger.Warn($"No content file for {path}; answering 404.");
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await WriteJsonAsync(context, new { code = -1, message = "not found", path });
    }

    private static object BuildAnnouncements()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var start = now - 86_400;
        var end = now + 86_400 * 30;
        var posts = new object[]
        {
            new
            {
                left_title = "版本",
                title = "DLC1「明灯新仪」开发预览说明",
                type = 1,
                content = "<p>本公告由 MikuSB 本地内容服务提供，用于验证公告通道。</p>",
                start_time = start,
                end_time = end,
                weight = 40
            },
            new
            {
                left_title = "活动",
                title = "灯火照途明已开放",
                type = 1,
                content = "<p>棋盘活动已按当前时代开放，可从 DLC1 主界面进入。</p>",
                start_time = start,
                end_time = end,
                weight = 30
            },
            new
            {
                left_title = "活动",
                title = "中宵夜巡已开放",
                type = 1,
                content = "<p>肉鸽活动窗口已修正，主界面直接进入活动界面。</p>",
                start_time = start,
                end_time = end,
                weight = 20
            },
            new
            {
                left_title = "系统",
                title = "本地开发服务器公告",
                type = 0,
                content = "<p>这是开发环境公告，正式发布前请替换为真实内容。</p>",
                start_time = start,
                end_time = end,
                weight = 10
            }
        };
        return new { announce = posts };
    }

    private static string? ResolveStaticFile(string relative)
    {
        var relOs = relative.Replace('/', Path.DirectorySeparatorChar);
        string[] roots =
        [
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ConfigManager.Config.Path.ConfigPath, "WebFile")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ConfigManager.Config.Path.ResourcePath, "WebFile")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ConfigManager.Config.Path.ResourcePath))
        ];

        foreach (var root in roots)
        {
            var candidate = Path.GetFullPath(Path.Combine(root, relOs));
            if (candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private static string GetContentType(string filePath) => Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".json" => "application/json; charset=utf-8",
        ".txt" => "text/plain; charset=utf-8",
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".ogg" => "audio/ogg",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        _ => "application/octet-stream"
    };

    private static async Task WriteJsonAsync(HttpContext context, object payload)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        // The client JSON decoder rejects \uXXXX escapes, so keep CJK and HTML punctuation literal.
        await context.Response.WriteAsync(JsonSerializer.Serialize(payload, Options));
    }
}
