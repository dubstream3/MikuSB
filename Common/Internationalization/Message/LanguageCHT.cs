namespace MikuSB.Internationalization.Message;

#region Root

public class LanguageCHT
{
    public GameTextCHT Game { get; } = new();
    public ServerTextCHT Server { get; } = new();
    public WordTextCHT Word { get; } = new(); // a placeholder for the actual word text
}

#endregion

#region Layer 1

/// <summary>
///     path: Game
/// </summary>
public class GameTextCHT
{
    public CommandTextCHT Command { get; } = new();
}

/// <summary>
///     path: Server
/// </summary>
public class ServerTextCHT
{
    public WebTextCHT Web { get; } = new();
    public ServerInfoTextCHT ServerInfo { get; } = new();
}

/// <summary>
///     path: Word
/// </summary>
public class WordTextCHT
{
    public string Furniture => "傢俱";
    public string Girl => "角色";
    public string GirlPiece => "角色碎片";
    public string Skin => "皮膚";
    public string WeaponPart => "武器部件";
    public string CallItem => "召喚道具";
    public string SkinPart => "外觀部件";
    public string Profile => "個人資料";
    public string WeaponSkin => "武器外觀";
    public string SupportCard => "支援卡";
    public string Weapon => "武器";
    public string Rank => "星魂";
    public string Avatar => "角色";
    public string Material => "材料";
    public string Pet => "寵物";
    public string Relic => "遺器";
    public string Equipment => "光錐";
    public string Talent => "行跡";
    public string Banner => "卡池";
    public string Activity => "活動";
    public string CdKey => "兌換碼";
    public string VideoKey => "過場動畫金鑰";
    public string Buff => "祝福";
    public string Miracle => "奇物";
    public string Unlock => "奢侈品";
    public string TrainParty => "派對車廂";

    // server info
    public string Config => "配置文件";
    public string Language => "語言";
    public string Log => "日誌";
    public string GameData => "遊戲數據";
    public string Cache => "資源緩存";
    public string CustomData => "自定義數據";
    public string Database => "數據庫";
    public string Command => "命令";
    public string SSL => "SSL";
    public string Ec2b => "Ec2b";
    public string SdkServer => "Web服務器";
    public string Handler => "包處理器";
    public string Dispatch => "全局分發";
    public string Game => "遊戲";
    public string Handbook => "手冊";
    public string NotFound => "未找到";
    public string Error => "錯誤";
    public string FloorInfo => "區域文件";
    public string FloorGroupInfo => "區域組文件";
    public string FloorMissingResult => "傳送與世界生成";
    public string FloorGroupMissingResult => "傳送、怪物戰鬥與世界生成";
    public string Mission => "任務";
    public string MissionInfo => "任務文件";
    public string SubMission => "子任務";
    public string SubMissionInfo => "子任務文件";
    public string MazeSkill => "角色秘技";
    public string MazeSkillInfo => "角色秘技文件";
    public string Dialogue => "模擬宇宙事件";
    public string DialogueInfo => "模擬宇宙事件文件";
    public string Performance => "劇情操作";
    public string PerformanceInfo => "劇情操作文件";
    public string RogueChestMap => "模擬宇宙地圖";
    public string RogueChestMapInfo => "模擬宇宙地圖文件";
    public string ChessRogueRoom => "模擬宇宙DLC";
    public string ChessRogueRoomInfo => "模擬宇宙DLC文件";
    public string SummonUnit => "秘技生成";
    public string SummonUnitInfo => "秘技生成文件";
    public string RogueTournRoom => "差分宇宙";
    public string RogueTournRoomInfo => "差分宇宙房間文件";
    public string TypesOfRogue => "類型的模擬宇宙";
    public string RogueMagicRoom => "不可知域";
    public string RogueMagicRoomInfo => "不可知域房間文件";
    public string RogueDiceSurface => "骰面效果";
    public string RogueDiceSurfaceInfo => "骰面效果文件";
    public string AdventureModifier => "AdventureModifier";
    public string AdventureModifierInfo => "AdventureModifier文件";
    public string RogueMapGen => "RogueMapGen文件";
    public string RogueMiracleGroup => "RogueMiracleGroup文件";
    public string RogueMiracleEffectGen => "RogueMiracleEffectGen文件";

    public string DatabaseAccount => "數據庫賬號";
    public string Tutorial => "教程";
}

#endregion

#region Layer 2

#region GameText

/// <summary>
///     path: Game.Command
/// </summary>
public class CommandTextCHT
{
    public NoticeTextCHT Notice { get; } = new();
    public HelpTextCHT Help { get; } = new();
    public AccountTextCHT Account { get; } = new();
    public GirlTextCHT Girl { get; } = new();
    public GiveAllTextCHT GiveAll { get; } = new();
    public DebugTextCHT Debug { get; } = new();
    public GameCommandTextCHT Game { get; } = new();
    public GameCommandCnTextCHT GameCn { get; } = new();
    public GameCommandHostsCleanTextCHT HostsClean { get; } = new();
    public AttrTextCHT Attr { get; } = new();
    public DlcTextCHT Dlc { get; } = new();
    public LuaTextCHT Lua { get; } = new();
    public MoneyTextCHT Money { get; } = new();
    public QuestTextCHT Quest { get; } = new();
    public BossPvpTextCHT BossPvp { get; } = new();
    public ItemTextCHT Item { get; } = new();
}

/// <summary>
///     path: Game.Command.Attr
/// </summary>
public class AttrTextCHT
{
    public string Desc => "讀寫玩家的屬性值（等級、經驗、技能、貨幣等）";

    public string Usage => "用法：/attr get <gid> <sid> [@uid]\n" +
                           "用法：/attr set <gid> <sid> <value> [@uid]";
}

/// <summary>
///     path: Game.Command.Dlc
/// </summary>
public class DlcTextCHT
{
    public string Desc => "執行期切換任意 DLC 時代（活動復刻）";

    public string Usage => "用法：/dlc <期號> [-save]\n" +
                           "用法：/dlc off\n" +
                           "用法：/dlc status\n" +
                           "-save 表示同時寫進 Config.json，重啟後仍然生效";
}

/// <summary>
///     path: Game.Command.Lua
/// </summary>
public class LuaTextCHT
{
    public string Desc => "在已連線的客戶端裡執行 Lua 程式碼";

    public string Usage => "用法：/lua <Lua 程式碼> [@uid]";
}

/// <summary>
///     path: Game.Command.Money
/// </summary>
public class MoneyTextCHT
{
    public string Desc => "查詢、設定或發放遊戲內貨幣";

    public string Usage => "用法：/money list [@uid]\n" +
                           "用法：/money get <id|名稱> [@uid]\n" +
                           "用法：/money set <id|名稱> <數量> [@uid]\n" +
                           "用法：/money add <id|名稱> <數量> [@uid]\n" +
                           "用法：/money spend <id|名稱> <數量> [-a] [@uid]\n" +
                           "用法：/money seed [@uid]\n" +
                           "用法：/money reset [@uid]\n" +
                           "-a 表示對全部貨幣生效";
}

/// <summary>
///     path: Game.Command.Quest
/// </summary>
public class QuestTextCHT
{
    public string Desc => "一鍵完成全部任務關卡（測試用）";

    public string Usage => "用法：/quest complete_all <1|0|on|off>";
}

/// <summary>
///     path: Game.Command.BossPvp
/// </summary>
public class BossPvpTextCHT
{
    public string Desc => "重置精神擬境的挑戰次數、進度與積分記錄";

    public string Usage => "用法：/bosspvp reset [@uid]";
}

/// <summary>
///     path: Game.Command.Item
/// </summary>
public class ItemTextCHT
{
    public string Desc => "發放指定道具（材料、消耗品等 supplies 模板）";

    public string Usage => "用法：/item <detail> [-p<particular>] [-l<等級>] [-g<類型>] [-c<數量>] [@uid]\n" +
                           "預設：類型 5、particular 1、等級 1、數量 1";

    public string NotFound => "未找到道具模板 {0}！";
    public string Added => "已向玩家添加 {0} 個道具（模板 {1}）！";
}

#endregion

#region ServerText

/// <summary>
///     path: Server.Web
/// </summary>
public class WebTextCHT
{
    public string Maintain => "服務器正在維修, 請稍後嘗試。";
}

/// <summary>
///     path: Server.ServerInfo
/// </summary>
public class ServerInfoTextCHT
{
    public string Shutdown => "關閉中…";
    public string CancelKeyPressed => "已按下取消鍵 (Ctrl + C), 服務器即將關閉…";
    public string StartingServer => "正在啟動 MikuSB";
    public string CurrentVersion => "當前服務端支援的版本: {0}";
    public string InvalidVersion => "目前為不受支援的遊戲版本 {0}\n請更新遊戲到 {1}";
    public string LoadingItem => "正在加載 {0}…";
    public string GeneratingItem => "正在生成 {0}…";
    public string WaitingItem => "正在等待進程 {0} 完成…";
    public string RegisterItem => "註冊了 {0} 個 {1}。";
    public string FailedToLoadItem => "加載 {0} 失敗。";
    public string NewClientSecretKey => "客戶端密鑰不存在, 正在生成新的客戶端密鑰。";
    public string FailedToInitializeItem => "初始化 {0} 失敗。";
    public string FailedToReadItem => "讀取 {0} 失敗, 文件{1}";
    public string GeneratedItem => "已生成 {0}。";
    public string LoadedItem => "已加載 {0}。";
    public string LoadedItems => "已加載 {0} 個 {1}。";
    public string ServerRunning => "{0} 服務器正在監聽 {1}";
    public string ServerStarted => "啟動完成!用時 {0}s, 擊敗了99%的用戶, 輸入 『help』 來獲取命令幫助"; // 玩梗, 考慮英語版本將其本土化
    public string MissionEnabled => "任務系統已啟用, 此功能仍在開發中, 且可能不會按預期工作, 如果遇見任何bug, 請匯報給開發者。";
    public string KeyStoreError => "SSL證書不存在, 已關閉SSL功能。";
    public string CacheLoadSkip => "已跳過緩存加載。";

    public string ConfigMissing => "{0} 缺失, 請檢查你的資源文件夾: {1}, {2} 可能不能使用。";
    public string UnloadedItems => "卸載了所有 {0}。";
    public string SaveDatabase => "已保存數據庫, 用時 {0}s";
    public string WaitForAllDone => "現在還不可以進入遊戲, 請等待所有項目加載完成後再試";

    public string UnhandledException => "發生未經處理的異常: {0}";

    public string CurrentLanguage => "當前語言: {0}";
    public string BuildVersion => "構建版本: {0}";
    public string RequiredResourcesMissing => "缺少必要的資源文件, 正在下載資源包…";
    public string InstallingResources => "正在安裝資源到 {0}…";
    public string ResourcesInstalled => "已安裝 {0} 個資源文件到 {1}。";
    /// <summary>資源數據版本已更新 ({0} → {1}), 正在重新下載整包…</summary>
    public string ResourcesOutdated => "資源數據版本已更新 ({0} → {1}), 正在重新下載整包…";
    public string DownloadSourceDirect => "下載源: {0} (GitHub 直連)";
    public string DownloadSourceMirror => "下載源: {2} (鏡像 {0}/{1}), 直連不可用, 已自動切換";
    public string DownloadProgress => "下載進度 {0}% ({1}/{2}), {3}, 剩餘 {4}, 來源 {5}";
    public string Unknown => "未知";
    public string DownloadedItem => "已從 {1} 下載 {0}。";
    public string DownloadedThroughMirror => "已通過鏡像 {1} 下載 {0} (直連 GitHub 失敗)。";
    public string DownloadSourceFailed => "下載源 {0} 失敗 ({1}), 正在切換下一個源…";
    public string DownloadSourceFailedAll => "下載源 {0} 失敗 ({1}), 已沒有可用的源。";
    public string MirrorHubFallback => "內建加速鏡像均未達到要求，已切換到 {0} 提供的 {1} 個備用節點（節點由 MirrorHub 提供：{2}）。";
    public string SlowSourceFallback => "沒有下載源達到 {0}；改用進度最多的 {1}（{3} 秒內收到 {2}，約 {4}）。網路狀況不佳，本次下載會比平時更久。";
    public string DownloadStalled => "{0} 在 {1} 秒內只收到 {2}, 低於 {3} 的下限";
    public string DownloadNoResponse => "{0} 在 {1} 秒內沒有返回響應頭";
    public string DownloadTimedOut => "{0} 超過 {1} 秒仍未下載完成";
    public string DownloadNoData => "{0} 沒有返回任何數據。";
    public string ConfirmUpdate => "發現新版本: {0} -> {1}。現在更新? [Y/n]: ";
    public string AntiScamSeparator => "============================================================";
    public string AntiScamFree => "MikuSB 完全免費且開源。";
    public string AntiScamScam => "如果你為這個服務端付過錢, 說明你被騙了。";
    public string AntiScamRefund => "請立即申請退款, 並把賣家舉報給我們。";
    public string AntiScamDiscord => "Discord: https://discord.gg/aMwCu9JyUR";

    public string HostsDisabled => "已在啟動選項中禁用 hosts 維護。";
    public string HostsSkipped => "跳過 hosts 維護: 當前啟動渠道不是特定渠道。";
    public string HostsApplied => "已把特定渠道的域名指向本機 ({0})。";
    public string HostsNotElevated => "沒有管理員權限, 無法修改 hosts 文件。請以管理員身份運行服務端, 或在其中用 /game-cn 打印要寫入的條目。";
    public string HostsFailed => "修改 hosts 文件失敗: {0}";
    public string HostsReleased => "已移除託管的 hosts 段落。";
    public string HostsRestoreFailed => "還原 hosts 文件失敗: {0}";
    public string HostsNothingToRemove => "hosts 裡沒有 MikuSB 的託管段落, 無需清理。";
    public string HostsCleanElevated => "清理 hosts 需要管理員權限, 請以管理員身份重新運行。";
    public string HostsCleanUnsupported => "當前系統不支援自動維護 hosts。";

    public string AutoUpdateSkippedNotConfigured => "未配置 GitHub 發布源, 已跳過自動更新。";
    public string AutoUpdateSkippedNoUpdater => "沒有找到 MikuSB.Updater.exe, 已跳過自動更新。";
    public string CurrentBuildVersion => "當前構建版本: {0}";
    public string LatestReleaseMissingAsset => "最新版本 {0} 裡沒有 {1}。";
    public string SkippedUpdateByUser => "已按你的選擇跳過更新 {0}。";
    public string DownloadingUpdate => "正在下載更新 {0}。";
    public string DownloadingResourcePackage => "正在下載資源包。";
    public string FailedToStartUpdater => "啟動 MikuSB.Updater.exe 失敗。";
    public string UpdateHandedOver => "發現新版本 {0}, 已交給更新程序, 本進程即將退出。";
    public string AutoUpdateCheckFailed => "自動更新檢查失敗, 繼續正常啟動。";
    public string LatestReleaseNotAccessible => "無法訪問 GitHub 上的最新發布 (倉庫仍為私有, 屬正常現象)。";
    public string ReleaseLookupFailed => "通過 {0} 查詢發布信息失敗 ({1}), 正在嘗試下一個源。";
    public string ProxyListening => "MikuSB SOCKS5 代理正在監聽 {0}:{1}";
    public string ProxyDisabled => "MikuSB 代理已停用。";
}

#endregion

#endregion

#region Layer 3

#region CommandText

/// <summary>
///     path: Game.Command.Notice
/// </summary>
public class NoticeTextCHT
{
    public string PlayerNotFound => "未找到玩家!";
    public string InvalidArguments => "無效的參數!";
    public string NoPermission => "你沒有權限這麽做!";
    public string CommandNotFound => "未找到命令! 輸入 '/help' 來獲取幫助";
    public string TargetOffline => "目標 {0}({1}) 離線了!清除當前目標";
    public string TargetFound => "找到目標 {0}({1}), 下一次命令將默認對其執行";
    public string TargetNotFound => "未找到目標 {0}!";
    public string InternalError => "在處理命令時發生了內部錯誤: {0}!";
}

/// <summary>
///     path: Game.Command.Help
/// </summary>
public class HelpTextCHT
{
    public string Desc => "顯示幫助信息";
    public string Usage =>
        "用法: /help\n" +
        "用法: /help [命令]";
    public string Commands => "命令: ";
    public string CommandPermission => "所需權限: ";
    public string CommandAlias => "命令別名: ";
}

public class AccountTextCHT
{
    public string Desc => "管理 SDK 登入使用的帳號映射";
    public string Usage =>
        "用法: /account create <郵箱> <UID>\n" +
        "用法: /account delete <郵箱|UID>\n" +
        "用法: /account list";
    public string Created => "已建立帳號映射: {0} -> UID {1}";
    public string CreateFailed => "建立帳號映射失敗: {0}";
    public string Deleted => "已刪除帳號映射: {0} -> UID {1}";
    public string DeleteFailed => "刪除帳號映射失敗: {0}";
    public string DeleteOnline => "帳號在線時無法刪除: {0} -> UID {1}";
    public string NotFound => "未找到帳號: {0}";
}

/// <summary>
///     path: Game.Command.Girl
/// </summary>
public class GirlTextCHT
{
    public string Desc => "新增角色到玩家\n" +
                          "detail 和 particular 可在 Resources/ExcelOutput/card.json 中查看\n\n" +
                          "注意：-1 表示所有角色\n";

    public string Usage =>
        "用法: /girl add <detail/-1> -p<particular> -l<level> -s<star>\n" +
        "用法: /girl level <guid/-1> <level>\n" +
        "用法: /girl neuronic <guid/-1> <level>\n" +
        "用法: /girl break <guid/-1> <level>";

    public string NotFound => "角色不存在！";
    public string Added => "已為玩家新增 {0} 個角色！";
    public string UpdateLevel => "已將 {1} 個角色等級設為 {0}！";
    public string UpdateNeuronicLevel => "已將 {1} 個角色的神經元等級設置為 {0}！";
    public string UpdateBreakLevel => "已将 {1} 个角色的天啟/武格等级设置为 {0}！";
}

/// <summary>
///     path: Game.Command.GiveAll
/// </summary>
public class GiveAllTextCHT
{
    public string Desc => "給予玩家所有物品\n" +
                          "注意：-1 表示全部";
    public string Usage => "用法：/giveall weapon <detail/-1> -p<特定> -l<等級>\n" +
                           "用法：/giveall weaponskin <detail/-1> -p<特定>\n" +
                           "用法：/giveall card <detail/-1> -p<特定> -l<等級>\n" +
                           "用法：/giveall profile <detail/-1> -g<類型> -p<特定> -l<等級>\n" +
                           "用法：/giveall skinpart <detail/-1> -g<類型> -p<特定> -l<等級>\n" +
                           "用法：/giveall weaponpart <detail/-1> -g<類型> -p<特定> -l<等級>\n" +
                           "用法：/giveall call <detail/-1> -g<類型> -p<特定> -l<等級>\n" +
                           "用法：/giveall skin <detail/-1> -g<類型> -p<特定> -l<等級>\n" +
                           "用法：/giveall furniture <detail/-1> -g<類型> -p<特定> -l<等級>\n" +
                           "用法：/giveall piece <detail/-1> -p<特定> -c<數量>\n" +
                           "用法：/giveall girl <detail/-1> -p<特定>";
    public string NotFound => "未找到 {0}！";
    public string GiveAllItems => "已向玩家添加 {0} 個 {1}！";
}

/// <summary>
///     path: Game.Command.Debug
/// </summary>
public class DebugTextCHT
{
    public string Desc => "切換調試封包輸出";
    public string Usage => "用法: /debug [on|off|simple|detail|file]";
    public string Enabled => "已啟用調試封包輸出。";
    public string Disabled => "已停用調試封包輸出。";
    public string SimpleEnabled => "已啟用簡易調試封包輸出。";
    public string DetailEnabled => "已啟用詳細調試封包輸出。";
    public string FileEnabled => "個人調試檔案輸出已啟用。";
    public string FileDisabled => "個人調試檔案輸出已停用。";
}

public class GameCommandTextCHT
{
    public string Desc => "使用補丁注入啟動已配置的遊戲";
    public string Usage => "用法: /game [額外遊戲參數]";
    public string Started => "遊戲已啟動。PID: {0}";
    public string Failed => "遊戲啟動失敗: {0}";
}

public class GameCommandCnTextCHT
{
    public string Desc => "寫入 hosts 或注入國服補丁 DLL，然後啟動特定渠道的用戶端";
    public string Usage => "用法: /game-cn [-hosts|-dll] [額外遊戲參數]";
    public string Started => "遊戲已啟動。PID: {0}";
    public string Failed => "遊戲啟動失敗: {0}";
    public string HostsUpdated => "已更新 hosts 檔案: {0}";
    public string HostsCurrent => "hosts 已包含託管條目。";
    public string HostsFailed => "寫入 hosts 失敗: {0}";
    public string NeedAdmin => "寫入 hosts 需要管理員權限。請以管理員身分重新啟動伺服器, 或手動把下面這段加入 {0}:\n{1}";
    public string Unsupported => "當前系統不支援自動維護 hosts。";
    public string DllMode => "DLL 注入模式：不改 hosts，直接注入國服補丁。";
    public string DllStarted => "遊戲已啟動（國服 DLL 注入）。PID: {0}";
    public string DllFailed => "遊戲啟動失敗（DLL 注入）: {0}";
    public string DllMissing => "國服補丁 DLL 無法注入: {0}";
}

public class GameCommandHostsCleanTextCHT
{
    public string Desc => "移除 /game-cn 寫入 hosts 的託管段落";
    public string Usage => "用法: /hosts-clean";
    public string Removed => "已移除 hosts 中的託管段落, 並清空了 DNS 快取: {0}";
    public string NothingToRemove => "hosts 裡沒有 MikuSB 的託管段落, 無需清理: {0}";
    public string NeedAdmin => "清理 hosts 需要管理員權限, 請以管理員身份重新啟動服務端後再試: {0}";
    public string Failed => "清理 hosts 失敗: {0}";
    public string Unsupported => "當前系統不支援自動維護 hosts。";
    public string DllMode => "DLL 注入模式：不改 hosts，直接注入國服補丁。";
    public string DllStarted => "遊戲已啟動（國服 DLL 注入）。PID: {0}";
    public string DllFailed => "遊戲啟動失敗（DLL 注入）: {0}";
    public string DllMissing => "國服補丁 DLL 無法注入: {0}";
}

#endregion

#endregion
