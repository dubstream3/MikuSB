using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Proto;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.House;

internal static class HouseFurnitureCatalog
{
    private static readonly object Gate = new();
    private static Dictionary<(int AreaId, int FurTmpId), int>? _supportIndex;
    private static Dictionary<int, int>? _giftToFurTmpId;

    private static void EnsureLoaded()
    {
        if (_supportIndex != null) return;
        lock (Gate)
        {
            if (_supportIndex != null) return;
            var support = new Dictionary<(int, int), int>();
            var giftMap = new Dictionary<int, int>();

            var houseDir = ResolveHouseDir();
            if (houseDir != null)
            {
                var supportPath = Path.Combine(houseDir, "support_furniture.json");
                if (File.Exists(supportPath))
                {
                    try
                    {
                        var arr = JsonNode.Parse(File.ReadAllText(supportPath)) as JsonArray;
                        if (arr != null)
                        {
                            foreach (var row in arr)
                            {
                                if (row is not JsonObject obj) continue;
                                var areaId = HouseJson.NumField(obj, "AreaId");
                                var index = HouseJson.NumField(obj, "Index");
                                var furId = HouseJson.NumField(obj, "FurnitureTmpId");
                                if (furId > 0 && index >= 0)
                                    support[(areaId, furId)] = index;
                            }
                        }
                    }
                    catch { }
                }

                var giftPath = Path.Combine(houseDir, "gift.json");
                if (File.Exists(giftPath))
                {
                    try
                    {
                        var arr = JsonNode.Parse(File.ReadAllText(giftPath)) as JsonArray;
                        if (arr != null)
                        {
                            foreach (var row in arr)
                            {
                                if (row is not JsonObject obj) continue;
                                var giftId = HouseJson.NumField(obj, "GiftId");
                                var furId = HouseJson.NumField(obj, "FurnitureTmpId");
                                if (giftId > 0 && furId > 0)
                                    giftMap[giftId] = furId;
                            }
                        }
                    }
                    catch { }
                }
            }

            _supportIndex = support;
            _giftToFurTmpId = giftMap;
        }
    }

    private static string? ResolveHouseDir()
    {
        var candidates = new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "Resources", "house"),
            Path.Combine(AppContext.BaseDirectory, "Resources", "house")
        };
        return candidates.FirstOrDefault(Directory.Exists);
    }

    internal static bool TryGetIndex(int areaId, int furTmpId, out int index)
    {
        EnsureLoaded();
        return _supportIndex!.TryGetValue((areaId, furTmpId), out index);
    }

    internal static int ResolveFurnitureTmpId(int giftId)
    {
        EnsureLoaded();
        return _giftToFurTmpId!.TryGetValue(giftId, out var furId) ? furId : giftId;
    }

    internal static uint ComputeAreaFurSid(int areaId, int index, out int bitShift)
    {
        var mainIndex = index / 10;
        var subIndex = index % 10;
        bitShift = subIndex * 3;

        // Verified against PC 3.6 Script/House/HouseFurniture.lua + HouseStorage.lua:
        //   Area 0..50 (Hall / Girls): sid = AreaId * 50 + 10 + mainIndex (HouseStorage.GetStoreIndexs)
        //   Area 51 (Massage):         sid = 10010 + mainIndex
        //   Area 60 (HotSpring):       sid = 15001 + mainIndex
        //   Area 70 (Pub):             sid = 16000 + 101 + mainIndex = 16101 + mainIndex
        //   Area 80 (Beach):           sid = 30000 + 4 * 10 + mainIndex
        //   Area 90 (Arcade):          sid = 30000 + 5 * 10 + mainIndex
        return areaId switch
        {
            >= 0 and <= 50 => (uint)(areaId * 50 + 10 + mainIndex),
            51 => (uint)(10010 + mainIndex),
            60 => (uint)(15001 + mainIndex),
            70 => (uint)(16101 + mainIndex),
            80 => (uint)(30040 + mainIndex),
            90 => (uint)(30050 + mainIndex),
            _ => (uint)(30000 + mainIndex)
        };
    }
}

[HouseFunc("SetGroupFurIndex")]
public class SetGroupFurIndex : IHouseFuncHandler
{
    public async Task<CallGSResult> Handle(CallGSContext context, string param)
    {
        var root = HouseJson.ParseObject(param);
        if (root == null) return CallGSResult.NoResponse();
        var areaId = HouseJson.NumField(root, "AreaId");
        var groupId = HouseJson.NumField(root, "GroupId");
        var index = HouseJson.NumField(root, "Index");
        var sync = new NtfSyncPlayer();
        if (areaId >= 0 && groupId is >= 1 and <= 10)
        {
            var sid = (uint)(areaId * 50 + 20);
            var prev = HouseAttr.Read(context.Connection.Player!, sid);
            var shift = (groupId - 1) * 3;
            var mask = ~(0b111u << shift);
            var next = (prev & mask) | (((uint)index & 0b111u) << shift);
            await HouseAttr.SetAsync(context.Connection, sid, next, sync, sendImmediate: true);
            DatabaseHelper.SaveDatabaseType(context.Connection.Player!.Data);
        }

        return CallGSResult.Ok(HouseRequestScript.Synthesize(root), sync);
    }
}

/// <summary>
/// Persists furniture display/placement for both girl rooms and public dorm areas (including the
/// Pub / 暖调闲聚 area, AreaId = 70, gid=101 sid=16101..16110). Also returns <c>GiftId</c> in
/// <c>GiveGiftToAreaSuccess</c> so <c>HouseGift.lua:315</c> spawns the 3D furniture immediately.
/// </summary>
[HouseFunc("GiveGiftToArea")]
public class GiveGiftToArea : IHouseFuncHandler
{
    public async Task<CallGSResult> Handle(CallGSContext context, string param)
    {
        var root = HouseJson.ParseObject(param);
        if (root == null) return CallGSResult.NoResponse();

        var player = context.Connection.Player!;
        var areaId = HouseJson.NumField(root, "AreaId");
        var sync = new NtfSyncPlayer();
        var lastGiftId = 0;
        var addFurList = new JsonArray();

        if (root["tbGDPLN"] is JsonArray gdplnList && gdplnList.Count > 0)
        {
            // Support both flat [G, D, P, L, N] (HouseGift.lua:249) and nested [[G, D, P, L, N], ...].
            IEnumerable<JsonArray> entries = gdplnList[0] is JsonArray
                ? gdplnList.OfType<JsonArray>()
                : [gdplnList];

            foreach (var arr in entries)
            {
                if (arr.Count < 4) continue;
                var g = (uint)HouseJson.ToInt(arr[0]);
                var d = (uint)HouseJson.ToInt(arr[1]);
                var p = (uint)HouseJson.ToInt(arr[2]);
                var l = (uint)HouseJson.ToInt(arr[3]);

                var giftId = ResolveGiftId(g, d, p, l);
                if (giftId <= 0) continue;
                lastGiftId = giftId;

                var furTmpId = HouseFurnitureCatalog.ResolveFurnitureTmpId(giftId);
                if (!HouseFurnitureCatalog.TryGetIndex(areaId, furTmpId, out var index))
                    continue;

                var sid = HouseFurnitureCatalog.ComputeAreaFurSid(areaId, index, out var shift);
                var prev = HouseAttr.Read(player, sid);
                var curCount = (prev >> shift) & 0b111u;

                // Exhibition area (AreaId == 0) trophies are single-placement; guard against duplicate requests.
                if (areaId == 0 && curCount >= 1)
                {
                    addFurList.Add(furTmpId);
                    continue;
                }

                var nextCount = Math.Min(7u, Math.Max(1u, curCount + 1u));
                var next = (prev & ~(0b111u << shift)) | (nextCount << shift);
                await HouseAttr.SetAsync(context.Connection, sid, next, sync, sendImmediate: false);
                addFurList.Add(furTmpId);

                // For Pub (70) / Beach (80), also ensure legacy mirror sid if applicable.
                if (areaId == 80)
                {
                    var beachSid = (uint)(17101 + index / 10);
                    var bPrev = HouseAttr.Read(player, beachSid);
                    var bNext = (bPrev & ~(0b111u << shift)) | (nextCount << shift);
                    await HouseAttr.SetAsync(context.Connection, beachSid, bNext, sync, sendImmediate: false);
                }
            }
        }

        DatabaseHelper.SaveDatabaseType(player.Data);

        var extra = new JsonObject
        {
            ["FuncName"] = "GiveGiftToAreaSuccess",
            ["AreaId"] = areaId,
            ["AddFurList"] = addFurList
        };
        if (lastGiftId > 0)
            extra["GiftId"] = lastGiftId;

        return CallGSResult.Ok(HouseRequestScript.Success(extra), sync);
    }

    private static int ResolveGiftId(uint g, uint d, uint p, uint l)
    {
        var templateId = (g << 24) | (d << 16) | (p << 8) | l;
        if (GameData.DormGiftData.TryGetValue(templateId, out var dormGift) && dormGift.Param1 > 0)
            return (int)dormGift.Param1;

        foreach (var item in GameData.OtherItemData.Values)
        {
            if (item.Genre == g && item.Detail == d && item.Particular == p && item.Level == l)
            {
                if (item.Param1 is > 0)
                    return (int)item.Param1;
            }
        }

        // Fallback: particular often matches GiftId directly for house gifts.
        return (int)p;
    }
}

/// <summary>
/// Toggles the furniture fold bit in <c>FurnitureFoldInfo</c> (<c>gid=101, sid=AreaId*50+23</c>).
/// Client: <c>uw_dorm_presentsend.lua:346</c>.
/// </summary>
[HouseFunc("ChangeFurnitureFoldByTmpId")]
public class ChangeFurnitureFoldByTmpId : IHouseFuncHandler
{
    public async Task<CallGSResult> Handle(CallGSContext context, string param)
    {
        var root = HouseJson.ParseObject(param);
        if (root == null) return CallGSResult.NoResponse();

        var player = context.Connection.Player!;
        var areaId = HouseJson.NumField(root, "AreaId");
        var tmpId = HouseJson.NumField(root, "TmpId");
        var isFold = root["IsFold"]?.GetValue<bool>() ?? false;
        var sync = new NtfSyncPlayer();

        if (areaId is >= 0 and <= 50 &&
            HouseFurnitureCatalog.TryGetIndex(areaId, tmpId, out var index) &&
            index is >= 0 and <= 30)
        {
            var sid = (uint)(areaId * 50 + 23);
            var prev = HouseAttr.Read(player, sid);
            var bit = 1u << index;
            var next = isFold ? (prev | bit) : (prev & ~bit);
            await HouseAttr.SetAsync(context.Connection, sid, next, sync, sendImmediate: false);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }

        return CallGSResult.Ok(HouseRequestScript.Synthesize(root), sync);
    }
}
