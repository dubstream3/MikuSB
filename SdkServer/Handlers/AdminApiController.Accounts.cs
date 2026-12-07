using Microsoft.AspNetCore.Mvc;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Util;
using System.Text.Json;

namespace MikuSB.SdkServer.Handlers;

public partial class AdminApiController
{
    private string RequestLang(string? explicitLang = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitLang)) return explicitLang.Trim();
        var header = Request.Headers["X-Admin-Lang"].FirstOrDefault();
        return string.IsNullOrWhiteSpace(header) ? "zh_CN" : header.Trim();
    }

    private async Task<IActionResult> AccountAction(AccountAdminRequest request)
    {
        if (!DatabaseHelper.LoadAllData) return DbNotReady();
        if (InGameConsoleBridge.ManageAccountAsync is not { } manage) return ConsoleNotReady();
        var localized = string.IsNullOrWhiteSpace(request.Lang) ? request with { Lang = RequestLang() } : request;
        var result = await manage(localized);
        return StatusCode(result.Status, result.Data);
    }

    [HttpGet("catalog/items")]
    public IActionResult AccountCatalog([FromQuery] string? category, [FromQuery] string? q, [FromQuery] int limit = 100, [FromQuery] string? lang = null)
    {
        if (!ResourceManager.IsLoaded || InGameConsoleBridge.SearchAccountCatalog is not { } search)
            return ConsoleNotReady();
        return Ok(search(category, q, limit, RequestLang(lang)));
    }

    [HttpGet("accounts/{uid:int}/state")]
    public Task<IActionResult> AccountState(int uid) =>
        AccountAction(new("get_state", uid));

    [HttpPost("accounts/{uid:int}/disconnect")]
    public Task<IActionResult> DisconnectAccount(int uid) =>
        AccountAction(new("disconnect", uid));

    [HttpPost("accounts/{uid:int}/preset")]
    public Task<IActionResult> ApplyAccountPreset(int uid, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("preset", uid, Body: body ?? default));

    [HttpPost("accounts/{uid:int}/modules")]
    public Task<IActionResult> ApplyAccountModules(int uid, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("modules", uid, Body: body ?? default));

    [HttpGet("accounts/{uid:int}/backups")]
    public Task<IActionResult> ListAccountBackups(int uid) =>
        AccountAction(new("get_backups", uid));

    [HttpPost("accounts/{uid:int}/backups")]
    public Task<IActionResult> BackupAccount(int uid) =>
        AccountAction(new("backup", uid));

    [HttpPost("accounts/{uid:int}/backups/{id}/restore")]
    public Task<IActionResult> RestoreAccount(int uid, string id, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("restore", uid, Id: id, Body: body ?? default));

    [HttpGet("accounts/{uid:int}/characters")]
    public Task<IActionResult> ListAccountCharacters(int uid) =>
        AccountAction(new("get_characters", uid));

    [HttpPost("accounts/{uid:int}/characters")]
    public Task<IActionResult> AddAccountCharacter(int uid, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("add_character", uid, Body: body ?? default));

    [HttpPatch("accounts/{uid:int}/characters/{guid}")]
    public Task<IActionResult> EditAccountCharacter(int uid, string guid, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("edit_character", uid, Id: guid, Body: body ?? default));

    [HttpDelete("accounts/{uid:int}/characters/{guid}")]
    public Task<IActionResult> DeleteAccountCharacter(int uid, string guid, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("delete_character", uid, Id: guid, Body: body ?? default));

    [HttpGet("accounts/{uid:int}/inventory")]
    public Task<IActionResult> ListAccountInventory(int uid, [FromQuery] string? tab, [FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int size = 50) =>
        AccountAction(new("get_inventory", uid, Key: tab, Query: q, Page: page, Size: size));

    [HttpPost("accounts/{uid:int}/inventory")]
    public Task<IActionResult> AddAccountInventory(int uid, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("add_inventory", uid, Body: body ?? default));

    [HttpPatch("accounts/{uid:int}/inventory/{tab}/{uniqueId}")]
    public Task<IActionResult> EditAccountInventory(int uid, string tab, string uniqueId, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("edit_inventory", uid, Key: tab, Id: uniqueId, Body: body ?? default));

    [HttpDelete("accounts/{uid:int}/inventory/{tab}/{uniqueId}")]
    public Task<IActionResult> DeleteAccountInventory(int uid, string tab, string uniqueId, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("delete_inventory", uid, Key: tab, Id: uniqueId, Body: body ?? default));

    [HttpGet("accounts/{uid:int}/progress")]
    public Task<IActionResult> ListAccountProgress(int uid, [FromQuery] string? scope, [FromQuery] string? q, [FromQuery] int page = 1, [FromQuery] int size = 50) =>
        AccountAction(new("get_progress", uid, Key: scope, Query: q, Page: page, Size: size));

    [HttpPatch("accounts/{uid:int}/progress/level/{levelId}")]
    public Task<IActionResult> EditAccountLevel(int uid, string levelId, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("edit_level", uid, Id: levelId, Body: body ?? default));

    [HttpPatch("accounts/{uid:int}/progress/guide/{guideId}")]
    public Task<IActionResult> EditAccountGuide(int uid, string guideId, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("edit_guide", uid, Id: guideId, Body: body ?? default));

    [HttpPatch("accounts/{uid:int}/profile")]
    public Task<IActionResult> EditAccountProfile(int uid, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("edit_profile", uid, Body: body ?? default));

    [HttpGet("accounts/{uid:int}/currencies")]
    public Task<IActionResult> ListAccountCurrencies(int uid) =>
        AccountAction(new("get_currencies", uid));

    [HttpPatch("accounts/{uid:int}/currencies/{moneyType}")]
    public Task<IActionResult> EditAccountCurrency(int uid, string moneyType, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("edit_currency", uid, Id: moneyType, Body: body ?? default));

    [HttpGet("accounts/{uid:int}/attrs")]
    public Task<IActionResult> ListAccountAttributes(int uid, [FromQuery] uint? gid, [FromQuery] uint? sid) =>
        AccountAction(new("get_attrs", uid, Gid: gid, Sid: sid));

    [HttpPut("accounts/{uid:int}/attrs/{gid}/{sid}")]
    public Task<IActionResult> SetAccountAttribute(int uid, uint gid, uint sid, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("put_attr", uid, Gid: gid, Sid: sid, Body: body ?? default));

    [HttpDelete("accounts/{uid:int}/attrs/{gid}/{sid}")]
    public Task<IActionResult> DeleteAccountAttribute(int uid, uint gid, uint sid, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] JsonElement? body = null) =>
        AccountAction(new("delete_attr", uid, Gid: gid, Sid: sid, Body: body ?? default));
}
