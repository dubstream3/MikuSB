using MikuSB.Database;
using MikuSB.Enums.Item;
using MikuSB.Proto;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Weapon;

/// <summary>
/// Toggles per-part default projection display on a weapon (Script/Item/Weapon.lua:361-372, 426-450).
/// Client reads <c>pWeapon:GetAffixKeyAndValue(Weapon.nAffixIdx_Part)</c> (slot 1 -> Affixs[0], Affixs[1]):
/// bit <c>nType</c> == 0 shows the default part; bit <c>nType</c> == 1 shows the equipped part.
/// Request <c>nFlag</c>: 2 = show default (clear bit), 1 = show equipped (set bit).
/// </summary>
[CallGSApi("Weapon_SetAssignShowDefaultPart")]
public class Weapon_SetAssignShowDefaultPart : CallGSHandler<WeaponSetAssignShowDefaultPartParam>
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, WeaponSetAssignShowDefaultPartParam req)
    {
        if (req == null || req.Id == 0 || req.Type < 0 || req.Type >= 31 || req.Flag is not (1 or 2))
            return Task.FromResult(CallGSResult.Error("error.BadParam"));

        var player = context.Connection.Player!;
        var weaponData = player.InventoryManager.GetWeaponItem(req.Id);
        if (weaponData == null)
            return Task.FromResult(CallGSResult.Ok("{}"));

        if (!weaponData.Flag.HasFlag(ItemFlagEnum.FLAG_WEAPON_DEFAULT))
            return Task.FromResult(CallGSResult.Ok("{}"));

        while (weaponData.Affixs.Count < 2)
            weaponData.Affixs.Add(0);

        weaponData.Affixs[0] = 1;
        var bit = 1u << req.Type;
        if (req.Flag == 1)
            weaponData.Affixs[1] |= bit;
        else
            weaponData.Affixs[1] &= ~bit;

        DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);

        var sync = new NtfSyncPlayer
        {
            Items = { weaponData.ToProto() }
        };
        return Task.FromResult(CallGSResult.Ok("{}", sync));
    }
}

public sealed class WeaponSetAssignShowDefaultPartParam
{
    public uint Id { get; set; }
    [JsonPropertyName("nType")] public int Type { get; set; }
    [JsonPropertyName("nFlag")] public int Flag { get; set; }
}
