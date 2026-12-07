using System.Text.Json;

namespace MikuSB.Util;

public sealed record AccountAdminRequest(string Operation, int Uid, string? Key = null, string? Id = null,
    string? Query = null, int Page = 1, int Size = 50, uint? Gid = null, uint? Sid = null, JsonElement Body = default,
    string? Lang = null);

public sealed record AccountAdminResult(int Status, object Data);
