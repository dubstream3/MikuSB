using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MikuSB.SdkServer.Utils.Mods;

namespace MikuSB.SdkServer.Handlers;

/// <summary>
/// Admin panel API for the MOD manager. Protected by the same loopback listener and bearer token
/// middleware as <see cref="AdminApiController"/>.
/// </summary>
[ApiController]
[Route("api/mods")]
public sealed class ModApiController : ControllerBase
{
    [HttpGet]
    public IActionResult List([FromQuery] string? lang = null)
    {
        var snapshot = ModManagerService.GetSnapshot(lang, createDirIfConfigured: true);
        return Ok(new
        {
            snapshot,
            download = ModOnlineDownloadService.Status
        });
    }

    [HttpPost("scan")]
    public IActionResult Scan([FromQuery] string? lang = null)
    {
        ModManagerService.InvalidateCache();
        var snapshot = ModManagerService.GetSnapshot(lang, createDirIfConfigured: true);
        return Ok(new
        {
            ok = true,
            snapshot,
            download = ModOnlineDownloadService.Status
        });
    }

    [HttpPost("toggle")]
    public IActionResult Toggle([FromBody] ModToggleRequest request, [FromQuery] string? lang = null)
    {
        try
        {
            var snapshot = ModManagerService.SetProjectEnabled(request?.Id ?? "", request?.Enabled ?? false, lang);
            return Ok(new { ok = true, snapshot });
        }
        catch (ModOperationException ex)
        {
            return StatusCode(ex.StatusCode, new { code = ex.Code, message = ex.Message });
        }
    }

    [HttpPost("delete")]
    public IActionResult Delete([FromBody] ModIdRequest request, [FromQuery] string? lang = null)
    {
        try
        {
            var snapshot = ModManagerService.DeleteProject(request?.Id ?? "", lang);
            return Ok(new { ok = true, snapshot });
        }
        catch (ModOperationException ex)
        {
            return StatusCode(ex.StatusCode, new { code = ex.Code, message = ex.Message });
        }
    }

    /// <summary>
    /// Accepts a dragged or selected <c>.pak</c> or <c>.zip</c> file from the web UI. Size limits are
    /// lifted because legitimate mod paks (Model / DLC1-4) routinely exceed 200 MB.
    /// </summary>
    [HttpPost("import")]
    [DisableRequestSizeLimit]
    [RequestFormLimits(MultipartBodyLengthLimit = long.MaxValue, ValueLengthLimit = int.MaxValue)]
    public async Task<IActionResult> Import(IFormFile? file, [FromQuery] string? lang = null)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { code = "invalid_file", message = "No file was uploaded." });

        try
        {
            await using var stream = file.OpenReadStream();
            var result = await ModManagerService.ImportStreamAsync(
                file.FileName,
                stream,
                lang,
                HttpContext.RequestAborted);
            return Ok(result);
        }
        catch (ModOperationException ex)
        {
            return StatusCode(ex.StatusCode, new { code = ex.Code, message = ex.Message });
        }
    }

    /// <summary>
    /// Triggers an online download through <see cref="MikuSB.Net.GitHubApi"/> (including the mirror pool).
    /// Returns 409 <c>online_not_configured</c> for catalog entries whose online release URL is still a placeholder.
    /// </summary>
    [HttpPost("download")]
    public async Task<IActionResult> Download([FromBody] ModIdRequest request, [FromQuery] string? lang = null)
    {
        var (accepted, code, message, status) = await ModOnlineDownloadService.StartDownloadAsync(
            request?.Id ?? "",
            lang,
            request?.Variant);
        if (!accepted)
        {
            var httpStatus = code switch
            {
                "not_found" => StatusCodes.Status404NotFound,
                "download_busy" => StatusCodes.Status409Conflict,
                "online_not_configured" => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };
            return StatusCode(httpStatus, new { ok = false, code, message, download = status });
        }

        return Ok(new { ok = true, code, message, download = status });
    }

    [HttpPost("variant")]
    public IActionResult SelectVariant([FromBody] ModVariantRequest request, [FromQuery] string? lang = null)
    {
        var id = request?.Id?.Trim() ?? "";
        var variantId = request?.Variant?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(variantId))
            return BadRequest(new { ok = false, code = "invalid_request", message = "Mod id and variant are required." });

        var catalog = ModCatalogStore.LoadCatalog();
        var entry = catalog.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
            return NotFound(new { ok = false, code = "not_found", message = $"Mod project '{id}' not found." });

        var matched = entry.OnlineDownload?.Variants?.FirstOrDefault(v =>
            string.Equals(v.Id, variantId, StringComparison.OrdinalIgnoreCase));
        if (matched is null)
            return BadRequest(new { ok = false, code = "invalid_variant", message = $"Variant '{variantId}' is not available for '{id}'." });

        ModCatalogStore.SetSelectedVariant(entry.Id, matched.Id);
        return Ok(new
        {
            ok = true,
            id = entry.Id,
            variant = matched.Id,
            snapshot = ModManagerService.GetSnapshot(lang)
        });
    }

    [HttpGet("download/status")]
    public IActionResult DownloadStatus() => Ok(new { download = ModOnlineDownloadService.Status });

    [HttpPost("open-dir")]
    public IActionResult OpenDir()
    {
        try
        {
            var path = ModManagerService.OpenGameModsDirectory();
            return Ok(new { ok = true, path });
        }
        catch (ModOperationException ex)
        {
            return StatusCode(ex.StatusCode, new { code = ex.Code, message = ex.Message });
        }
    }
}

public sealed class ModIdRequest
{
    public string? Id { get; set; }
    public string? Variant { get; set; }
}

public sealed class ModVariantRequest
{
    public string? Id { get; set; }
    public string? Variant { get; set; }
}

public sealed class ModToggleRequest
{
    public string? Id { get; set; }
    public bool Enabled { get; set; }
}
