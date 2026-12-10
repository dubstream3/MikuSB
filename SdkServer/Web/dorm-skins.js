/* ============================================================================
 * Dorm Skins Manager (UI Placeholder — Finalized UX Spec)
 * - Source: dubstream3/MikuSB-Resource (dedicated Release tag + dorm-skins-manifest.json)
 * - Variant: PC HD only
 * - Base pack: ZDorm17Base auto-deployed when >= 1 skin is active, removed when 0 active
 * - Cache dir: mod/dorm-skins/ (copied to Game\Content\Paks\mods\)
 * - Running-game handling: Pending Plan (queued changes applied after Game.exe exits)
 * - Thumbnails: reserved slot per skin; all skins selectable without compat gating
 * ============================================================================ */

const DORM_SKIN_NPCS = [
  { npc: '001', name: '安卡西雅', en: 'Acacia' },
  { npc: '003', name: '丽达', en: 'Nita' },
  { npc: '004', name: '芙提雅', en: 'Fritia' },
  { npc: '005', name: '茉莉安', en: 'Marian' },
  { npc: '006', name: '晴', en: 'Haru' },
  { npc: '007', name: '琴诺', en: 'Cherno' },
  { npc: '008', name: '芬妮', en: 'Fenny' },
  { npc: '010', name: '肴', en: 'Yao' },
  { npc: '011', name: '恩雅', en: 'Enya' },
  { npc: '012', name: '猫汐尔', en: 'Mauxir' },
  { npc: '013', name: '瑟瑞斯', en: 'Siris' },
  { npc: '014', name: '辰星', en: 'Chenxing' },
  { npc: '015', name: '凯茜娅', en: 'Katya' },
  { npc: '016', name: '伊切尔', en: 'Eatchel' },
  { npc: '017', name: '苔丝', en: 'Tess' },
  { npc: '018', name: '龙舌兰', en: 'Vidya' },
  { npc: '020', name: '卜卜', en: 'Bubu' }
];

const DORM_SKIN_NPC_MAP = Object.fromEntries(DORM_SKIN_NPCS.map((c) => [c.npc, c]));

// Mirror of scripts/build_dorm_skin_pack.ps1 ($Catalog), PC HD variant.
// All skins are listed uniformly without compatibility gating; thumbnailUrl reserved for manifest.
const DORM_SKIN_CATALOG = [
  { npc: '001', tag: 'girl001_02', name: '不灭榜首', sizeMB: 3.2 },
  { npc: '001', tag: 'girl001b_02', name: '缘音回响', sizeMB: 3.8 },
  { npc: '001', tag: 'girl001b_02_lv2', name: '缘音回响 (lv2)', sizeMB: 3.8 },
  { npc: '003', tag: 'girl003a_02', name: '林间潋滟', sizeMB: 3.4 },
  { npc: '003', tag: 'girl003a_03', name: '轻罗曼舞', sizeMB: 3.6 },
  { npc: '004', tag: 'girl004b_03', name: '草莓甜心', sizeMB: 3.2 },
  { npc: '004', tag: 'girl004b_04', name: '泳池护卫', sizeMB: 3.3 },
  { npc: '004', tag: 'girl004c_02', name: '国主驾到', sizeMB: 3.5 },
  { npc: '005', tag: 'girl005b_02', name: '灿阳一刻', sizeMB: 3.1 },
  { npc: '005', tag: 'girl005b_03', name: '绒尾迷梦', sizeMB: 3.4 },
  { npc: '005', tag: 'girl005c_02', name: '纯白恋羽', sizeMB: 3.4 },
  { npc: '006', tag: 'girl006_02', name: '不灭锋铭', sizeMB: 3.3 },
  { npc: '006', tag: 'girl006b_02', name: '清光虔愿', sizeMB: 3.5 },
  { npc: '006', tag: 'girl006b_03', name: '剑意逍遥', sizeMB: 3.7 },
  { npc: '007', tag: 'girl007a_05', name: 'girl007a_05', sizeMB: 3.5 },
  { npc: '008', tag: 'girl008b_02', name: '绽于恋时', sizeMB: 3.3 },
  { npc: '008', tag: 'girl008b_03', name: '金狮舞瑞', sizeMB: 3.6 },
  { npc: '008', tag: 'girl008c_02', name: '夕晖蜜约', sizeMB: 3.4 },
  { npc: '008', tag: 'girl008c_03', name: '颂夜欢歌', sizeMB: 3.5 },
  { npc: '008', tag: 'girl008c_04', name: '轻纱暖寐', sizeMB: 3.6 },
  { npc: '010', tag: 'girl010_04', name: '生活宗旨', sizeMB: 3.4 },
  { npc: '010', tag: 'girl010a_04', name: '暧馨侍奉', sizeMB: 3.3 },
  { npc: '010', tag: 'girl010b_02', name: '暖夜情醺', sizeMB: 3.5 },
  { npc: '010', tag: 'girl010b_03', name: '共待曙明', sizeMB: 3.6 },
  { npc: '010', tag: 'girl010b_04', name: '暖雾凝眸', sizeMB: 3.5 },
  { npc: '011', tag: 'girl011_03', name: '不灭柔情', sizeMB: 3.3 },
  { npc: '011', tag: 'girl011b_02', name: '望云清咏', sizeMB: 3.6 },
  { npc: '011', tag: 'girl011b_03', name: '秘密侍奉', sizeMB: 3.4 },
  { npc: '011', tag: 'girl011b_04', name: '恋恋秋行', sizeMB: 3.4 },
  { npc: '012', tag: 'girl012b_02', name: '喵语祈念', sizeMB: 3.2 },
  { npc: '013', tag: 'girl013b_02', name: '碧波浮游', sizeMB: 3.4 },
  { npc: '013', tag: 'girl013b_03', name: '霄倾君怀', sizeMB: 3.7 },
  { npc: '014', tag: 'girl014b_02', name: '欣描红妆', sizeMB: 3.5 },
  { npc: '014', tag: 'girl014b_03', name: '慵倚花阴', sizeMB: 3.6 },
  { npc: '014', tag: 'girl014b_04', name: '柔倚身畔', sizeMB: 3.4 },
  { npc: '015', tag: 'girl015a_02', name: '沐浪倦姿', sizeMB: 3.3 },
  { npc: '015', tag: 'girl015a_04', name: '绮锦流韵', sizeMB: 3.7 },
  { npc: '015', tag: 'girl015b_02', name: '星抚恋音', sizeMB: 3.5 },
  { npc: '015', tag: 'girl015b_03', name: '花间蝶踪', sizeMB: 3.8 },
  { npc: '016', tag: 'girl016_04', name: '捕猎演习', sizeMB: 3.1 },
  { npc: '017', tag: 'girl017a_02', name: '恋如花舞', sizeMB: 3.4 },
  { npc: '018', tag: 'girl018_03', name: '舞夜与焰', sizeMB: 3.6 },
  { npc: '018', tag: 'girl018a_02', name: '云端之邀', sizeMB: 3.5 },
  { npc: '018', tag: 'girl018a_03', name: '海境鲛梦', sizeMB: 3.9 },
  { npc: '020', tag: 'girl020_02', name: '元气愈养', sizeMB: 3.2 },
  { npc: '020', tag: 'girl020_03', name: '畅饮狂欢', sizeMB: 3.3 },
  { npc: '020', tag: 'girl020_04', name: '雨沁轻衫', sizeMB: 3.4 },
  { npc: '020', tag: 'girl020a_02', name: '绮恋星灵', sizeMB: 3.5 }
].map((item) => Object.assign({}, item, {
  id: item.npc + ':' + item.tag,
  pak: 'Patch_Xpand_AntiAmend_ZSwap' + item.npc + '_' + item.tag + '_100_P.pak',
  remoteVersion: '1.1.0',
  thumbnailUrl: ''
}));

const DORM_SKIN_STRINGS = {
  zh_CN: {
    'dormSkins.slot.section': '专项扩展槽位',
    'dormSkins.slot.title': '战斗皮肤进宿舍（PC 高清版）',
    'dormSkins.slot.badge': 'UI 占位',
    'dormSkins.slot.desc': '托管于 dubstream3/MikuSB-Resource 独立 Release（dorm-skins-manifest.json）。所有皮肤缓存在服务端 mod/dorm-skins/，按文件复制部署到游戏 mods 目录；每个角色限部署 1 套，有部署时自动带入基础包 ZDorm17Base，全部撤下时自动移除基础包。',
    'dormSkins.slot.open': '管理宿舍皮肤 →',
    'dormSkins.slot.summary': '已部署 {0} / {1} 角色 · 本地缓存 {2} / {3} 套 · 待更新 {4} 套',
    'dormSkins.slot.pendingBadge': '暂存待生效：{0} 项',
    'dormSkins.slot.baseActive': '基础包 ZDorm17Base 已随皮肤部署',
    'dormSkins.slot.baseIdle': '基础包未部署（启用任意皮肤时自动部署）',
    'dormSkins.back': '返回 MOD 管理',
    'dormSkins.title': '战斗皮肤进宿舍',
    'dormSkins.hdBadge': 'PC 高清版',
    'dormSkins.placeholderBanner': '当前为 UI 占位预览：下载、暂存待生效方案、部署复制与独立检查更新均在浏览器内存模拟，暂不写入磁盘。',
    'dormSkins.simRunningLabel': '模拟 Game.exe 运行中（预览暂存待生效）',
    'dormSkins.gameRunningWarn': '检测到游戏进程（Game.exe）正在运行：不能直接覆盖游戏 mods 目录中的 .pak。你可以继续下载皮肤到工具缓存，对部署的修改将自动进入「暂存待生效方案」，待游戏关闭后一键/自动同步（或在下次启动游戏前自动应用）。',
    'dormSkins.pendingBanner': '当前有 {0} 项暂存待生效变更（{1}）。',
    'dormSkins.pendingBannerLocked': '检测到游戏正在运行：请先完全退出游戏，再同步暂存方案到游戏 mods 目录（下次通过面板启动游戏前也会自动同步）。',
    'dormSkins.pendingBannerReady': '游戏未运行，可立即将暂存方案同步至游戏 mods 目录。',
    'dormSkins.pending.applyNow': '立即应用暂存方案 ({0})',
    'dormSkins.pending.discard': '撤销暂存',
    'dormSkins.pending.queuedSet': '游戏运行中：已将「{0} - {1}」加入暂存待生效方案。',
    'dormSkins.pending.queuedRemove': '游戏运行中：已将「撤下 {0} 皮肤」加入暂存待生效方案。',
    'dormSkins.pending.applied': '已将 {0} 项暂存变更同步至游戏 mods 目录{1}。',
    'dormSkins.pending.baseAdded': '（已自动部署基础包 ZDorm17Base）',
    'dormSkins.pending.baseRemoved': '（所有皮肤已撤下，已自动移除基础包 ZDorm17Base）',
    'dormSkins.pending.discarded': '已撤销所有暂存变更，恢复为当前游戏实际部署状态。',
    'dormSkins.card.deployed': '已部署角色',
    'dormSkins.card.cached': '本地缓存皮肤',
    'dormSkins.card.updates': '可独立更新',
    'dormSkins.card.basePack': '必装基础包 (ZDorm17Base)',
    'dormSkins.base.deployed': '已随皮肤部署 · v{0}',
    'dormSkins.base.cachedIdle': '已缓存未部署 · v{0}',
    'dormSkins.base.update': '有更新 · v{0} → v{1}',
    'dormSkins.base.none': '未缓存',
    'dormSkins.base.updateBtn': '更新基础包',
    'dormSkins.cacheDir': '工具缓存目录',
    'dormSkins.gameDir': '游戏部署目录（文件复制）',
    'dormSkins.manifestSource': '远端清单来源',
    'dormSkins.toolbar.downloadSelected': '下载选中皮肤 ({0})',
    'dormSkins.toolbar.downloading': '正在下载… ({0}/{1})',
    'dormSkins.toolbar.checkAll': '检查全部更新',
    'dormSkins.toolbar.selectVisible': '全选当前列表',
    'dormSkins.toolbar.clearSelect': '清空勾选',
    'dormSkins.filter.npcAll': '全部角色 ({0})',
    'dormSkins.filter.statusAll': '全部状态',
    'dormSkins.filter.statusSelected': '仅已勾选下载',
    'dormSkins.filter.statusCached': '已缓存',
    'dormSkins.filter.statusDeployed': '已部署 / 暂存部署',
    'dormSkins.filter.statusPending': '仅暂存待生效',
    'dormSkins.filter.statusUpdatable': '有可用更新',
    'dormSkins.filter.search': '搜索角色名 / 时装名 / pak 标签…',
    'dormSkins.th.select': '下载',
    'dormSkins.th.thumb': '预览',
    'dormSkins.th.npc': '角色',
    'dormSkins.th.skin': '时装与 PAK',
    'dormSkins.th.cache': '本地缓存与版本',
    'dormSkins.th.deploy': '游戏部署（每角色限 1 套）',
    'dormSkins.th.update': '独立更新',
    'dormSkins.thumb.placeholder': '缩略图',
    'dormSkins.cache.none': '未下载',
    'dormSkins.cache.ready': '已缓存 · v{0}',
    'dormSkins.cache.updatable': '有更新 · v{0} → v{1}',
    'dormSkins.state.inGame': '已部署',
    'dormSkins.state.pendingAdd': '待部署',
    'dormSkins.state.pendingRemove': '待撤下',
    'dormSkins.deploy.active': '已部署（点击撤下）',
    'dormSkins.deploy.pendingActive': '已暂存部署（点击取消）',
    'dormSkins.deploy.set': '部署到游戏',
    'dormSkins.deploy.stageSet': '暂存部署',
    'dormSkins.deploy.replace': '替换当前部署',
    'dormSkins.deploy.stageReplace': '暂存替换',
    'dormSkins.deploy.needCache': '需先下载缓存',
    'dormSkins.action.checkOne': '检查更新',
    'dormSkins.action.updateOne': '更新此皮肤',
    'dormSkins.download.empty': '请先勾选至少一个要下载的皮肤。',
    'dormSkins.download.progress': '批量下载占位：正在处理 {0}（已完成 {1}/{2}，跳过已有 {3}）',
    'dormSkins.download.done': '批量下载完成：新下载 {0} 套，跳过已存在 {1} 套（已缓存在 mod/dorm-skins/）。',
    'dormSkins.download.allSkipped': '选中的 {0} 套皮肤均已存在于 mod/dorm-skins/ 缓存中，已全部跳过。',
    'dormSkins.checkAll.done': '更新检查完成（占位）：发现 {0} 套皮肤存在新版本。',
    'dormSkins.checkOne.latest': '「{0}」已是最新版本（v{1}）。',
    'dormSkins.checkOne.found': '检测到「{0}」有新版本：v{1} → v{2}。',
    'dormSkins.updateOne.done': '已独立更新「{0}」至 v{1}（缓存已刷新{2}）。',
    'dormSkins.updateOne.syncedGame': '并同步复制到游戏 mods',
    'dormSkins.updateOne.gameLocked': '已更新 mod/dorm-skins/ 缓存至 v{1}；游戏运行中，已记入暂存方案待退出后同步到游戏。',
    'dormSkins.deploy.ok': '已将「{0} - {1}」复制到游戏 mods 目录{2}。',
    'dormSkins.deploy.removed': '已撤下「{0}」的宿舍皮肤{1}。',
    'dormSkins.emptyList': '当前筛选条件下没有匹配的皮肤。',
    'dormSkins.footerNote': '说明：仅校验码（SHA256）与文件名同时符合清单的 .pak 会归入本槽位与预制管理；未匹配校验码的文件将保留在主 MOD 页以防误覆盖。所有角色均可缓存多套皮肤，但每个角色同一时间仅部署 1 套。'
  },
  en_US: {
    'dormSkins.slot.section': 'Dedicated Extension Slot',
    'dormSkins.slot.title': 'Combat Skins in Dorm (PC HD)',
    'dormSkins.slot.badge': 'UI Placeholder',
    'dormSkins.slot.desc': 'Hosted via dedicated Release on dubstream3/MikuSB-Resource (dorm-skins-manifest.json). Cached under mod/dorm-skins/ and deployed by file copy to Game\\Content\\Paks\\mods. Max 1 skin per character; ZDorm17Base is auto-deployed with the first skin and removed when all skins are cleared.',
    'dormSkins.slot.open': 'Configure Dorm Skins →',
    'dormSkins.slot.summary': 'Deployed {0} / {1} chars · Cached {2} / {3} skins · {4} update(s)',
    'dormSkins.slot.pendingBadge': 'Pending plan: {0}',
    'dormSkins.slot.baseActive': 'ZDorm17Base active with skins',
    'dormSkins.slot.baseIdle': 'Base pack idle (auto-deployed when any skin is enabled)',
    'dormSkins.back': 'Back to Mod Manager',
    'dormSkins.title': 'Combat Skins in Dorm',
    'dormSkins.hdBadge': 'PC HD',
    'dormSkins.placeholderBanner': 'UI Placeholder preview: download, pending plan, deploy copy, and per-skin update checks are simulated in browser memory without touching disk files.',
    'dormSkins.simRunningLabel': 'Simulate Game.exe running (preview pending plan)',
    'dormSkins.gameRunningWarn': 'Game.exe appears to be running: .pak files in Game\\Content\\Paks\\mods are locked. Downloads to tool cache still work, while deployment changes are queued into a Pending Plan to sync once the game exits (or automatically before next launch).',
    'dormSkins.pendingBanner': '{0} pending change(s) queued ({1}).',
    'dormSkins.pendingBannerLocked': 'Game.exe is running: close the game to apply queued changes (or they will auto-sync before next launch from the panel).',
    'dormSkins.pendingBannerReady': 'Game is not running. You can apply the queued plan to Game\\Content\\Paks\\mods now.',
    'dormSkins.pending.applyNow': 'Apply pending plan ({0})',
    'dormSkins.pending.discard': 'Discard pending',
    'dormSkins.pending.queuedSet': 'Game running: queued "{0} - {1}" in Pending Plan.',
    'dormSkins.pending.queuedRemove': 'Game running: queued removal of "{0}" dorm skin in Pending Plan.',
    'dormSkins.pending.applied': 'Synced {0} pending change(s) to game mods folder{1}.',
    'dormSkins.pending.baseAdded': ' (ZDorm17Base auto-deployed)',
    'dormSkins.pending.baseRemoved': ' (all skins removed, ZDorm17Base auto-removed)',
    'dormSkins.pending.discarded': 'Discarded pending changes and restored current in-game state.',
    'dormSkins.card.deployed': 'Deployed characters',
    'dormSkins.card.cached': 'Cached skins',
    'dormSkins.card.updates': 'Updates available',
    'dormSkins.card.basePack': 'Required Base (ZDorm17Base)',
    'dormSkins.base.deployed': 'Active · v{0}',
    'dormSkins.base.cachedIdle': 'Cached (idle) · v{0}',
    'dormSkins.base.update': 'Update · v{0} → v{1}',
    'dormSkins.base.none': 'Not cached',
    'dormSkins.base.updateBtn': 'Update base',
    'dormSkins.cacheDir': 'Tool cache dir',
    'dormSkins.gameDir': 'Game deploy dir (file copy)',
    'dormSkins.manifestSource': 'Remote manifest source',
    'dormSkins.toolbar.downloadSelected': 'Download selected ({0})',
    'dormSkins.toolbar.downloading': 'Downloading… ({0}/{1})',
    'dormSkins.toolbar.checkAll': 'Check all updates',
    'dormSkins.toolbar.selectVisible': 'Select visible',
    'dormSkins.toolbar.clearSelect': 'Clear selection',
    'dormSkins.filter.npcAll': 'All characters ({0})',
    'dormSkins.filter.statusAll': 'All states',
    'dormSkins.filter.statusSelected': 'Selected for download',
    'dormSkins.filter.statusCached': 'Cached locally',
    'dormSkins.filter.statusDeployed': 'Deployed / Pending deploy',
    'dormSkins.filter.statusPending': 'Pending changes only',
    'dormSkins.filter.statusUpdatable': 'Update available',
    'dormSkins.filter.search': 'Search character / skin / pak tag…',
    'dormSkins.th.select': 'Get',
    'dormSkins.th.thumb': 'Preview',
    'dormSkins.th.npc': 'Character',
    'dormSkins.th.skin': 'Skin & PAK',
    'dormSkins.th.cache': 'Local Cache & Version',
    'dormSkins.th.deploy': 'Game Deploy (1 per char)',
    'dormSkins.th.update': 'Per-Skin Update',
    'dormSkins.thumb.placeholder': 'Thumb',
    'dormSkins.cache.none': 'Not downloaded',
    'dormSkins.cache.ready': 'Cached · v{0}',
    'dormSkins.cache.updatable': 'Update · v{0} → v{1}',
    'dormSkins.state.inGame': 'Active',
    'dormSkins.state.pendingAdd': 'Pending',
    'dormSkins.state.pendingRemove': 'Pending off',
    'dormSkins.deploy.active': 'Deployed (click to remove)',
    'dormSkins.deploy.pendingActive': 'Queued deploy (click to cancel)',
    'dormSkins.deploy.set': 'Deploy to game',
    'dormSkins.deploy.stageSet': 'Queue deploy',
    'dormSkins.deploy.replace': 'Switch to this',
    'dormSkins.deploy.stageReplace': 'Queue switch',
    'dormSkins.deploy.needCache': 'Download first',
    'dormSkins.action.checkOne': 'Check update',
    'dormSkins.action.updateOne': 'Update skin',
    'dormSkins.download.empty': 'Select at least one skin to download.',
    'dormSkins.download.progress': 'Batch download (mock): processing {0} ({1}/{2}, skipped {3} existing)',
    'dormSkins.download.done': 'Batch download complete: downloaded {0}, skipped {1} already cached in mod/dorm-skins/.',
    'dormSkins.download.allSkipped': 'All {0} selected skin(s) are already in mod/dorm-skins/ cache and were skipped.',
    'dormSkins.checkAll.done': 'Update check complete (mock): {0} skin(s) have updates available.',
    'dormSkins.checkOne.latest': '"{0}" is up to date (v{1}).',
    'dormSkins.checkOne.found': 'Update found for "{0}": v{1} → v{2}.',
    'dormSkins.updateOne.done': 'Updated "{0}" to v{1} (cache refreshed{2}).',
    'dormSkins.updateOne.syncedGame': ' & copied to game mods',
    'dormSkins.updateOne.gameLocked': 'Updated mod/dorm-skins/ cache to v{1}; Game.exe is running so game sync is queued in Pending Plan.',
    'dormSkins.deploy.ok': 'Copied "{0} - {1}" to game mods folder{2}.',
    'dormSkins.deploy.removed': 'Removed dorm skin for "{0}"{1}.',
    'dormSkins.emptyList': 'No skins match the current filters.',
    'dormSkins.footerNote': 'Note: Only .pak files matching both filename and manifest SHA256 are grouped into this slot / preset management; mismatched files remain visible on the main Mods page. Multiple skins can be cached per character, but only 1 is deployed to the game at a time.'
  }
};

function installDormSkinsStrings() {
  for (const [key, val] of Object.entries(DORM_SKIN_STRINGS.zh_CN)) {
    STRINGS.zh_CN[key] = val;
    STRINGS.zh_TW[key] = val;
  }
  for (const [key, val] of Object.entries(DORM_SKIN_STRINGS.en_US)) {
    STRINGS.en_US[key] = val;
  }
}

// In-memory placeholder state.
const dormSkinsState = {
  filterNpc: 'all',
  filterStatus: 'all',
  search: '',
  simulateGameRunning: false,
  downloading: false,
  downloadBanner: null,
  basePack: {
    cached: true,
    deployed: true,
    localVersion: '1.0.0',
    remoteVersion: '1.1.0',
    hasUpdate: true,
    pendingSync: false
  },
  // Set of skin IDs checked for batch download
  selectedForDownload: new Set(['001:girl001b_02', '003:girl003a_03', '008:girl008c_04']),
  // Map: skinId -> { localVersion, hasUpdate }
  cached: {
    '001:girl001b_02': { localVersion: '1.1.0', hasUpdate: false },
    '003:girl003a_02': { localVersion: '1.0.0', hasUpdate: true },
    '004:girl004b_03': { localVersion: '1.1.0', hasUpdate: false },
    '008:girl008c_04': { localVersion: '1.0.0', hasUpdate: true },
    '014:girl014b_04': { localVersion: '1.1.0', hasUpdate: false }
  },
  // Actual in-game deployed map: npc -> skinId
  deployedByNpc: {
    '001': '001:girl001b_02',
    '008': '008:girl008c_04',
    '014': '014:girl014b_04'
  },
  // Pending plan overrides while Game.exe is running:
  // npc -> skinId (set/replace) | null (remove). Absence means no pending change for this npc.
  pendingByNpc: {},
  // Skin IDs updated in cache while currently deployed & Game.exe was running
  pendingCacheRefresh: new Set()
};

function dormNpcDisplay(npc) {
  const info = DORM_SKIN_NPC_MAP[npc];
  if (!info) return npc;
  return state.lang === 'en_US' ? `${npc} ${info.en}` : `${npc} ${info.name}`;
}

function dormEffectiveSkinForNpc(npc) {
  if (Object.prototype.hasOwnProperty.call(dormSkinsState.pendingByNpc, npc)) {
    return dormSkinsState.pendingByNpc[npc]; // string skinId or null
  }
  return dormSkinsState.deployedByNpc[npc] || null;
}

function dormPendingChangesSummary() {
  const items = [];
  for (const [npc, targetId] of Object.entries(dormSkinsState.pendingByNpc)) {
    const currentId = dormSkinsState.deployedByNpc[npc] || null;
    if (targetId === currentId) continue;
    const npcLabel = dormNpcDisplay(npc);
    if (!targetId) {
      items.push(`${npcLabel} → 默认`);
    } else {
      const s = DORM_SKIN_CATALOG.find((x) => x.id === targetId);
      items.push(`${npcLabel} → ${s ? s.name : targetId}`);
    }
  }
  dormSkinsState.pendingCacheRefresh.forEach((id) => {
    const s = DORM_SKIN_CATALOG.find((x) => x.id === id);
    if (s) items.push(`${s.name} (更新同步)`);
  });
  if (dormSkinsState.basePack.pendingSync) {
    items.push('ZDorm17Base (更新同步)');
  }
  return items;
}

function dormSkinStats() {
  const deployedCount = Object.keys(dormSkinsState.deployedByNpc).length;
  const cachedIds = Object.keys(dormSkinsState.cached);
  const updateCount = cachedIds.filter((id) => dormSkinsState.cached[id].hasUpdate).length;
  const pendingItems = dormPendingChangesSummary();
  return {
    deployedCount,
    totalNpcs: DORM_SKIN_NPCS.length,
    cachedCount: cachedIds.length,
    totalSkins: DORM_SKIN_CATALOG.length,
    updateCount,
    pendingCount: pendingItems.length,
    pendingItems
  };
}

function dormSyncBasePackState() {
  const activeCount = Object.keys(dormSkinsState.deployedByNpc).length;
  const wasDeployed = dormSkinsState.basePack.deployed;
  if (activeCount > 0) {
    dormSkinsState.basePack.cached = true;
    dormSkinsState.basePack.deployed = true;
    if (!wasDeployed) return 'added';
  } else {
    dormSkinsState.basePack.deployed = false;
    if (wasDeployed) return 'removed';
  }
  return 'unchanged';
}

function renderDormSkinsSlotCard(snap) {
  const stats = dormSkinStats();
  const baseBadge = dormSkinsState.basePack.deployed
    ? '<span class="pill ok">' + esc(t('dormSkins.slot.baseActive')) + '</span>'
    : '<span class="pill muted">' + esc(t('dormSkins.slot.baseIdle')) + '</span>';
  const updateBadge = stats.updateCount > 0
    ? '<span class="pill warn">' + esc(t('dormSkins.card.updates')) + ': ' + stats.updateCount + '</span>'
    : '';
  const pendingBadge = stats.pendingCount > 0
    ? '<span class="pill warn">' + esc(t('dormSkins.slot.pendingBadge', stats.pendingCount)) + '</span>'
    : '';
  const statusClass = stats.pendingCount > 0 ? 'partial' : (stats.deployedCount > 0 ? 'enabled' : '');

  return `
    <div class="mod-card dorm-slot-card ${statusClass}">
      <div class="mod-card-head">
        <div class="mod-card-title">
          <h4>${esc(t('dormSkins.slot.title'))}</h4>
          <span class="pill">${esc(t('dormSkins.slot.badge'))}</span>
          ${baseBadge}
          ${pendingBadge}
          ${updateBadge}
        </div>
        <div class="mod-card-actions">
          <a class="link-btn dorm-open-btn" href="#/mods/dorm-skins">${esc(t('dormSkins.slot.open'))}</a>
        </div>
      </div>
      <div class="mod-card-meta">
        <span>${esc(t('dormSkins.slot.summary', stats.deployedCount, stats.totalNpcs, stats.cachedCount, stats.totalSkins, stats.updateCount))}</span>
        ${snap && snap.game_running ? '<span class="warn-text">Game.exe 运行中</span>' : ''}
      </div>
      <p class="mod-card-desc">${esc(t('dormSkins.slot.desc'))}</p>
    </div>
  `;
}

async function renderDormSkinsPage() {
  setActiveTab('mods');
  let snap = { ready: true, game_running: false, game_mods_dir: '' };
  try {
    const data = await api('/mods?lang=' + encodeURIComponent(state.lang));
    if (data && data.snapshot) snap = data.snapshot;
  } catch (e) {
    // Allow placeholder UI to remain previewable even if /mods fails.
  }

  const paint = () => {
    const isGameRunning = Boolean(snap.game_running || dormSkinsState.simulateGameRunning);
    const stats = dormSkinStats();
    const q = (dormSkinsState.search || '').trim().toLowerCase();

    const filtered = DORM_SKIN_CATALOG.filter((item) => {
      if (dormSkinsState.filterNpc !== 'all' && item.npc !== dormSkinsState.filterNpc) return false;
      const cacheEntry = dormSkinsState.cached[item.id];
      const actualId = dormSkinsState.deployedByNpc[item.npc] || null;
      const effectiveId = dormEffectiveSkinForNpc(item.npc);
      const isPendingRow =
        (effectiveId === item.id && actualId !== item.id) ||
        (actualId === item.id && effectiveId !== item.id) ||
        dormSkinsState.pendingCacheRefresh.has(item.id);

      if (dormSkinsState.filterStatus === 'selected' && !dormSkinsState.selectedForDownload.has(item.id)) return false;
      if (dormSkinsState.filterStatus === 'cached' && !cacheEntry) return false;
      if (dormSkinsState.filterStatus === 'deployed' && effectiveId !== item.id && actualId !== item.id) return false;
      if (dormSkinsState.filterStatus === 'pending' && !isPendingRow) return false;
      if (dormSkinsState.filterStatus === 'updatable' && !(cacheEntry && cacheEntry.hasUpdate)) return false;
      if (q) {
        const npcInfo = DORM_SKIN_NPC_MAP[item.npc] || {};
        const hay = `${item.npc} ${npcInfo.name || ''} ${npcInfo.en || ''} ${item.name} ${item.tag} ${item.pak}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });

    const npcOptions = [
      `<option value="all"${dormSkinsState.filterNpc === 'all' ? ' selected' : ''}>${esc(t('dormSkins.filter.npcAll', DORM_SKIN_NPCS.length))}</option>`
    ].concat(DORM_SKIN_NPCS.map((c) => {
      const effId = dormEffectiveSkinForNpc(c.npc);
      const effSkin = effId ? DORM_SKIN_CATALOG.find((s) => s.id === effId) : null;
      const hasPending = Object.prototype.hasOwnProperty.call(dormSkinsState.pendingByNpc, c.npc);
      const mark = effSkin ? ` ${hasPending ? '⏳' : '★'} ${effSkin.name}` : (hasPending ? ' ⏳ 默认' : '');
      return `<option value="${esc(c.npc)}"${dormSkinsState.filterNpc === c.npc ? ' selected' : ''}>${esc(dormNpcDisplay(c.npc) + mark)}</option>`;
    })).join('');

    const base = dormSkinsState.basePack;
    const baseText = !base.cached
      ? t('dormSkins.base.none')
      : base.hasUpdate
        ? t('dormSkins.base.update', base.localVersion, base.remoteVersion)
        : base.deployed
          ? t('dormSkins.base.deployed', base.localVersion)
          : t('dormSkins.base.cachedIdle', base.localVersion);

    let pendingBannerHtml = '';
    if (stats.pendingCount > 0) {
      pendingBannerHtml = `
        <div class="callout warn dorm-pending-banner">
          <div class="dorm-pending-text">
            <strong>${esc(t('dormSkins.pendingBanner', stats.pendingCount, stats.pendingItems.join(' · ')))}</strong>
            <div class="dorm-pending-sub">${esc(isGameRunning ? t('dormSkins.pendingBannerLocked') : t('dormSkins.pendingBannerReady'))}</div>
          </div>
          <div class="dorm-pending-actions">
            <button id="dorm-apply-pending" class="primary"${isGameRunning ? ' disabled' : ''}>${esc(t('dormSkins.pending.applyNow', stats.pendingCount))}</button>
            <button id="dorm-discard-pending" class="ghost">${esc(t('dormSkins.pending.discard'))}</button>
          </div>
        </div>
      `;
    }

    let dlBannerHtml = '';
    if (dormSkinsState.downloadBanner) {
      const b = dormSkinsState.downloadBanner;
      const cls = b.kind === 'ok' ? 'ok' : b.kind === 'warn' ? 'warn' : 'info';
      dlBannerHtml = `
        <div class="callout ${cls}" style="flex-direction:column;align-items:stretch;gap:6px;">
          <span>${esc(b.text)}</span>
          ${typeof b.pct === 'number' ? `<div class="mod-progress"><span style="width:${b.pct}%"></span></div>` : ''}
        </div>
      `;
    }

    const rowsHtml = filtered.length
      ? filtered.map((item) => {
          const checked = dormSkinsState.selectedForDownload.has(item.id);
          const cacheEntry = dormSkinsState.cached[item.id];
          const actualId = dormSkinsState.deployedByNpc[item.npc] || null;
          const effectiveId = dormEffectiveSkinForNpc(item.npc);
          const isActual = actualId === item.id;
          const isEffective = effectiveId === item.id;
          const isPendingAdd = isEffective && !isActual;
          const isPendingRemove = isActual && !isEffective;
          const hasOtherEffective = Boolean(effectiveId && effectiveId !== item.id);

          const thumbHtml = item.thumbnailUrl
            ? `<img class="dorm-thumb-img" src="${esc(item.thumbnailUrl)}" alt="${esc(item.name)}">`
            : `<div class="dorm-thumb-box" title="${esc(item.tag)}"><span>${esc(item.npc)}</span><small>${esc(t('dormSkins.thumb.placeholder'))}</small></div>`;

          const cacheHtml = !cacheEntry
            ? '<span class="pill muted">' + esc(t('dormSkins.cache.none')) + '</span>'
            : cacheEntry.hasUpdate
              ? '<span class="pill warn">' + esc(t('dormSkins.cache.updatable', cacheEntry.localVersion, item.remoteVersion)) + '</span>'
              : '<span class="pill ok">' + esc(t('dormSkins.cache.ready', cacheEntry.localVersion)) + '</span>';

          const stateBadges = [];
          if (isActual && !isPendingRemove) {
            stateBadges.push('<span class="pill ok">' + esc(t('dormSkins.state.inGame')) + '</span>');
          }
          if (isPendingAdd) {
            stateBadges.push('<span class="pill warn">' + esc(t('dormSkins.state.pendingAdd')) + '</span>');
          }
          if (isPendingRemove) {
            stateBadges.push('<span class="pill warn">' + esc(t('dormSkins.state.pendingRemove')) + '</span>');
          }

          let deployBtn = '';
          if (isEffective) {
            const label = isPendingAdd ? t('dormSkins.deploy.pendingActive') : t('dormSkins.deploy.active');
            deployBtn = `<button class="${isPendingAdd ? 'secondary' : 'primary'} dorm-btn-deployed" data-dorm-deploy="${esc(item.id)}" data-action="remove">${isPendingAdd ? '⏳' : '✓'} ${esc(label)}</button>`;
          } else if (!cacheEntry) {
            deployBtn = `<button class="secondary" disabled title="${esc(t('dormSkins.deploy.needCache'))}">${esc(t('dormSkins.deploy.needCache'))}</button>`;
          } else {
            const label = isGameRunning
              ? (hasOtherEffective ? t('dormSkins.deploy.stageReplace') : t('dormSkins.deploy.stageSet'))
              : (hasOtherEffective ? t('dormSkins.deploy.replace') : t('dormSkins.deploy.set'));
            deployBtn = `<button class="secondary" data-dorm-deploy="${esc(item.id)}" data-action="set">${esc(label)}</button>`;
          }

          let updateBtn = '';
          if (cacheEntry && cacheEntry.hasUpdate) {
            updateBtn = `<button class="primary" data-dorm-update-one="${esc(item.id)}">${esc(t('dormSkins.action.updateOne'))}</button>`;
          } else if (cacheEntry) {
            updateBtn = `<button class="ghost" data-dorm-check-one="${esc(item.id)}">${esc(t('dormSkins.action.checkOne'))}</button>`;
          } else {
            updateBtn = `<span class="muted">—</span>`;
          }

          const rowCls = isPendingAdd || isPendingRemove
            ? 'dorm-row pending'
            : (isActual ? 'dorm-row deployed' : 'dorm-row');

          return `
            <tr class="${rowCls}">
              <td class="dorm-col-check">
                <input type="checkbox" data-dorm-select="${esc(item.id)}"${checked ? ' checked' : ''}>
              </td>
              <td class="dorm-col-thumb">${thumbHtml}</td>
              <td>
                <div class="dorm-npc-cell">
                  <strong>${esc(dormNpcDisplay(item.npc))}</strong>
                  ${stateBadges.join('')}
                </div>
              </td>
              <td>
                <div class="dorm-skin-name">${esc(item.name)} <span class="muted mono">(${esc(item.sizeMB.toFixed(1))} MB)</span></div>
                <div class="dorm-skin-pak mono">${esc(item.pak)}</div>
              </td>
              <td>${cacheHtml}</td>
              <td>${deployBtn}</td>
              <td>${updateBtn}</td>
            </tr>
          `;
        }).join('')
      : `<tr><td colspan="7" class="note" style="text-align:center;padding:24px;">${esc(t('dormSkins.emptyList'))}</td></tr>`;

    view.innerHTML = `
      <section class="dorm-skins-page">
        <div class="dorm-head">
          <div class="dorm-head-left">
            <a class="link" href="#/mods">← ${esc(t('dormSkins.back'))}</a>
            <div class="dorm-title-row">
              <h2>${esc(t('dormSkins.title'))}</h2>
              <span class="pill ok">${esc(t('dormSkins.hdBadge'))}</span>
              <span class="pill">${esc(t('dormSkins.slot.badge'))}</span>
            </div>
          </div>
          <label class="dorm-sim-toggle">
            <input type="checkbox" id="dorm-sim-running"${dormSkinsState.simulateGameRunning ? ' checked' : ''}>
            <span>${esc(t('dormSkins.simRunningLabel'))}</span>
          </label>
        </div>

        <div class="callout info">
          <span>${esc(t('dormSkins.placeholderBanner'))}</span>
        </div>

        ${isGameRunning ? `<div class="callout warn"><span>${esc(t('dormSkins.gameRunningWarn'))}</span></div>` : ''}
        ${pendingBannerHtml}

        <div class="cards">
          <div class="card">
            <div class="card-label">${esc(t('dormSkins.card.deployed'))}</div>
            <div class="card-value">${esc(stats.deployedCount)} / ${esc(stats.totalNpcs)}</div>
          </div>
          <div class="card">
            <div class="card-label">${esc(t('dormSkins.card.cached'))}</div>
            <div class="card-value">${esc(stats.cachedCount)} / ${esc(stats.totalSkins)}</div>
          </div>
          <div class="card">
            <div class="card-label">${esc(t('dormSkins.card.updates'))}</div>
            <div class="card-value">${esc(stats.updateCount)}</div>
          </div>
          <div class="card">
            <div class="card-label">${esc(t('dormSkins.card.basePack'))}</div>
            <div class="card-value small dorm-base-val">
              <span>${esc(baseText)}</span>
              ${base.hasUpdate ? `<button class="secondary dorm-mini-btn" id="dorm-update-base">${esc(t('dormSkins.base.updateBtn'))}</button>` : ''}
            </div>
          </div>
        </div>

        <table class="kv">
          <tr><th>${esc(t('dormSkins.manifestSource'))}</th><td class="mono">dubstream3/MikuSB-Resource (Release) / dorm-skins-manifest.json</td></tr>
          <tr><th>${esc(t('dormSkins.cacheDir'))}</th><td class="mono">mod\\dorm-skins\\</td></tr>
          <tr><th>${esc(t('dormSkins.gameDir'))}</th><td class="mono">${esc(snap.game_mods_dir || 'Game\\Content\\Paks\\mods')}</td></tr>
        </table>

        <div class="dorm-form-bar">
          <div class="dorm-form-actions">
            <button id="dorm-batch-download" class="primary"${dormSkinsState.downloading ? ' disabled' : ''}>
              ${esc(dormSkinsState.downloading
                ? t('dormSkins.toolbar.downloading', '…', dormSkinsState.selectedForDownload.size)
                : t('dormSkins.toolbar.downloadSelected', dormSkinsState.selectedForDownload.size))}
            </button>
            <button id="dorm-check-all" class="secondary">${esc(t('dormSkins.toolbar.checkAll'))}</button>
            <button id="dorm-select-visible" class="ghost">${esc(t('dormSkins.toolbar.selectVisible'))}</button>
            <button id="dorm-clear-select" class="ghost">${esc(t('dormSkins.toolbar.clearSelect'))}</button>
          </div>
          <div class="dorm-form-filters">
            <select id="dorm-filter-npc">${npcOptions}</select>
            <select id="dorm-filter-status">
              <option value="all"${dormSkinsState.filterStatus === 'all' ? ' selected' : ''}>${esc(t('dormSkins.filter.statusAll'))}</option>
              <option value="selected"${dormSkinsState.filterStatus === 'selected' ? ' selected' : ''}>${esc(t('dormSkins.filter.statusSelected'))}</option>
              <option value="cached"${dormSkinsState.filterStatus === 'cached' ? ' selected' : ''}>${esc(t('dormSkins.filter.statusCached'))}</option>
              <option value="deployed"${dormSkinsState.filterStatus === 'deployed' ? ' selected' : ''}>${esc(t('dormSkins.filter.statusDeployed'))}</option>
              <option value="pending"${dormSkinsState.filterStatus === 'pending' ? ' selected' : ''}>${esc(t('dormSkins.filter.statusPending'))}</option>
              <option value="updatable"${dormSkinsState.filterStatus === 'updatable' ? ' selected' : ''}>${esc(t('dormSkins.filter.statusUpdatable'))}</option>
            </select>
            <input id="dorm-search" type="search" value="${esc(dormSkinsState.search)}" placeholder="${esc(t('dormSkins.filter.search'))}">
          </div>
        </div>

        ${dlBannerHtml}

        <div class="dorm-table-wrap">
          <table class="dorm-table">
            <thead>
              <tr>
                <th class="dorm-col-check">${esc(t('dormSkins.th.select'))}</th>
                <th class="dorm-col-thumb">${esc(t('dormSkins.th.thumb'))}</th>
                <th>${esc(t('dormSkins.th.npc'))}</th>
                <th>${esc(t('dormSkins.th.skin'))}</th>
                <th>${esc(t('dormSkins.th.cache'))}</th>
                <th>${esc(t('dormSkins.th.deploy'))}</th>
                <th>${esc(t('dormSkins.th.update'))}</th>
              </tr>
            </thead>
            <tbody>${rowsHtml}</tbody>
          </table>
        </div>

        <p class="note">${esc(t('dormSkins.footerNote'))}</p>
      </section>
    `;

    // Bind events
    document.getElementById('dorm-sim-running').onchange = (e) => {
      dormSkinsState.simulateGameRunning = e.target.checked;
      paint();
    };

    const applyPendingBtn = document.getElementById('dorm-apply-pending');
    if (applyPendingBtn) {
      applyPendingBtn.onclick = () => {
        if (isGameRunning) return;
        const count = dormPendingChangesSummary().length;
        for (const [npc, targetId] of Object.entries(dormSkinsState.pendingByNpc)) {
          if (targetId) dormSkinsState.deployedByNpc[npc] = targetId;
          else delete dormSkinsState.deployedByNpc[npc];
        }
        dormSkinsState.pendingByNpc = {};
        dormSkinsState.pendingCacheRefresh.clear();
        dormSkinsState.basePack.pendingSync = false;
        const baseChange = dormSyncBasePackState();
        const extra = baseChange === 'added'
          ? t('dormSkins.pending.baseAdded')
          : baseChange === 'removed'
            ? t('dormSkins.pending.baseRemoved')
            : '';
        toast(t('dormSkins.pending.applied', count, extra));
        paint();
      };
    }

    const discardPendingBtn = document.getElementById('dorm-discard-pending');
    if (discardPendingBtn) {
      discardPendingBtn.onclick = () => {
        dormSkinsState.pendingByNpc = {};
        dormSkinsState.pendingCacheRefresh.clear();
        dormSkinsState.basePack.pendingSync = false;
        toast(t('dormSkins.pending.discarded'));
        paint();
      };
    }

    const baseBtn = document.getElementById('dorm-update-base');
    if (baseBtn) {
      baseBtn.onclick = () => {
        dormSkinsState.basePack.cached = true;
        dormSkinsState.basePack.localVersion = dormSkinsState.basePack.remoteVersion;
        dormSkinsState.basePack.hasUpdate = false;
        if (isGameRunning && dormSkinsState.basePack.deployed) {
          dormSkinsState.basePack.pendingSync = true;
          toast(t('dormSkins.updateOne.gameLocked', 'ZDorm17Base', dormSkinsState.basePack.remoteVersion));
        } else {
          toast(t('dormSkins.updateOne.done', 'ZDorm17Base', dormSkinsState.basePack.remoteVersion, dormSkinsState.basePack.deployed ? t('dormSkins.updateOne.syncedGame') : ''));
        }
        paint();
      };
    }

    document.getElementById('dorm-filter-npc').onchange = (e) => {
      dormSkinsState.filterNpc = e.target.value;
      paint();
    };
    document.getElementById('dorm-filter-status').onchange = (e) => {
      dormSkinsState.filterStatus = e.target.value;
      paint();
    };
    document.getElementById('dorm-search').oninput = (e) => {
      dormSkinsState.search = e.target.value;
      paint();
      const input = document.getElementById('dorm-search');
      if (input) {
        input.focus();
        input.setSelectionRange(input.value.length, input.value.length);
      }
    };

    document.getElementById('dorm-select-visible').onclick = () => {
      filtered.forEach((item) => dormSkinsState.selectedForDownload.add(item.id));
      paint();
    };
    document.getElementById('dorm-clear-select').onclick = () => {
      dormSkinsState.selectedForDownload.clear();
      paint();
    };

    document.getElementById('dorm-batch-download').onclick = async () => {
      const ids = Array.from(dormSkinsState.selectedForDownload);
      if (!ids.length) {
        toast(t('dormSkins.download.empty'), true);
        return;
      }
      dormSkinsState.downloading = true;
      let downloaded = 0;
      let skipped = 0;
      const total = ids.length;
      for (let i = 0; i < ids.length; i++) {
        const id = ids[i];
        const skin = DORM_SKIN_CATALOG.find((s) => s.id === id);
        if (!skin) continue;
        if (dormSkinsState.cached[id]) {
          skipped++;
        } else {
          dormSkinsState.downloadBanner = {
            kind: 'info',
            text: t('dormSkins.download.progress', skin.name, i + 1, total, skipped),
            pct: Math.round(((i + 1) / total) * 100)
          };
          paint();
          await new Promise((r) => setTimeout(r, 140));
          dormSkinsState.cached[id] = { localVersion: skin.remoteVersion, hasUpdate: false };
          downloaded++;
        }
      }
      dormSkinsState.downloading = false;
      dormSkinsState.downloadBanner = {
        kind: 'ok',
        text: downloaded === 0
          ? t('dormSkins.download.allSkipped', skipped)
          : t('dormSkins.download.done', downloaded, skipped)
      };
      toast(dormSkinsState.downloadBanner.text);
      paint();
    };

    document.getElementById('dorm-check-all').onclick = () => {
      let count = 0;
      Object.keys(dormSkinsState.cached).forEach((id) => {
        if (dormSkinsState.cached[id].hasUpdate) count++;
      });
      toast(t('dormSkins.checkAll.done', count));
      paint();
    };

    view.querySelectorAll('[data-dorm-select]').forEach((cb) => {
      cb.onchange = () => {
        const id = cb.dataset.dormSelect;
        if (cb.checked) dormSkinsState.selectedForDownload.add(id);
        else dormSkinsState.selectedForDownload.delete(id);
        paint();
      };
    });

    view.querySelectorAll('[data-dorm-deploy]').forEach((btn) => {
      btn.onclick = () => {
        const id = btn.dataset.dormDeploy;
        const action = btn.dataset.action;
        const skin = DORM_SKIN_CATALOG.find((s) => s.id === id);
        if (!skin) return;

        if (isGameRunning) {
          const actualId = dormSkinsState.deployedByNpc[skin.npc] || null;
          const desiredId = action === 'remove' ? null : skin.id;
          if (desiredId === actualId) {
            delete dormSkinsState.pendingByNpc[skin.npc];
          } else {
            dormSkinsState.pendingByNpc[skin.npc] = desiredId;
          }
          toast(action === 'remove'
            ? t('dormSkins.pending.queuedRemove', dormNpcDisplay(skin.npc))
            : t('dormSkins.pending.queuedSet', dormNpcDisplay(skin.npc), skin.name));
          paint();
          return;
        }

        if (action === 'remove') {
          delete dormSkinsState.deployedByNpc[skin.npc];
          delete dormSkinsState.pendingByNpc[skin.npc];
          const baseChange = dormSyncBasePackState();
          toast(t('dormSkins.deploy.removed', dormNpcDisplay(skin.npc), baseChange === 'removed' ? t('dormSkins.pending.baseRemoved') : ''));
        } else {
          dormSkinsState.deployedByNpc[skin.npc] = skin.id;
          delete dormSkinsState.pendingByNpc[skin.npc];
          const baseChange = dormSyncBasePackState();
          toast(t('dormSkins.deploy.ok', dormNpcDisplay(skin.npc), skin.name, baseChange === 'added' ? t('dormSkins.pending.baseAdded') : ''));
        }
        paint();
      };
    });

    view.querySelectorAll('[data-dorm-check-one]').forEach((btn) => {
      btn.onclick = () => {
        const id = btn.dataset.dormCheckOne;
        const skin = DORM_SKIN_CATALOG.find((s) => s.id === id);
        const entry = dormSkinsState.cached[id];
        if (!skin || !entry) return;
        if (entry.hasUpdate) {
          toast(t('dormSkins.checkOne.found', skin.name, entry.localVersion, skin.remoteVersion));
        } else {
          toast(t('dormSkins.checkOne.latest', skin.name, entry.localVersion));
        }
      };
    });

    view.querySelectorAll('[data-dorm-update-one]').forEach((btn) => {
      btn.onclick = () => {
        const id = btn.dataset.dormUpdateOne;
        const skin = DORM_SKIN_CATALOG.find((s) => s.id === id);
        const entry = dormSkinsState.cached[id];
        if (!skin || !entry) return;
        entry.localVersion = skin.remoteVersion;
        entry.hasUpdate = false;
        const isDeployed = dormSkinsState.deployedByNpc[skin.npc] === id;
        if (isDeployed && isGameRunning) {
          dormSkinsState.pendingCacheRefresh.add(id);
          toast(t('dormSkins.updateOne.gameLocked', skin.name, skin.remoteVersion));
        } else {
          toast(t('dormSkins.updateOne.done', skin.name, skin.remoteVersion, isDeployed ? t('dormSkins.updateOne.syncedGame') : ''));
        }
        paint();
      };
    });
  };

  paint();
}
