using System.Text.Json.Serialization;
using MikuSB.Data;
using MikuSB.GameServer.Game.Quest;
using MikuSB.GameServer.Server.CallGS;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

/// <summary>
/// Handles new prologue stage entry (<c>Chapter.Req_NewPrologue_EnterLevel</c>,
/// <c>Launch/Chapter/Chapter.lua:1080-1132</c>). The client checks <c>tbRet.sErr</c> in its
/// <c>s2c.Register</c> callback and pops <c>UI.ShowTip(Text(tbRet.sErr))</c>; missing this handler
/// caused the router to return <c>ui.TxtNotOpen</c> ("暂未开放") on every prologue stage entry.
/// </summary>
[CallGSApi("Chapter_NewPrologueEnterLevel")]
public sealed class Chapter_NewPrologueEnterLevel : CallGSHandler<ChapterNewPrologueEnterLevelParam>
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, ChapterNewPrologueEnterLevelParam request)
    {
        if (request.LevelId == 0 || !GameData.ChapterLevelData.ContainsKey(request.LevelId))
            return Task.FromResult(CallGSResult.Error("error.BadParam"));

        var seed = (uint)Random.Shared.Next(1, 1_000_000_000);
        context.Player.BeginLevelSession(QuestLevelType.Chapter, request.LevelId, seed, request.TeamId);
        return Task.FromResult(CallGSResult.Ok($$"""{"nSeed":{{seed}}}"""));
    }
}

public sealed class ChapterNewPrologueEnterLevelParam
{
    [JsonPropertyName("nID")]
    public uint LevelId { get; set; }

    [JsonPropertyName("nTeamID")]
    public uint TeamId { get; set; }
}
