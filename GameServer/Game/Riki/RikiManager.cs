using MikuSB.Data;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Riki;

public sealed class RikiManager(PlayerInstance player) : BasePlayerManager(player)
{
    public void UnlockItem(
        ItemTypeEnum genre,
        uint detail,
        uint particular,
        uint level,
        NtfSyncPlayer? sync = null)
    {
        if (genre is not (ItemTypeEnum.TYPE_CARD or ItemTypeEnum.TYPE_WEAPON or ItemTypeEnum.TYPE_SUPPORT or ItemTypeEnum.TYPE_CARD_SKIN or ItemTypeEnum.TYPE_USEABLE))
        {
            return;
        }

        foreach (var riki in GameData.RikiData.Values)
        {
            if (riki.ItemCondition[0] != (uint)genre ||
                riki.ItemCondition[1] != detail ||
                riki.ItemCondition[2] != particular ||
                riki.ItemCondition[3] != level)
            {
                continue;
            }

            SetBit(riki.Id, sync);
        }
    }

    public void EnsureOwnedItemsUnlocked(NtfSyncPlayer? sync = null)
    {
        foreach (var character in Player.CharacterManager.CharacterData.Characters)
        {
            var card = GameData.CardData.Values.FirstOrDefault(x =>
                GameResourceTemplateId.FromGdpl(x.Genre, x.Detail, x.Particular, x.Level) == character.TemplateId);
            if (card != null)
            {
                UnlockItem((ItemTypeEnum)card.Genre, card.Detail, card.Particular, card.Level, sync);
            }
        }

        foreach (var weapon in Player.InventoryManager.InventoryData.Weapons.Values)
        {
            var config = GameData.WeaponData.Values.FirstOrDefault(x =>
                GameResourceTemplateId.FromGdpl(x.Genre, x.Detail, x.Particular, x.Level) == weapon.TemplateId);
            if (config != null)
            {
                UnlockItem((ItemTypeEnum)config.Genre, config.Detail, config.Particular, config.Level, sync);
            }
        }

        foreach (var skin in Player.InventoryManager.InventoryData.Skins.Values)
        {
            var config = GameData.CardSkinData.Values.FirstOrDefault(x =>
                GameResourceTemplateId.FromGdpl(x.Genre, x.Detail, x.Particular, x.Level) == skin.TemplateId);
            if (config != null)
            {
                UnlockItem((ItemTypeEnum)config.Genre, config.Detail, config.Particular, config.Level, sync);
            }
        }

        foreach (var support in Player.InventoryManager.InventoryData.SupportCards.Values)
        {
            var config = GameData.SupportCardData.FirstOrDefault(x => x.TemplateId == support.TemplateId);
            if (config != null)
            {
                UnlockItem((ItemTypeEnum)config.Genre, config.Detail, config.Particular, config.Level, sync);
            }
        }

        foreach (var item in Player.InventoryManager.InventoryData.Items.Values)
        {
            if (item.ItemType != ItemTypeEnum.TYPE_USEABLE)
                continue;
            if (GameData.OtherItemData.TryGetValue(item.TemplateId, out var config))
            {
                UnlockItem((ItemTypeEnum)config.Genre, config.Detail, config.Particular, config.Level, sync);
            }
        }
    }

    /// <summary>
    /// Unlocks all entries of the specified Riki.json Type (e.g. Type 3 = 后勤, Type 13 = 纪念信物)
    /// for full-unlock / sandbox accounts.
    /// </summary>
    public int UnlockAllByType(uint rikiType, NtfSyncPlayer? sync = null)
    {
        var count = 0;
        foreach (var riki in GameData.RikiData.Values)
        {
            if (riki.Type != rikiType)
                continue;

            var (sid, bit) = GetTaskPosition(riki.Id);
            var mask = 1u << bit;
            var cur = Player.Attributes.GetValue(AttrIds.Riki.TaskGroupId, sid);
            if ((cur & mask) == 0)
            {
                SetBit(sid, mask, sync);
                count++;
            }
        }
        return count;
    }

    public int UnlockAllSouvenirs(NtfSyncPlayer? sync = null) => UnlockAllByType(13, sync);

    public int UnlockAllSupports(NtfSyncPlayer? sync = null) => UnlockAllByType(3, sync);

    private void SetBit(uint rikiId, NtfSyncPlayer? sync)
    {
        var (sid, bit) = GetTaskPosition(rikiId);
        var mask = 1u << bit;

        SetBit(sid, mask, sync);
        SetBit(sid + 500, mask, sync);
    }

    private void SetBit(uint sid, uint mask, NtfSyncPlayer? sync)
    {
        var attr = Player.Attributes.GetOrCreate(AttrIds.Riki.TaskGroupId, sid);
        if ((attr.Val & mask) == mask)
        {
            return;
        }

        attr.Val |= mask;
        if (sync != null)
        {
            Player.Attributes.SyncTo(sync, attr);
        }
    }

    private static (uint Sid, int Bit) GetTaskPosition(uint rikiId)
    {
        var index = rikiId / 1000;
        var value = rikiId % 1000;
        if (index == 0 || value == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rikiId), rikiId, "Riki ID must use the type-prefixed format.");
        }

        var sid = ((index - 1) * 30) + ((value + 29) / 30);
        return (sid, (int)(value % 30));
    }
}
