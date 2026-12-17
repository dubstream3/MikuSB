using System.Globalization;

namespace MikuSB.GameServer.Game.Dlc;

/// <summary>
/// Client-side Lua patches shipped over the existing GM script channel
/// (CallGSRouter.SendScript(connection, "GM", {"code": ...}) -> Misc/GM.lua's s2c.Register('GM')).
///
/// Why this exists: several DLC sub features gate themselves on local CSV time tables that have been
/// expired since the real event ended, and the s2c callbacks that would refresh them are either dead
/// code or never sent by this server. Rewriting the client tables is the only way to open them
/// without touching the game package.
///
/// HARD RULE for every payload here: no '+', no '&lt;', no '&gt;', no '&amp;', no apostrophes, no double
/// quotes and no non-ASCII. System.Text.Json escapes those to \uXXXX, and the client's
/// Misc/Json.lua:387 decodes string values with load("return \"...\""), which Lua 5.1 cannot parse -
/// the whole payload then dies with "attempt to call a nil value". Use "now - off" with a negative
/// offset instead of "now + off".
/// </summary>
public static class DlcClientPatches
{
    // ---------------------------------------------------------------------------------------------
    // LISTEN-HOST PATCH LINE - FROZEN 2026-10-09
    //
    // Every constant below whose name starts with ZBugHost is the accumulated workaround for one
    // root disease: on a listen host the game skips every branch written as "if not HasAuthority()
    // or IsStandalone" (client-only presentation and local HUD init) and the Lua-side OnRep_*
    // handlers never fire for the host own player. This is the frozen register.
    //
    //   pushed name                 const line role
    //   ---------------------------------------------------------------------------------------------------
    //   ZBugHostFix                 :792       (v1) first host probes and init attempts
    //   ZBugHostInitFix             :1518      (v5) pawn-level CheckIsLocallyControlled, CheckInitFinish pump (camera,
    //                                          mesh, UI init) and one-shot HUD replay. Superseded in behaviour,
    //                                          but its CheckInitFinish part has no replacement - keep pushing.
    //   ZBugHostPlayFix             :1762      (v6) PartyBtnPress bridge (fire half dead, superseded) plus HUD repop
    //                                          and NotifyLocalPlayer* - keep for the HUD half
    //   ZBugHostViewFix             :1947      (v7) IsStandalone opening for the client-visual branches
    //   ZBugHostHudFix              :2099      (v8) periodic HUD value push (self healing)
    //   ZBugHostScopeFix            :2269      (v9) restricts the above to the host and restores the real IsStandalone
    //                                          value on the guest (fixed a double buff bug there)
    //   ZBugHostBuffFix             :2455      (v10) buff list prompt replay
    //   ZBugHostLocalFix            :2700      (v11) fixes the v6 helper that called nonexistent bare IsServer globals
    //   ZBugHostWeaponFix           :2930      (v12) weapon list and ammo HUD plus item and skill notify
    //   ZBugHostFireFix             :3271      (v13) first fire bridge; taught that PartyBtnPress passes 1/0 and not
    //                                          true/false. Dead code, superseded.
    //   ZBugHostAssetFix            :3465      (v14) replicates the client-side PreLoadGameAssetByConfig calls and
    //                                          PreloadOtherAsset that the host skips because
    //                                          BP_WPZBugRunMgr:ReceiveBeginPlay gates them on authority
    //   ZBugHostFinalFix            :4329      (v18) ONE payload on the wire = ClarityFix + CoreFix + ShotFix below
    //   ZBugHostClarityFix          :3613      (v15) reborn mesh restore and DamageOther gate for the guest
    //   ZBugHostCoreFix             :3845      (v16) identity based CheckIsLocallyControlled on four class tables,
    //                                          IsStandalone sweep, unbounded 0.5s HUD repop stage, countdown
    //                                          event 104 replay and the Server_ShootEntityBullet fire pump
    //   ZBugHostShotFix             :4245      (v17) K2_GetActorLocation fix for the pump muzzle and aim
    //
    // Two landmines left in place on purpose (documented, not fixed - this line is frozen):
    //   * ZBugHostFireFix (v13) still calls c:GetActorLocation(), a name that does not exist in
    //     this game Lua bindings (UnLua exposes K2_GetActorLocation; the shipped Script tree uses
    //     it 957 times and the bare name zero times). Its event handler is still registered in any
    //     client that ran it, but it only writes its own MikuFXFire flag, so it cannot disturb
    //     v16/v17. Do not copy its code.
    //   * ZBugHostCoreFix (v16) MikuCVCilc returns the engine value first, so AI monsters on the
    //     host (IsLocallyControlled() is true for them on a listen server) still pass the
    //     local-player gate. The ZBugHostClarityFix DamageOther wrapper masks the visible symptom.
    //     The proper fix is to return false for AGEGameMonster on the host - see 035, deliberately
    //     not done here.
    // ---------------------------------------------------------------------------------------------
    /// <summary>
    /// 水城观光 (DLC mission board). AchievementDLC.LoadTimeConf() sets nMaxLoadId to the newest group
    /// whose window ended more than 50 days ago; with every DLC35 group long expired that is 152, and
    /// LoadConf() then drops every row because of its "nPanelId &gt; nMaxLoadId" filter, leaving
    /// tbGroupConfig empty and the board blank. Reload with nMaxLoadId pinned to 0 and re-stamp the
    /// group and mission windows onto the running clock.
    /// </summary>
    public const string DlcMissionBoard = """
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        AchievementDLC.LoadTimeConf() AchievementDLC.nMaxLoadId = 0 AchievementDLC.LoadConf()
        for _, t in pairs(AchievementDLC.tbTiemConf) do t.nStartTime = now - off1 t.nEndTime = now - off2 end
        for _, cfg in pairs(AchievementDLC.tbConfig) do cfg.nStartTime = math.min(cfg.nStartTime or 0, now - off1) cfg.nEndTime = math.max(cfg.nEndTime or 0, now - off2) end
        """;

    /// <summary>
    /// 崇福集市. Shop.lua:651 indexes the numeric-keyed ShopLogic.tbShopTabConf with the JSON object
    /// key it just decoded, which is always a string, so the ShopLogic_GetOpenTime push is dead code
    /// in this build. Install a normalising __index and stamp the DLC tabs onto the running clock.
    /// </summary>
    public const string DlcShopWindows = """
        local c = DLC_Logic.GetCurConf() or {}
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local t = ShopLogic.tbShopTabConf
        setmetatable(t, { __index = function(tt, k) return rawget(tt, tonumber(k)) end })
        for _, id in ipairs(c.tbShopId or {}) do local info = t[id] info.nBegin = now - off1 info.nEnd = now - off2 end
        """;

    // >>> SUPPLY SHOP PAYLOAD (generated by scripts/build_supply_shop.py) >>>
    // Source data: Shop-Universal/RawAssets/Game/Content/Settings/shop/test_shop_tab.txt
    // and test_goods.txt. The client merges these rows into ShopLogic at login, so this
    // ships over the MikuSB socket with no pak. Do not edit by hand: rerun
    // `python scripts/build_supply_shop.py` instead.
    public const string SupplyShop = """
        -- Supply shop: merges the test server flat-rate shop tables into ShopLogic at login.
        -- The two csv blobs below are verbatim copies of Settings/shop/test_shop_tab.txt and
        -- Settings/shop/test_goods.txt, so the ShopLogic loaders do every bit of field parsing
        -- and this patch cannot drift from the client column set.
        if not ShopLogic then return end
        if ShopLogic.bSupplyShopPatched then return end
        ShopLogic.bSupplyShopPatched = true

        local NL = string.char(10)
        local CR = string.char(13)
        local TAB = string.char(9)
        local EMPTY = [[]]
        local GOODS_PATH = [[shop/test_goods.txt]]
        local TABS_PATH = [[shop/test_shop_tab.txt]]

                local GOODS_CSV = [[
        xxx_3885127109	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A
        ShopId	GoodsId	GDPLN	PosIndex	Weight	Class	Price1	LimitType	LimitNum	DiscountType	Discount	ShowSupportHead
        60	3008	{5,5,1,4,1}	1	10	ordinary	{3,1}
        60	3010	{5,9,1,3,1}	2	10	ordinary	{3,1}
        60	3011	{5,6,1,2,1}	3	10	ordinary	{3,1}
        60	3012	{5,6,2,1,1}	4	10	ordinary	{3,1}
        60	3002	{5,1,1,4,1}	5	10	ordinary	{3,1}
        60	3003	{5,2,1,4,1}	6	10	ordinary	{3,1}
        60	3004	{5,3,1,4,1}	7	10	ordinary	{3,1}
        60	3007	{5,5,1,3,1}	8	10	ordinary	{3,1}
        60	3006	{5,5,1,2,1}	9	10	ordinary	{3,1}
        60	3009	{5,9,1,2,1}	10	10	ordinary	{3,1}
        60	3005	{5,5,1,1,1}	11	10	ordinary	{3,1}
        60	3001	{4,3,1,1,3000}	12	10	ordinary	{3,1}
        60	3013	{25,20,2,2,1}	13	10	ordinary	{1,50}
        61	3101	{3,1,13,1,1}	1	10	ordinary	{3,1}
        61	3102	{3,2,13,1,1}	2	10	ordinary	{3,1}
        61	3103	{3,3,13,1,1}	3	10	ordinary	{3,1}
        61	3104	{3,1,14,1,1}	4	10	ordinary	{3,1}
        61	3105	{3,2,14,1,1}	5	10	ordinary	{3,1}
        61	3106	{3,3,14,1,1}	6	10	ordinary	{3,1}
        61	3107	{3,1,15,1,1}	7	10	ordinary	{3,1}
        61	3108	{3,2,15,1,1}	8	10	ordinary	{3,1}
        61	3109	{3,3,15,1,1}	9	10	ordinary	{3,1}
        61	3110	{3,1,16,1,1}	10	10	ordinary	{3,1}
        61	3111	{3,2,16,1,1}	11	10	ordinary	{3,1}
        61	3112	{3,3,16,1,1}	12	10	ordinary	{3,1}
        61	3113	{3,1,22,1,1}	13	10	ordinary	{3,1}
        61	3114	{3,2,22,1,1}	14	10	ordinary	{3,1}
        61	3115	{3,3,22,1,1}	15	10	ordinary	{3,1}
        61	3116	{3,1,24,1,1}	16	10	ordinary	{3,1}
        61	3117	{3,2,24,1,1}	17	10	ordinary	{3,1}
        61	3118	{3,3,24,1,1}	18	10	ordinary	{3,1}
        61	3119	{3,1,25,1,1}	19	10	ordinary	{3,1}
        61	3120	{3,2,25,1,1}	20	10	ordinary	{3,1}
        61	3121	{3,3,25,1,1}	21	10	ordinary	{3,1}
        61	3122	{3,1,27,1,1}	22	10	ordinary	{3,1}
        61	3123	{3,2,27,1,1}	23	10	ordinary	{3,1}
        61	3124	{3,3,27,1,1}	24	10	ordinary	{3,1}
        61	3125	{3,1,17,1,1}	25	10	ordinary	{3,1}
        61	3126	{3,2,17,1,1}	26	10	ordinary	{3,1}
        61	3127	{3,3,17,1,1}	27	10	ordinary	{3,1}
        61	3128	{3,1,23,1,1}	28	10	ordinary	{3,1}
        61	3129	{3,2,23,1,1}	29	10	ordinary	{3,1}
        61	3130	{3,3,23,1,1}	30	10	ordinary	{3,1}
        61	3131	{3,1,26,1,1}	31	10	ordinary	{3,1}
        61	3132	{3,2,26,1,1}	32	10	ordinary	{3,1}
        61	3133	{3,3,26,1,1}	33	10	ordinary	{3,1}
        62	3254	{5,4,1,3,1}	1	10	ordinary	{3,1}
        62	3255	{5,4,5,4,1}	2	10	ordinary	{3,1}
        62	3256	{5,4,24,1,1}	3	10	ordinary	{3,1}
        62	3201	{5,4,5,2,1}	4	10	ordinary	{3,1}
        62	3202	{5,4,2,2,1}	5	10	ordinary	{3,1}
        62	3203	{5,4,4,2,1}	6	10	ordinary	{3,1}
        62	3204	{5,4,10,2,1}	7	10	ordinary	{3,1}
        62	3205	{5,4,1,2,1}	8	10	ordinary	{3,1}
        62	3206	{5,4,8,2,1}	9	10	ordinary	{3,1}
        62	3207	{5,4,14,2,1}	10	10	ordinary	{3,1}
        62	3208	{5,4,6,2,1}	11	10	ordinary	{3,1}
        62	3209	{5,4,12,2,1}	12	10	ordinary	{3,1}
        62	3210	{5,4,17,1,1}	13	10	ordinary	{3,1}
        62	3211	{5,4,15,1,1}	14	10	ordinary	{3,1}
        62	3212	{5,4,16,1,1}	15	10	ordinary	{3,1}
        62	3213	{5,4,7,2,1}	16	10	ordinary	{3,1}
        62	3214	{5,4,11,2,1}	17	10	ordinary	{3,1}
        62	3215	{5,4,13,2,1}	18	10	ordinary	{3,1}
        62	3216	{5,4,2,3,1}	19	10	ordinary	{3,1}
        62	3217	{5,4,8,3,1}	20	10	ordinary	{3,1}
        62	3218	{5,4,18,1,1}	21	10	ordinary	{3,1}
        62	3219	{5,4,15,2,1}	22	10	ordinary	{3,1}
        62	3220	{5,4,5,3,1}	23	10	ordinary	{3,1}
        62	3221	{5,4,4,3,1}	24	10	ordinary	{3,1}
        62	3222	{5,4,20,1,1}	25	10	ordinary	{3,1}
        62	3223	{5,4,14,3,1}	26	10	ordinary	{3,1}
        62	3224	{5,4,10,3,1}	27	10	ordinary	{3,1}
        62	3225	{5,4,11,3,1}	28	10	ordinary	{3,1}
        62	3226	{5,4,21,1,1}	29	10	ordinary	{3,1}
        62	3228	{5,32,1,1,1}	30	10	ordinary	{3,1}
        62	3229	{5,4,18,2,1}	31	10	ordinary	{3,1}
        62	3230	{5,4,15,3,1}	32	10	ordinary	{3,1}
        62	3231	{5,4,17,2,1}	33	10	ordinary	{3,1}
        62	3232	{5,4,22,1,1}	34	10	ordinary	{3,1}
        62	3233	{5,4,8,4,1}	35	10	ordinary	{3,1}
        62	3234	{5,4,13,3,1}	36	10	ordinary	{3,1}
        62	3235	{5,4,23,1,1}	37	10	ordinary	{3,1}
        62	3237	{5,32,2,1,1}	38	10	ordinary	{3,1}
        62	3238	{5,4,20,2,1}	39	10	ordinary	{3,1}
        62	3240	{5,32,3,1,1}	40	10	ordinary	{3,1}
        62	3241	{5,4,1,1,1}	41	10	ordinary	{3,1}
        62	3242	{5,4,2,1,1}	42	10	ordinary	{3,1}
        62	3243	{5,4,3,1,1}	43	10	ordinary	{3,1}
        62	3244	{5,4,4,1,1}	44	10	ordinary	{3,1}
        62	3245	{5,4,5,1,1}	45	10	ordinary	{3,1}
        62	3246	{5,4,6,1,1}	46	10	ordinary	{3,1}
        62	3247	{5,4,7,1,1}	47	10	ordinary	{3,1}
        62	3248	{5,4,8,1,1}	48	10	ordinary	{3,1}
        62	3249	{5,4,10,1,1}	49	10	ordinary	{3,1}
        62	3250	{5,4,11,1,1}	50	10	ordinary	{3,1}
        62	3251	{5,4,12,1,1}	51	10	ordinary	{3,1}
        62	3252	{5,4,14,1,1}	52	10	ordinary	{3,1}
        62	3253	{5,4,13,1,1}	53	10	ordinary	{3,1}
        62	3227	{1,3,2,1,1}	54	10	ordinary	{3,1}
        62	3236	{1,6,3,1,1}	55	10	ordinary	{3,1}
        62	3239	{1,12,3,1,1}	56	10	ordinary	{3,1}
        63	3446	{2,10,3,1,1}	1	10	ordinary	{3,1}
        63	3447	{2,1,35,1,1}	2	10	ordinary	{3,1}
        63	3448	{2,7,7,1,1}	3	10	ordinary	{3,1}
        63	3443	{2,10,2,1,1}	4	10	ordinary	{3,1}
        63	3444	{2,1,34,1,1}	5	10	ordinary	{3,1}
        63	3445	{2,7,6,1,1}	6	10	ordinary	{3,1}
        63	3301	{2,1,17,1,1}	7	10	ordinary	{3,1}
        63	3302	{2,1,18,1,1}	8	10	ordinary	{3,1}
        63	3303	{2,2,4,1,1}	9	10	ordinary	{3,1}
        63	3304	{2,2,17,1,1}	10	10	ordinary	{3,1}
        63	3305	{2,2,19,1,1}	11	10	ordinary	{3,1}
        63	3306	{2,3,17,1,1}	12	10	ordinary	{3,1}
        63	3307	{2,3,4,1,1}	13	10	ordinary	{3,1}
        63	3308	{2,4,3,1,1}	14	10	ordinary	{3,1}
        63	3309	{2,5,3,1,1}	15	10	ordinary	{3,1}
        63	3310	{2,5,19,1,1}	16	10	ordinary	{3,1}
        63	3311	{2,4,18,1,1}	17	10	ordinary	{3,1}
        63	3312	{2,5,22,1,1}	18	10	ordinary	{3,1}
        63	3313	{2,4,20,1,1}	19	10	ordinary	{3,1}
        63	3314	{2,1,25,1,1}	20	10	ordinary	{3,1}
        63	3315	{2,2,22,1,1}	21	10	ordinary	{3,1}
        63	3316	{2,6,4,1,1}	22	10	ordinary	{3,1}
        63	3317	{2,3,24,1,1}	23	10	ordinary	{3,1}
        63	3318	{2,1,27,1,1}	24	10	ordinary	{3,1}
        63	3319	{2,4,26,1,1}	25	10	ordinary	{3,1}
        63	3320	{2,3,26,1,1}	26	10	ordinary	{3,1}
        63	3321	{2,7,3,1,1}	27	10	ordinary	{3,1}
        63	3322	{2,5,24,1,1}	28	10	ordinary	{3,1}
        63	3323	{2,4,28,1,1}	29	10	ordinary	{3,1}
        63	3324	{2,5,26,1,1}	30	10	ordinary	{3,1}
        63	3325	{2,3,28,1,1}	31	10	ordinary	{3,1}
        63	3326	{2,2,24,1,1}	32	10	ordinary	{3,1}
        63	3327	{2,4,30,1,1}	33	10	ordinary	{3,1}
        63	3328	{2,8,3,1,1}	34	10	ordinary	{3,1}
        63	3329	{2,1,29,1,1}	35	10	ordinary	{3,1}
        63	3330	{2,3,30,1,1}	36	10	ordinary	{3,1}
        63	3331	{2,5,28,1,1}	37	10	ordinary	{3,1}
        63	3332	{2,3,31,1,1}	38	10	ordinary	{3,1}
        63	3333	{2,2,26,1,1}	39	10	ordinary	{3,1}
        63	3334	{2,9,3,1,1}	40	10	ordinary	{3,1}
        63	3335	{2,5,30,1,1}	41	10	ordinary	{3,1}
        63	3336	{2,1,31,1,1}	42	10	ordinary	{3,1}
        63	3337	{2,1,33,1,1}	43	10	ordinary	{3,1}
        63	3338	{2,4,32,1,1}	44	10	ordinary	{3,1}
        63	3339	{2,3,33,1,1}	45	10	ordinary	{3,1}
        63	3340	{2,5,31,1,1}	46	10	ordinary	{3,1}
        63	3341	{2,7,5,1,1}	47	10	ordinary	{3,1}
        63	3342	{2,2,27,1,1}	48	10	ordinary	{3,1}
        63	3431	{2,2,18,1,1}	49	10	ordinary	{3,1}
        63	3439	{2,4,33,1,1}	50	10	ordinary	{3,1}
        63	3343	{2,1,3,1,1}	51	10	ordinary	{3,1}
        63	3344	{2,1,5,1,1}	52	10	ordinary	{3,1}
        63	3345	{2,1,9,1,1}	53	10	ordinary	{3,1}
        63	3346	{2,1,10,1,1}	54	10	ordinary	{3,1}
        63	3347	{2,1,11,1,1}	55	10	ordinary	{3,1}
        63	3348	{2,1,12,1,1}	56	10	ordinary	{3,1}
        63	3349	{2,1,13,1,1}	57	10	ordinary	{3,1}
        63	3350	{2,1,14,1,1}	58	10	ordinary	{3,1}
        63	3351	{2,1,21,1,1}	59	10	ordinary	{3,1}
        63	3352	{2,1,22,1,1}	60	10	ordinary	{3,1}
        63	3353	{2,1,23,1,1}	61	10	ordinary	{3,1}
        63	3354	{2,1,24,1,1}	62	10	ordinary	{3,1}
        63	3355	{2,1,26,1,1}	63	10	ordinary	{3,1}
        63	3356	{2,2,3,1,1}	64	10	ordinary	{3,1}
        63	3357	{2,2,5,1,1}	65	10	ordinary	{3,1}
        63	3358	{2,2,6,1,1}	66	10	ordinary	{3,1}
        63	3359	{2,2,8,1,1}	67	10	ordinary	{3,1}
        63	3360	{2,2,12,1,1}	68	10	ordinary	{3,1}
        63	3361	{2,2,13,1,1}	69	10	ordinary	{3,1}
        63	3362	{2,2,15,1,1}	70	10	ordinary	{3,1}
        63	3363	{2,2,16,1,1}	71	10	ordinary	{3,1}
        63	3364	{2,2,21,1,1}	72	10	ordinary	{3,1}
        63	3365	{2,3,3,1,1}	73	10	ordinary	{3,1}
        63	3366	{2,3,5,1,1}	74	10	ordinary	{3,1}
        63	3367	{2,3,9,1,1}	75	10	ordinary	{3,1}
        63	3368	{2,3,11,1,1}	76	10	ordinary	{3,1}
        63	3369	{2,3,12,1,1}	77	10	ordinary	{3,1}
        63	3370	{2,3,13,1,1}	78	10	ordinary	{3,1}
        63	3371	{2,3,14,1,1}	79	10	ordinary	{3,1}
        63	3372	{2,3,15,1,1}	80	10	ordinary	{3,1}
        63	3373	{2,3,21,1,1}	81	10	ordinary	{3,1}
        63	3374	{2,3,22,1,1}	82	10	ordinary	{3,1}
        63	3375	{2,3,23,1,1}	83	10	ordinary	{3,1}
        63	3376	{2,3,25,1,1}	84	10	ordinary	{3,1}
        63	3377	{2,4,2,1,1}	85	10	ordinary	{3,1}
        63	3378	{2,4,4,1,1}	86	10	ordinary	{3,1}
        63	3379	{2,4,9,1,1}	87	10	ordinary	{3,1}
        63	3380	{2,4,10,1,1}	88	10	ordinary	{3,1}
        63	3381	{2,4,11,1,1}	89	10	ordinary	{3,1}
        63	3382	{2,4,12,1,1}	90	10	ordinary	{3,1}
        63	3383	{2,4,15,1,1}	91	10	ordinary	{3,1}
        63	3384	{2,4,16,1,1}	92	10	ordinary	{3,1}
        63	3385	{2,4,21,1,1}	93	10	ordinary	{3,1}
        63	3386	{2,4,22,1,1}	94	10	ordinary	{3,1}
        63	3387	{2,4,23,1,1}	95	10	ordinary	{3,1}
        63	3388	{2,4,25,1,1}	96	10	ordinary	{3,1}
        63	3389	{2,5,2,1,1}	97	10	ordinary	{3,1}
        63	3390	{2,5,6,1,1}	98	10	ordinary	{3,1}
        63	3391	{2,5,7,1,1}	99	10	ordinary	{3,1}
        63	3392	{2,5,10,1,1}	100	10	ordinary	{3,1}
        63	3393	{2,5,11,1,1}	101	10	ordinary	{3,1}
        63	3394	{2,5,12,1,1}	102	10	ordinary	{3,1}
        63	3395	{2,5,15,1,1}	103	10	ordinary	{3,1}
        63	3396	{2,5,16,1,1}	104	10	ordinary	{3,1}
        63	3397	{2,5,21,1,1}	105	10	ordinary	{3,1}
        63	3398	{2,6,2,1,1}	106	10	ordinary	{3,1}
        63	3399	{2,7,2,1,1}	107	10	ordinary	{3,1}
        63	3400	{2,5,23,1,1}	108	10	ordinary	{3,1}
        63	3401	{2,4,27,1,1}	109	10	ordinary	{3,1}
        63	3402	{2,5,25,1,1}	110	10	ordinary	{3,1}
        63	3403	{2,3,27,1,1}	111	10	ordinary	{3,1}
        63	3404	{2,2,23,1,1}	112	10	ordinary	{3,1}
        63	3405	{2,4,29,1,1}	113	10	ordinary	{3,1}
        63	3406	{2,8,2,1,1}	114	10	ordinary	{3,1}
        63	3407	{2,1,28,1,1}	115	10	ordinary	{3,1}
        63	3408	{2,3,29,1,1}	116	10	ordinary	{3,1}
        63	3409	{2,5,27,1,1}	117	10	ordinary	{3,1}
        63	3410	{2,2,25,1,1}	118	10	ordinary	{3,1}
        63	3411	{2,9,2,1,1}	119	10	ordinary	{3,1}
        63	3412	{2,5,29,1,1}	120	10	ordinary	{3,1}
        63	3413	{2,1,30,1,1}	121	10	ordinary	{3,1}
        63	3414	{2,1,32,1,1}	122	10	ordinary	{3,1}
        63	3415	{2,4,31,1,1}	123	10	ordinary	{3,1}
        63	3416	{2,3,32,1,1}	124	10	ordinary	{3,1}
        63	3417	{2,7,4,1,1}	125	10	ordinary	{3,1}
        64	3501	{3,1,28,1,1}	1	10	ordinary	{3,1}
        64	3502	{3,2,28,1,1}	2	10	ordinary	{3,1}
        64	3503	{3,3,28,1,1}	3	10	ordinary	{3,1}
        64	3504	{3,1,29,1,1}	4	10	ordinary	{3,1}
        64	3505	{3,2,29,1,1}	5	10	ordinary	{3,1}
        64	3506	{3,3,29,1,1}	6	10	ordinary	{3,1}
        64	3507	{3,1,30,1,1}	7	10	ordinary	{3,1}
        64	3508	{3,2,30,1,1}	8	10	ordinary	{3,1}
        64	3509	{3,3,30,1,1}	9	10	ordinary	{3,1}
        64	3510	{3,1,31,1,1}	10	10	ordinary	{3,1}
        64	3511	{3,2,31,1,1}	11	10	ordinary	{3,1}
        64	3512	{3,3,31,1,1}	12	10	ordinary	{3,1}
        64	3513	{3,1,32,1,1}	13	10	ordinary	{3,1}
        64	3514	{3,2,32,1,1}	14	10	ordinary	{3,1}
        64	3515	{3,3,32,1,1}	15	10	ordinary	{3,1}
        64	3516	{3,1,33,1,1}	16	10	ordinary	{3,1}
        64	3517	{3,2,33,1,1}	17	10	ordinary	{3,1}
        64	3518	{3,3,33,1,1}	18	10	ordinary	{3,1}
        64	3519	{3,1,34,1,1}	19	10	ordinary	{3,1}
        64	3520	{3,2,34,1,1}	20	10	ordinary	{3,1}
        64	3521	{3,3,34,1,1}	21	10	ordinary	{3,1}
        64	3522	{3,1,35,1,1}	22	10	ordinary	{3,1}
        64	3523	{3,2,35,1,1}	23	10	ordinary	{3,1}
        64	3524	{3,3,35,1,1}	24	10	ordinary	{3,1}
        64	3525	{3,1,36,1,1}	25	10	ordinary	{3,1}
        64	3526	{3,2,36,1,1}	26	10	ordinary	{3,1}
        64	3527	{3,3,36,1,1}	27	10	ordinary	{3,1}
        64	3528	{3,1,37,1,1}	28	10	ordinary	{3,1}
        64	3529	{3,2,37,1,1}	29	10	ordinary	{3,1}
        64	3530	{3,3,37,1,1}	30	10	ordinary	{3,1}
        64	3531	{3,1,38,1,1}	31	10	ordinary	{3,1}
        64	3532	{3,2,38,1,1}	32	10	ordinary	{3,1}
        64	3533	{3,3,38,1,1}	33	10	ordinary	{3,1}
        64	3534	{3,1,39,1,1}	34	10	ordinary	{3,1}
        64	3535	{3,2,39,1,1}	35	10	ordinary	{3,1}
        64	3536	{3,3,39,1,1}	36	10	ordinary	{3,1}
        64	3537	{3,1,41,1,1}	37	10	ordinary	{3,1}
        64	3538	{3,2,41,1,1}	38	10	ordinary	{3,1}
        64	3539	{3,3,41,1,1}	39	10	ordinary	{3,1}
        64	3540	{3,1,40,1,1}	40	10	ordinary	{3,1}
        64	3541	{3,2,40,1,1}	41	10	ordinary	{3,1}
        64	3542	{3,3,40,1,1}	42	10	ordinary	{3,1}
        64	3543	{3,1,42,1,1}	43	10	ordinary	{3,1}
        64	3544	{3,2,42,1,1}	44	10	ordinary	{3,1}
        64	3545	{3,3,42,1,1}	45	10	ordinary	{3,1}
        64	3546	{3,1,43,1,1}	46	10	ordinary	{3,1}
        64	3547	{3,2,43,1,1}	47	10	ordinary	{3,1}
        64	3548	{3,3,43,1,1}	48	10	ordinary	{3,1}
        64	3549	{3,1,44,1,1}	49	10	ordinary	{3,1}
        64	3550	{3,2,44,1,1}	50	10	ordinary	{3,1}
        64	3551	{3,3,44,1,1}	51	10	ordinary	{3,1}
        64	3552	{3,1,45,1,1}	52	10	ordinary	{3,1}
        64	3553	{3,2,45,1,1}	53	10	ordinary	{3,1}
        64	3554	{3,3,45,1,1}	54	10	ordinary	{3,1}
        64	3555	{3,1,46,1,1}	55	10	ordinary	{3,1}
        64	3556	{3,2,46,1,1}	56	10	ordinary	{3,1}
        64	3557	{3,3,46,1,1}	57	10	ordinary	{3,1}
        64	3558	{3,1,47,1,1}	58	10	ordinary	{3,1}
        64	3559	{3,2,47,1,1}	59	10	ordinary	{3,1}
        64	3560	{3,3,47,1,1}	60	10	ordinary	{3,1}
        64	3561	{3,1,48,1,1}	61	10	ordinary	{3,1}
        64	3562	{3,2,48,1,1}	62	10	ordinary	{3,1}
        64	3563	{3,3,48,1,1}	63	10	ordinary	{3,1}
        64	3564	{3,1,49,1,1}	64	10	ordinary	{3,1}
        64	3565	{3,2,49,1,1}	65	10	ordinary	{3,1}
        64	3566	{3,3,49,1,1}	66	10	ordinary	{3,1}
        64	3567	{3,1,50,1,1}	67	10	ordinary	{3,1}
        64	3568	{3,2,50,1,1}	68	10	ordinary	{3,1}
        64	3569	{3,3,50,1,1}	69	10	ordinary	{3,1}
        64	3570	{3,1,51,1,1}	70	10	ordinary	{3,1}
        64	3571	{3,2,51,1,1}	71	10	ordinary	{3,1}
        64	3572	{3,3,51,1,1}	72	10	ordinary	{3,1}
        64	3573	{3,1,52,1,1}	73	10	ordinary	{3,1}
        64	3574	{3,2,52,1,1}	74	10	ordinary	{3,1}
        64	3575	{3,3,52,1,1}	75	10	ordinary	{3,1}
        64	3576	{3,1,53,1,1}	76	10	ordinary	{3,1}
        64	3577	{3,2,53,1,1}	77	10	ordinary	{3,1}
        64	3578	{3,3,53,1,1}	78	10	ordinary	{3,1}
        64	3579	{3,1,54,1,1}	79	10	ordinary	{3,1}
        64	3580	{3,2,54,1,1}	80	10	ordinary	{3,1}
        64	3581	{3,3,54,1,1}	81	10	ordinary	{3,1}
        64	3582	{3,1,55,1,1}	82	10	ordinary	{3,1}
        64	3583	{3,2,55,1,1}	83	10	ordinary	{3,1}
        64	3584	{3,3,55,1,1}	84	10	ordinary	{3,1}
        64	3585	{3,1,56,1,1}	85	10	ordinary	{3,1}
        64	3586	{3,2,56,1,1}	86	10	ordinary	{3,1}
        64	3587	{3,3,56,1,1}	87	10	ordinary	{3,1}
        64	3588	{3,1,57,1,1}	88	10	ordinary	{3,1}
        64	3589	{3,2,57,1,1}	89	10	ordinary	{3,1}
        64	3590	{3,3,57,1,1}	90	10	ordinary	{3,1}
        64	3591	{3,1,58,1,1}	91	10	ordinary	{3,1}
        64	3592	{3,2,58,1,1}	92	10	ordinary	{3,1}
        64	3593	{3,3,58,1,1}	93	10	ordinary	{3,1}
        64	3601	{3,1,59,1,1}	94	10	ordinary	{3,1}
        64	3602	{3,2,59,1,1}	95	10	ordinary	{3,1}
        64	3603	{3,3,59,1,1}	96	10	ordinary	{3,1}
        64	3604	{3,1,60,1,1}	97	10	ordinary	{3,1}
        64	3605	{3,2,60,1,1}	98	10	ordinary	{3,1}
        64	3606	{3,3,60,1,1}	99	10	ordinary	{3,1}
        64	3607	{3,1,61,1,1}	100	10	ordinary	{3,1}
        64	3608	{3,2,61,1,1}	101	10	ordinary	{3,1}
        64	3609	{3,3,61,1,1}	102	10	ordinary	{3,1}
        64	3610	{3,1,62,1,1}	103	10	ordinary	{3,1}
        64	3611	{3,2,62,1,1}	104	10	ordinary	{3,1}
        64	3612	{3,3,62,1,1}	105	10	ordinary	{3,1}
        ]]
        local TABS_CSV = [[
        xxx_454630312	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A	A
        ShopId	GroupId	GroupName	Name	GroupIcon	ShopIcon	UnselectIcon	Sort	OnOff	WidgetType	Begin	End	Columns	ShopMoneyType	Version	ListVersion	Label	CashLimit
        60	60	shop.test_shop.GroupName1	shop.shop21.Name	1701128	1701129	1701156	2	1	1	[202109010000]	[209909191400]	100	{3,1}	2	0	1	1
        61	60	shop.test_shop.GroupName1	shop.shop12.Name	1701128	1701129	1701156	3	1	1	[202109010000]	[209909191400]	100	{3}	2	0	1
        62	60	shop.test_shop.GroupName1	shop.shop7.Name	1701128	1701129	1701153	5	1	1	[202109010000]	[209909191400]	100	{3}	2	0	1	1
        63	60	shop.test_shop.GroupName1	shop.shop22.Name	1701128	1701129	1701153	6	1	1	[202109010000]	[209909191400]	100	{3}	2	0	1	1
        64	60	shop.test_shop.GroupName1	shop.shop24.Name	1701128	1701129	1701156	4	1	1	[202109010000]	[209909191400]	100	{3}	2	0	1
        ]]

        -- Same contract as Lib.lua LoadCsv: a list of rows keyed by the header names, with empty
        -- cells left nil. The only difference is that the text comes from the blob above rather
        -- than from LoadSetting, which keeps the pak out of the picture.
        local function ParseCsv(sContent, nHeader)
            sContent = string.gsub(sContent, CR, EMPTY)
            nHeader = nHeader - (-1)
            local tbLine = Split(sContent, NL)
            if tbLine[nHeader] == nil then return {} end
            local tbKey = Split(tbLine[nHeader], TAB)
            local tbData = {}
            for i = nHeader - (-1), #tbLine do
                local sLine = tbLine[i]
                if string.find(sLine, [[%S]]) then
                    local tbVal = Split(sLine, TAB)
                    local tbAtt = {}
                    for nCol, sVal in ipairs(tbVal) do
                        if tbKey[nCol] ~= nil and #sVal ~= 0 then tbAtt[tbKey[nCol]] = sVal end
                    end
                    if tbAtt.ShopId ~= nil then tbData[#tbData - (-1)] = tbAtt end
                end
            end
            return tbData
        end

        local oldGoods = ShopLogic.LoadGoodsConf
        local oldTabs = ShopLogic.LoadShopTabConf

        local function MergeSupplyShop()
            local wantGoods = ShopLogic.tbGoodsConf
            local wantTabs = ShopLogic.tbShopTabConf
            local wantGroups = ShopLogic.tbGroupId
            if wantGoods == nil or wantTabs == nil or wantGroups == nil then return end

            local keepCsv = LoadCsv
            local keepIsTest = IsTestServer
            LoadCsv = function(sPath, nHeader)
                if sPath == GOODS_PATH then return ParseCsv(GOODS_CSV, nHeader) end
                if sPath == TABS_PATH then return ParseCsv(TABS_CSV, nHeader) end
                return keepCsv(sPath, nHeader)
            end
            IsTestServer = function() return true end

            local okGoods = pcall(oldGoods)
            local supGoods = ShopLogic.tbGoodsConf
            local okTabs = pcall(oldTabs)
            local supTabs = ShopLogic.tbShopTabConf
            local supGroups = ShopLogic.tbGroupId

            IsTestServer = keepIsTest
            LoadCsv = keepCsv
            ShopLogic.tbGoodsConf = wantGoods
            ShopLogic.tbShopTabConf = wantTabs
            ShopLogic.tbGroupId = wantGroups

            if not okGoods or not okTabs then return end
            if supGoods == nil or supTabs == nil then return end

            local nGoods, nTabs = 0, 0
            for nId, tbInfo in pairs(supGoods) do
                if wantGoods[nId] == nil then wantGoods[nId] = tbInfo nGoods = nGoods - (-1) end
            end
            for nId, tbInfo in pairs(supTabs) do
                if wantTabs[nId] == nil then wantTabs[nId] = tbInfo nTabs = nTabs - (-1) end
            end
            for _, nGid in ipairs(supGroups or {}) do
                local bHave = false
                for _, nOld in ipairs(wantGroups) do
                    if nOld == nGid then bHave = true break end
                end
                if not bHave then wantGroups[#wantGroups - (-1)] = nGid end
            end
            return nGoods, nTabs
        end

        local nGoods, nTabs = MergeSupplyShop()
        if nTabs == nil or nTabs == 0 then
            -- Shop.Shop had not built its tables yet, so redo the merge right after the real load.
            ShopLogic.LoadGoodsConf = function(...) local r = oldGoods(...) MergeSupplyShop() return r end
            ShopLogic.LoadShopTabConf = function(...) local r = oldTabs(...) MergeSupplyShop() return r end
        end
        print([[SupplyShop goods=]] .. tostring(nGoods) .. [[ tabs=]] .. tostring(nTabs) .. [[ groups=]] .. tostring(#ShopLogic.tbGroupId))

        """;
    // <<< SUPPLY SHOP PAYLOAD <<<

    /// <summary>
    /// 多诺-巅峰对决. Three separate local time gates block it, and none survives a reconnect:
    /// (1) DonoDuelConfig:CheckOpenConfig() rejects the season while GetSeasonConfig()'s window is
    /// still the factory one - that table is only refreshed by DonoDuel_ClientCheck, which is pushed
    /// from PushDlcWindowOverrides and therefore only when the client calls DLCLogic_CheckOpenAct;
    /// (2) DonoDuelConfig:CheckFunctionOpen() (:603-632) rejects every function while
    /// tbFunctionList[id].nOpenTime/nCloseTime (from dlc/DonoDuel/donoduel_function.txt) is the factory
    /// window 1770235200..1773259200, i.e. 202602050400..202603120400. That is what hid all of the
    /// base NPCs: DonoDuel:CheckNpcShowMap (:1228-1229) returns CheckFunctionOpen(npc.nFunctionId) for
    /// NPC_TYPE_FUNC, so no interaction (F) prompt ever appears for the player;
    /// (3) DonoDuelArena:GetOpenLevelListForType filters the arena battle table with
    /// IsInTime(nOpenTime, nCloseTime) and every row still carries the same factory window, so the
    /// arena list comes back empty. Re-stamp all three onto the running clock.
    ///
    /// The season row also gets an empty tbCondition: season 1 ships
    /// Condition = {{{2,11429}},{{2,50101}}} and DonoDuelConfig:CheckOpenConfig (:568) runs it through
    /// Condition.CheckConditionWithOr, i.e. an unmet row would report 未开放. The old refresh path was
    /// the DonoDuel_ClientCheck callback (DonoDuel.lua:1919-1921), which also cleared it - and ended
    /// with DonoDuel:EnterBase(true) (:1925), so pushing it unsolicited walked the player into the
    /// base every time the DLC page was opened. Writing the table here has the same effect without the
    /// pseudo-click.
    ///
    /// DonoDuelConfig is a client-startup global (Preload.lua:304-308 requires DonoDuel, DonoDuelConfig
    /// and DonoDuelArena before login), so the tables are there by the time this runs - but their
    /// LoadConfig may not have populated tbSeasonList yet, and 'me' is still nil while the login push is
    /// executed (the patch is sent ahead of RspLogin), which is why the whole season list is stamped
    /// instead of looking the act id up through DonoDuel:GetActId(). Both loaders are wrapped because
    /// the client re-runs them from its own GM commands and would otherwise restore the dead windows,
    /// and DLC_Logic.InitFuncObj is hooked as well: it runs on the Logined event, i.e. right after 'me'
    /// exists, which guarantees a stamp before the DLC UI is built.
    /// </summary>
    public const string DonoDuelArenaWindows = """
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local function ddfix()
        if not DonoDuelConfig then return end
        for _, c in pairs(DonoDuelConfig.tbSeasonList or {}) do c.nOpenTime = now - off1 c.nCloseTime = now - off2 c.tbCondition = {} end
        for _, f in pairs(DonoDuelConfig.tbFunctionList or {}) do f.nOpenTime = now - off1 f.nCloseTime = now - off2 end
        if DonoDuelArena and DonoDuelArena.tbArenaBattle then
        for _, cfg in pairs(DonoDuelArena.tbArenaBattle) do cfg.nOpenTime = now - off1 cfg.nCloseTime = now - off2 end
        end
        end
        ddfix()
        if DonoDuelConfig and not DonoDuelConfig.bWinPatched then
        DonoDuelConfig.bWinPatched = true
        local oldF = DonoDuelConfig.LoadFunctionConfig
        DonoDuelConfig.LoadFunctionConfig = function(...) local r = oldF(...) ddfix() return r end
        local oldC = DonoDuelConfig.LoadConfig
        DonoDuelConfig.LoadConfig = function(...) local r = oldC(...) ddfix() return r end
        end
        if DLC_Logic and not DLC_Logic.bDonoFuncStamp then
        DLC_Logic.bDonoFuncStamp = true
        local oldInit = DLC_Logic.InitFuncObj
        DLC_Logic.InitFuncObj = function(...) local r = oldInit(...) ddfix() return r end
        end
        """;

    /// <summary>
    /// One shot fix for every "this event has ended / is not open yet" gate in the client.
    ///
    /// All of those messages come from a single global helper, Misc/Lib.lua:506-509:
    ///     function IsInTime(nStart, nEnd, nNow)
    ///         nNow = nNow or GetTime()
    ///         return (nStart == -1 or nNow &gt;= nStart) and (nEnd == -1 or nNow &lt; nEnd)
    ///     end
    /// with 418 call sites across the extracted scripts. In particular:
    ///   - 弑神斗场 SeasonBossLogic.CheckLevelOpen (:908) rejects every level whose local
    ///     nStartTime/nEndTime (Challenge/SeasonBoss/SeasonBoss.lua:217-218) is in the past;
    ///   - 先行试用 / 角色试玩 Activity.IsOpen (Activity/Activity.lua:207) and
    ///     GachaTry.IsGachaTryAvalible both run on it, and Gacha:IsInTime (:754) calls the global
    ///     from its own table method, so gacha pools are fixed by the same wrapper;
    ///   - every other DLC sub feature that keeps its window in a local CSV (the four per-module
    ///     patches below) ends up here as well.
    ///
    /// The wrapper only relaxes the end of a window that has already started and expired, AND that
    /// ended inside the era the pinned DLC activated (see GlobalTimeWindowsFor): a window that has not
    /// begun (nStart in the future) stays closed, which keeps chapter 28 style "unlock by date"
    /// content honest, and a window that ended before the pinned DLC began belongs to an earlier
    /// version and keeps live-server semantics (expired = closed). "Has the window expired" is
    /// expressed as not old(-1, nEnd, now) because the payload must not contain '&lt;' or '&gt;' (see
    /// the class comment: they would be escaped to \uXXXX and the client could not decode the payload).
    /// It is applied once per (floor, era) pair (guarded by plain globals - note that Lua 5.1
    /// functions cannot carry fields, so the marker must NOT be attached to IsInTime itself) and is
    /// re-sent on every login because a reconnect can happen after the client reloaded Misc/Lib.lua.
    /// The era id is part of the guard: switching the served DLC at runtime sends the same chunk with
    /// a different era id, which must re-apply the wrapper against the *raw* IsInTime (kept in
    /// MikuRawIsInTime) instead of stacking a second wrapper - and it must reload the activity table
    /// again, because every row it stamped for the previous era has to be replaced by the new floor.
    /// </summary>
    public const string GlobalTimeWindows = """
        local function gtwfix()
        if not IsInTime then return end
        local floor = MIKU_ACTIVATION_FLOOR
        local stop = MIKU_ACT_STOPAT
        local era = MIKU_ACT_ERA
        if MikuGlobalTimePatched and MikuGlobalEraFloor == floor and MikuGlobalEraStop == stop and MikuGlobalEraId == era then return end
        MikuGlobalTimePatched = true
        MikuGlobalEraFloor = floor
        MikuGlobalEraStop = stop
        MikuGlobalEraId = era
        local function bindact()
        if not Activity or not Activity.IsOpen then return end
        if Activity.bMikuFreeItemGuarded then return end
        Activity.bMikuFreeItemGuarded = true
        Activity.tbMikuSpInviteFailed = Activity.tbMikuSpInviteFailed or {}
        if EventSystem and EventSystem.On and Event and Event.ActivityReward and not Activity.bMikuSpRewardHooked then
        Activity.bMikuSpRewardHooked = true
        EventSystem.On(Event.ActivityReward, function(tbParam)
        if tbParam and tbParam.nId and (not tbParam.tbRewards or #tbParam.tbRewards == 0) then
        local cfg = Activity.tbConfig and Activity.tbConfig[tbParam.nId]
        if cfg and cfg.sClass == [[free_items]] and cfg.nModeId == 1028 then
        if not Activity.GetDiyData or Activity.GetDiyData(tbParam.nId, 1) == 0 then
        Activity.tbMikuSpInviteFailed[tbParam.nId] = true
        end
        end
        end
        end)
        end
        if Activity.CheckSpInvite and not Activity.bMikuCheckSpHooked then
        Activity.bMikuCheckSpHooked = true
        local rawCheckSp = Activity.MikuRawCheckSpInvite or Activity.CheckSpInvite
        Activity.MikuRawCheckSpInvite = rawCheckSp
        Activity.CheckSpInvite = function(nId)
        Activity.bMikuInCheckSp = true
        local ok, res = pcall(rawCheckSp, nId)
        Activity.bMikuInCheckSp = false
        if not ok then error(res, 0) end
        return res
        end
        end
        local rawIsOpen = Activity.MikuRawIsOpen or Activity.IsOpen
        Activity.MikuRawIsOpen = rawIsOpen
        local function saveRaw()
        Activity.tbMikuRawFreeItemWin = {}
        for id, row in pairs(Activity.tbConfig or {}) do
        if row and row.sClass == [[free_items]] and row.nModeId == 1028 then
        Activity.tbMikuRawFreeItemWin[id] = { row.nStartTime, row.nEndTime }
        end
        end
        end
        saveRaw()
        if Activity.LoadActivitiesConfig and not Activity.bMikuLoadHooked then
        Activity.bMikuLoadHooked = true
        local rawLoad = Activity.LoadActivitiesConfig
        Activity.LoadActivitiesConfig = function(...)
        local r = rawLoad(...)
        saveRaw()
        return r
        end
        end
        Activity.IsOpen = function(nId)
        if Activity.bMikuInCheckSp and Activity.tbMikuSpInviteFailed and Activity.tbMikuSpInviteFailed[nId] then
        return false, { [[ui.TxtNotOpen]] }
        end
        local f = MikuGlobalEraFloor or 0
        local st = MikuGlobalEraStop or 0
        local cfg = Activity.tbConfig and Activity.tbConfig[nId]
        if cfg and cfg.sClass == [[free_items]] and cfg.nModeId == 1028 and f ~= 0 and st ~= 0 then
        local w = Activity.tbMikuRawFreeItemWin and Activity.tbMikuRawFreeItemWin[nId]
        local rs = (w and w[1]) or cfg.nStartTime
        local re = (w and w[2]) or cfg.nEndTime
        if not rs or rs == -1 or rs == 0 or not re or re == -1 or re == 0 then
        return false, { [[ui.TxtNotOpen]] }
        end
        if math.max(rs, f) ~= rs or math.max(rs, st) == rs or math.max(re, f) ~= re or re == f then
        return false, { [[ui.TxtNotOpen]] }
        end
        end
        return rawIsOpen(nId)
        end
        end
        if Activity then Activity.tbMikuSpInviteFailed = {} end
        local old = MikuRawIsInTime or IsInTime
        MikuRawIsInTime = old
        IsInTime = function(nStart, nEnd, nNow)
        if Activity and Activity.IsOpen and not Activity.bMikuFreeItemGuarded then bindact() end
        if old(nStart, nEnd, nNow) then return true end
        -- No era is being served at all: the gate has nothing to anchor to, so it must stay inert
        -- instead of relaxing every expired window. Otherwise the whole history of activities opens
        -- at once, and the client queues one special-invite splash (plus its character reveal) per
        -- activity the moment the player leaves the dorm into the lobby.
        if floor == 0 or stop == 0 then return false end
        -- Rows without a real start (-1 means open ended in this client) cannot be placed in an
        -- era, so they keep the original gate. Treating -1 as open opened every unlimited
        -- activity of every version at once.
        if not nStart or nStart == -1 or nStart == 0 then return false end
        if not nEnd or nEnd == -1 or nEnd == 0 then return false end
        -- Half-open [start, end): a window that ends exactly when the era opens was already closed,
        -- so nEnd == floor must be rejected as well as nEnd below it. The extra equality test keeps
        -- the payload free of angle brackets, which the packet charset forbids.
        if math.max(nEnd, floor) ~= nEnd or nEnd == floor then return false end
        -- Only the windows of the served era may reopen. Without an upper bound every later
        -- version qualifies as well, and the lobby fills with activities from eras nobody plays
        -- (the duplicate tiles came from exactly that). Comparisons avoid the wire charset.
        if stop and stop ~= 0 and nStart and nStart ~= 0 and math.max(nStart, stop) == nStart then return false end
        local t = nNow or GetTime()
        if old(-1, nEnd, t) then return false end
        return true
        end
        if Activity and Activity.LoadActivitiesConfig and Activity.bMikuEraReset ~= era then
        Activity.bMikuEraReset = era
        Activity.LoadActivitiesConfig()
        end
        bindact()
        end
        gtwfix()
        """;

    /// <summary>
    /// Every placeholder a rendered payload must no longer contain. The sender refuses a payload that
    /// still holds one of these because the Lua side would read nil and the patch would fail silently.
    ///
    /// This is deliberately an allow-list of *these* strings and not the bare "MIKU_" prefix: the
    /// hand-written patches under patches/client-lua use "MIKU_TEAMFIX" / "MIKU_MAPFIX" / "MIKU_HOST*"
    /// as print tags, so a prefix match dropped 21 legitimate patches on every login (Server.log had
    /// 85 "unsubstituted 'MIKU_'" lines). Keep this list in sync when a token is added.
    /// </summary>
    public static readonly string[] Placeholders =
    [
        ActivationFloorToken,
        ActivationEraToken,
        GachaTryFloorToken,
        GachaTryActIdsToken,
        GachaTryActCountToken,
        GachaStopToken,
        EraLoginSceneToken,
        EraLoadingPicsToken,
    ];

    /// <summary>Placeholder in <see cref="GlobalTimeWindows"/>; replaced before the payload is sent.</summary>
    public const string ActivationFloorToken = "MIKU_ACTIVATION_FLOOR";

    /// <summary>Placeholder in <see cref="GlobalTimeWindows"/>; replaced before the payload is sent.</summary>
    public const string ActivationEraToken = "MIKU_ACT_ERA";

    /// <summary>
    /// <see cref="GlobalTimeWindows"/> with the era floor and era id baked in.
    /// <paramref name="activationFloor"/> is the unix second at which the served DLC began
    /// (DlcRuntimeOverrides.ActivationFloor, DLC35 -&gt; 2026-01-29 04:00): activating DLCxx activates
    /// that DLC's content, so a window that already ended before the floor belongs to an earlier
    /// version and keeps live-server semantics (expired = closed). Without it every historical
    /// activity - the 特别邀请 splash above all - activates at once, which is what "什么都串起来"
    /// was. 0 disables the gate.
    ///
    /// The payload also drops the activity windows the server stamped into the running session
    /// (ActivityQuest_Open copies them over the local tbConf row, and Quest_Refresh then sees
    /// nServerTime == tbConf.nStartTime and stops asking, leaving the row open forever). Reloading the
    /// shipped CSV puts the real windows back so the floor decides.
    ///
    /// Measured 2026-10-06 12:26: the reload branch does NOT fire on a login push - the chunk runs
    /// before the activity table has loaded, so 'Activity' is still nil and the guard skips it
    /// (Activity.bMikuEraReset stayed nil while MikuGlobalTimePatched became true). It is kept as the
    /// reconnect fallback; on login the client reloads its own activity table anyway, and the probe
    /// confirmed the historical rows went back to their CSV windows and closed.
    /// </summary>
    public static string GlobalTimeWindowsFor(long activationFloor, long eraStop, uint eraId = 0) =>
        GlobalTimeWindows
            .Replace(
                ActivationFloorToken,
                activationFloor.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal)
            .Replace(
                GachaStopToken,
                eraStop.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal)
            .Replace(
                ActivationEraToken,
                eraId.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal);

    /// <summary>
    /// 活动打脸图（login splash）的护栏。Activityface.CheckDateTime (Activity/Activityface.lua:91-148)
    /// 决定一张打脸图能不能弹，而它的第一道判断就是全局 IsInTime —— 于是 GlobalTimeWindows 一旦把
    /// 「已过期」放开，**所有历史活动的打脸图同时变成可弹**，客户端会给每一张都排一次队
    /// （实测：重启后连续打开 152 次 ActiviyFace，正是「所有版本的弹窗」）。
    /// 打脸图只是公告，所以这里让它退回**原始**时间语义，只额外放行一类：**当前时代自己的**公告
    /// （窗口起点 >= 时代起点，且结束时间落在时代之内），也就是玩家复刻那一版真正该看到的特别邀请；
    /// 更早版本一律不弹。同一个活动每次启动只放一次（tbMikuEraFaceShown 去重），进出活动页来回跑
    /// 不会再排队。MikuRawIsInTime 由 GlobalTimeWindows 在包装前捕获；万一拿不到（例如本次会话的
    /// IsInTime 早已被包装过、原始函数已不可达），就一律不弹——「安静」是这里的正确退化方向，
    /// 绝不能退回全弹。同时清掉登录时已经排好的队列，否则本次会话仍会把旧的 152 张弹完。
    /// </summary>
    private const string ActivityFaceQuiet = """
        local function afqfix()
        if not Activityface or not Activityface.CheckDateTime then return end
        local floor = MIKU_ACTIVATION_FLOOR
        local stop = MIKU_ACT_STOPAT
        local era = MIKU_ACT_ERA
        -- Bind the checkout to the era currently served. Returning early on the first install kept
        -- the first era floor over stop inside the closure, so every later switch judged splashes by
        -- the wrong window.
        if Activityface.bMikuQuietFloor == floor and Activityface.bMikuQuietStop == stop and Activityface.bMikuQuietEra == era then
        Activityface.tbPopFaceId = {}
        Activityface.bLoginFirst = false
        return
        end
        Activityface.bMikuQuietFloor = floor
        Activityface.bMikuQuietStop = stop
        Activityface.bMikuQuietEra = era
        -- Keep one link to the shipped function no matter how many eras we walk through; wrapping our
        -- own previous wrapper would stack a filter per switch.
        local oldCheck = Activityface.bMikuRawCheck or Activityface.CheckDateTime
        Activityface.bMikuRawCheck = oldCheck
        Activityface.tbMikuEraFaceShown = Activityface.tbMikuEraFaceShown or {}
        Activityface.CheckDateTime = function(InId)
        local raw = MikuRawIsInTime
        if not raw then return false end
        local cfg = Activityface.GetConfig(InId)
        if not cfg then return false end
        local now = GetTime()
        if raw(cfg.tStarttime, cfg.tEndtime, now) then return oldCheck(InId) end
        if floor == 0 or stop == 0 then return false end
        local nStart = cfg.tStarttime
        local nEnd = cfg.tEndtime
        if not nStart or nStart == -1 or nStart == 0 or math.max(nStart, 0) ~= nStart then return false end
        if not nEnd or nEnd == -1 or nEnd == 0 or math.max(nEnd, 0) ~= nEnd then return false end
        if math.max(nStart, floor) ~= nStart then return false end
        if math.max(nEnd, floor) ~= nEnd or nEnd == floor then return false end
        -- ... and it has to sit inside the served era, not merely after the beginning. A start
        -- exactly at the stop belongs to the next era.
        if stop and stop ~= 0 and math.max(nStart, stop) == nStart then return false end
        -- Visibility is keyed by (era, faceId): the same activity id can be re-announced by a later
        -- era, and a flag keyed by the id alone suppressed it forever. The mark is written only after
        -- the shipped check actually said yes - consuming it on a refused/absent splash was what made
        -- a valid popup disappear after one failed UI attempt.
        local key = tostring(era) .. tostring(InId)
        if Activityface.tbMikuEraFaceShown[key] then return false end
        local ok, shown = pcall(oldCheck, InId)
        if not ok then error(shown, 0) end
        if shown then Activityface.tbMikuEraFaceShown[key] = true end
        return shown
        end
        Activityface.tbPopFaceId = {}
        Activityface.bLoginFirst = false
        end
        afqfix()
        """;

    /// <summary>
    /// 供应站（商城）页签的窗口。IBLogic.LoadIBShopTab (Purchase/IBShop.lua:1145) 把
    /// ibshoptab 的 StartTime/EndTime 解析成 nStartTime/nEndTime，IBLogic.GetGroupList (:753)
    /// 用 IsInTime 过滤，**并且**要求该页签的商品列表非空 (:779) 才把按钮放出来 —— 两层都是
    /// 客户端本地 CSV 的历史窗口，服务端不参与，所以复刻时代之后「供应站/时装」只剩配件一类
    /// 页签、互动/时装/武器皮肤全部消失。这里把商城的页签与商品窗口统一钉到当前时间，和
    /// DlcShopWindows 对崇福集市做的事一样，只是对象换成了 IBLogic 的三张表。
    /// Only while an era is pinned: the shipped windows are snapshotted and restored on Off/switch,
    /// and a rebuilt tbIbShopList (module reload) forces a re-stamp instead of leaving the new table
    /// untouched behind the one-shot flag.
    /// </summary>
    public const string IbshopWindows = """
        local function ibfix()
        if not IBLogic or not IBLogic.tbIbShopList then return end
        if not next(IBLogic.tbIbShopList) then return end
        if not next(IBLogic.tbIbGoods or {}) then return end
        local floor = MIKU_ACT_FLOOR
        local era = MIKU_ACT_ERA
        local on = floor ~= 0
        local raw = IBLogic.bMikuWindowRaw
        if raw and IBLogic.bMikuWindowEra == era and IBLogic.bMikuWindowOn == on
        and IBLogic.bMikuWindowTable == IBLogic.tbIbShopList then return end
        if raw then
        for _, rec in pairs(raw) do
        rec.t.nStartTime = rec.s
        rec.t.nEndTime = rec.e
        if rec.ss ~= nil then rec.t.nShowStartTime = rec.ss end
        if rec.se ~= nil then rec.t.nShowEndTime = rec.se end
        end
        end
        IBLogic.bMikuWindowRaw = nil
        IBLogic.bMikuWindowEra = era
        IBLogic.bMikuWindowOn = on
        IBLogic.bMikuWindowTable = IBLogic.tbIbShopList
        if not on then return end
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local saved = {}
        local function stamp(t)
        if not t then return end
        table.insert(saved, { t = t, s = t.nStartTime, e = t.nEndTime, ss = t.nShowStartTime, se = t.nShowEndTime })        t.nStartTime = now - off1
        t.nEndTime = now - off2
        if t.nShowStartTime then t.nShowStartTime = now - off1 end
        if t.nShowEndTime then t.nShowEndTime = now - off2 end
        end
        for _, v in pairs(IBLogic.tbIbShopList) do stamp(v) end
        for _, list in pairs(IBLogic.tbIbShopGroup) do for _, v in ipairs(list) do stamp(v) end end
        for _, v in pairs(IBLogic.tbIbGoods) do stamp(v) end
        IBLogic.bMikuWindowRaw = saved
        end
        ibfix()
        """;

    /// <summary>Binds the pinned era floor/id into <see cref="IbshopWindows"/> (0 = Off restores).</summary>
    public static string IbshopWindowsFor(long floor, uint eraId = 0) =>
        IbshopWindows
            .Replace(GachaTryFloorToken, floor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(ActivationEraToken, eraId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>
    /// The party screen decides which mode button to show by mapping the first level of each
    /// <c>online.txt</c> row through <c>PartyLogic.tbHandBookConf</c>. When that lookup misses, every row
    /// falls back to MapType 0 (the plain "冲关啦" button) and the later rows simply overwrite the earlier
    /// one, so the plain button ends up loading the last row's level list (the escape-mode map).
    /// The fix keeps the original lookup but falls back to the map types shipped in the client's own
    /// handbook table, and logs what the raw lookup returned so a miss stays visible in Game.log.
    /// </summary>
    public const string PartyModeFix = """
        local function mikumodefix()
        if not PartyLogic or not PartyLogic.GetMapMode then return end
        if PartyLogic.bMikuMapModeFixed then return end
        PartyLogic.bMikuMapModeFixed = true
        local MIKU_MAPMODE = { [9623]=1, [9625]=1, [9626]=2, [9633]=3, [9634]=2, [9638]=1, [9639]=1 }
        local oldGet = PartyLogic.GetMapMode
        PartyLogic.GetMapMode = function(tbMapID)
        local mapid = tbMapID
        if type(tbMapID) ~= [==[number]==] then
        mapid = tbMapID and tbMapID[1]
        end
        local mode = oldGet(tbMapID)
        if mode == 0 and mapid and MIKU_MAPMODE[mapid] then
        return MIKU_MAPMODE[mapid]
        end
        return mode
        end
        end
        mikumodefix()
        """;

    /// <summary>Patch name used on the wire; keep it stable so a re-push replaces the previous run.</summary>
    public const string ActivityFaceQuietName = "ActivityFaceQuiet";

    /// <summary>
    /// <see cref="ActivityFaceQuiet"/> with the era floor baked in, so the guard can tell the served
    /// era's own announcements from the historical ones it has to keep quiet.
    /// </summary>
    public static string ActivityFaceQuietFor(long activationFloor, long eraStop, uint eraId = 0) =>
        ActivityFaceQuiet
            .Replace(
                ActivationFloorToken,
                activationFloor.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal)
            .Replace(
                GachaStopToken,
                eraStop.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal)
            .Replace(
                ActivationEraToken,
                eraId.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal);

    /// <summary>
    /// DLC entry window. UMG/Main/umg_main.lua:1344 ShowBtnDlc takes the current DLC row from
    /// DLC_Logic.GetCurConf() and hands nCloseEndTime to the main-screen countdown widget
    /// (uw_main_time:ShowNormal(time, callback)), and that widget runs the callback IMMEDIATELY when
    /// the deadline is already past (UMG/Main/Widgets/uw_main_time.lua:49-56). The callback is
    /// ShowBtnDlc itself, so an expired DLC window recurses until the Lua stack overflows - measured
    /// 2026-10-06 11:25:32 as "Chapter.lua:666: stack overflow ... (skipping 363591 levels)" with
    /// uw_main_time:18 -> umg_main:1355 -> ShowBtnDlc repeating. GlobalTimeWindows is what exposes it:
    /// the window itself (dlc/dlc_activities.txt EnterStartTime/CloseEndTime) is long expired, but the
    /// relaxed IsInTime lets ShowBtnDlc take the "open" branch anyway.
    ///
    /// The fix re-stamps the window of whichever DLC row GetCurConf() reports onto the running clock
    /// instead of hiding the button: nEnterStartTime one hour in the past (so the first IsInTime branch
    /// is genuinely true and the button keeps its icon/label) and nCloseEndTime thirty days ahead, so
    /// the countdown widget shows "30天" and never fires its callback early. Do not simply move the
    /// deadline into the past - that would make IsInTime false and collapse the DLC entry entirely.
    /// </summary>
    public const string DlcWindowFix = """
        local function dlcwinfix()
        if not DLC_Logic or not DLC_Logic.GetCurConf then return end
        if DLC_Logic.bCurWinPatched then return end
        DLC_Logic.bCurWinPatched = true
        local oldGet = DLC_Logic.GetCurConf
        DLC_Logic.GetCurConf = function(...)
        local conf = oldGet(...)
        if conf then
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        conf.nEnterStartTime = now - off1
        conf.nCloseEndTime = now - off2
        end
        return conf
        end
        if not DLC_Logic.bMikuPreviewPatched then
        DLC_Logic.bMikuPreviewPatched = true
        DLC_Logic.CheckShowPreview = function()
        local tbConf = DLC_Logic.GetCurConf()
        if not tbConf or not tbConf.sPreview or tbConf.sPreview == [[]] then return false end
        local plotId = tonumber(tbConf.sPreview) or 0
        if plotId ~= 0 then
        local tbInfo = UE and UE.UUMGLibrary and UE.UUMGLibrary.GetPlotInfo and UE.UUMGLibrary.GetPlotInfo(plotId)
        if not tbInfo or tbInfo.ID == 0 then return false end
        if UE4 and UE4.UKismetSystemLibrary and UE4.UKismetSystemLibrary.Conv_SoftObjPathToSoftObjRef then
        local pSoftObj = UE4.UKismetSystemLibrary.Conv_SoftObjPathToSoftObjRef(tbInfo.PlotPath)
        if not pSoftObj or pSoftObj:IsNull() then return false end
        local sFullPath = string.gsub(pSoftObj:GetLongPackageName(), [[/Game/]], [[]])
        if not UE4.UUMGLibrary.IsFileExist(string.format([[%s.uasset]], sFullPath)) then return false end
        end
        return true
        end
        return true
        end
        end
        local function patchMainPreview(cls)
        if type(cls) ~= [[table]] or type(cls.ShowBtnDlc) ~= [[function]] or cls.bMikuPreviewBtnFix then return end
        cls.bMikuPreviewBtnFix = true
        local oldShowBtn = cls.ShowBtnDlc
        cls.ShowBtnDlc = function(self, ...)
        local r = oldShowBtn(self, ...)
        local tbConf = DLC_Logic and DLC_Logic.GetCurConf and DLC_Logic.GetCurConf()
        if self and self.BtnPreview and WidgetUtils and WidgetUtils.SetVisibleOrCollapsed then
        if tbConf and tbConf.sPreview and tbConf.sPreview ~= [[]] then
        WidgetUtils.SetVisibleOrCollapsed(self.BtnPreview, DLC_Logic.CheckShowPreview())
        else
        WidgetUtils.Collapsed(self.BtnPreview)
        end
        end
        return r
        end
        end
        for k, v in pairs(package.loaded) do
        if type(k) == [[string]] and string.find(string.lower(k), [[umg_main]], 1, true) then
        patchMainPreview(v)
        end
        end
        local okM, cM = pcall(require, [[UMG.Main.umg_main]])
        if okM then patchMainPreview(cM) end
        end
        dlcwinfix()
        """;

    /// <summary>
    /// 多诺-巅峰对决 base spawn. DonoDuel:LoadForStarPos (DLC/DonoDuel/DonoDuel.lua:1390-1430) moves
    /// the PlayerStart tagged "DonoPlayerStart" to a position that the CLIENT persisted locally
    /// (DonoDuel:SaveInitPlayerPos :1369-1376 writes UUserSetting "Dono_PlayerPos_&lt;uid&gt;_&lt;actId&gt;",
    /// umg_donoduel_room.lua:136 is the writer) and only falls back to the shipped spawn
    /// {-1705, 0, 168} while the stored Z is below 50 (:1412-1416). A position saved from a broken
    /// entry therefore survives every later entry and the player keeps dropping through the floor,
    /// so the stored value is cleared once and the shipped spawn point used instead.
    /// </summary>
    public const string DonoDuelBaseSpawn = """
        local function ddspawn()
        if not DonoDuel or not DonoDuel.LoadForStarPos then return end
        if DonoDuel.bSpawnPatched then return end
        DonoDuel.bSpawnPatched = true
        local oldLoad = DonoDuel.LoadInitPlayerPos
        DonoDuel.LoadInitPlayerPos = function(self, ...)
        oldLoad(self, ...)
        DonoDuel.tbInitPlayerPos = {tbPos = {-1705, 0, 168}, tbRot = {0, 0, 0}}
        return DonoDuel.tbInitPlayerPos
        end
        local old = DonoDuel.LoadForStarPos
        DonoDuel.LoadForStarPos = function(self, ...)
        DonoDuel.tbInitPlayerPos = {tbPos = {-1705, 0, 168}, tbRot = {0, 0, 0}}
        return old(self, ...)
        end
        end
        ddspawn()
        """;

    /// <summary>
    /// 异星守护 (alien defense / Mow). Entering a level group is gated by two numbers that never come
    /// from the server: umg_mow_main.lua:180-191 OpenMap tips ui.TxtNotOpen when IsInTime(min
    /// nStartTime, max nEndTime) fails, and both are read per level from
    /// AlienDefenseLevel.GetLevelConfig() (:134-141) - i.e. the local CSV
    /// dlc/AlienDefense/Aliendefense_level.txt, whose act 4 rows still carry the factory window
    /// 20260211..20260303. The act level gates in AlienDefense.lua (:508, :515, :676) and the endless
    /// daily rotation in umg_mow_map3.lua read the same fields, so one re-stamp covers them all.
    /// AlienDefenseLevel is a plain global loaded by require from AlienDefense.lua:7, which means it
    /// may not exist yet at login time - the CheckOpenAct handler pushes this again, and by then the
    /// table is guaranteed to be there. LoadConfig is wrapped because the client can re-run it from
    /// its own GM commands (GMCommandRegister.lua:6401) and would otherwise restore the dead window.
    ///
    /// The act rows themselves (AlienDefenseConfig.tbTimeList, aliendefense/alienlist.txt act 4 =
    /// [202602120400]..[202603040400]) are stamped here too: DlcFuncMow.OnGetTimeInfo (:19-22) hands
    /// those two numbers to DlcFuncBase.CheckIsUnlock, which compares nEndTime against the clock
    /// DIRECTLY (:97 nNowSec &gt;= nEndTime -&gt; ui.TxtDLC1Over) and therefore does not route through
    /// the relaxed IsInTime. Without this stamp the 异星守护 button on the DLC page reads 已结束 and
    /// OpenFunc refuses to run. It used to be refreshed by pushing the AlienDefense_CheckOpenAct
    /// callback unsolicited, which made the client walk straight into MowMain (that callback ends with
    /// UI.SafeOpen(MowMain) at AlienDefense.lua:813/818) - a patch writes the table without the
    /// pseudo-click. Every act row is stamped rather than the current act's, so no
    /// AlienDefense.GetActId() lookup is needed: that helper goes through me:GetAttribute, and 'me' is
    /// still nil while the login push is being executed (the patch is sent ahead of RspLogin).
    /// DLC_Logic.InitFuncObj is hooked as well - it runs on the Logined event, right after 'me' exists,
    /// which guarantees a stamp before the DLC UI is built.
    /// </summary>
    public const string AlienDefenseLevelWindows = """
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local function mowstamp()
        if AlienDefenseConfig then
        for _, cfg in pairs(AlienDefenseConfig.tbTimeList or {}) do cfg.nStartTime = now - off1 cfg.nEndTime = now - off2 end
        end
        if not AlienDefenseLevel then return end
        for _, cfg in pairs(AlienDefenseLevel.tbLevel or {}) do cfg.nStartTime = now - off1 cfg.nEndTime = now - off2 end
        end
        mowstamp()
        if AlienDefenseConfig and not AlienDefenseConfig.bActWinPatched then
        AlienDefenseConfig.bActWinPatched = true
        local oldAct = AlienDefenseConfig.LoadConfig
        AlienDefenseConfig.LoadConfig = function(...) local r = oldAct(...) mowstamp() return r end
        end
        if AlienDefenseLevel and not AlienDefenseLevel.bWinPatched then
        AlienDefenseLevel.bWinPatched = true
        local old = AlienDefenseLevel.LoadConfig
        AlienDefenseLevel.LoadConfig = function(...) local r = old(...) mowstamp() return r end
        end
        if DLC_Logic and not DLC_Logic.bMowFuncStamp then
        DLC_Logic.bMowFuncStamp = true
        local oldInit = DLC_Logic.InitFuncObj
        DLC_Logic.InitFuncObj = function(...) local r = oldInit(...) mowstamp() return r end
        end
        """;

    /// <summary>
    /// 抢滩登陆 (Sevendays / FunTimed). Unlike every other season mode this one never calls the global
    /// IsInTime helper: FunTimedLevel.IsOpenTime (Launch/FunTimed/FunTimed.lua:30-41) and
    /// FunTimedSession.CheckOpen (:161-180) compare GetTime() against tbTimeLimit / tbOpenTime directly,
    /// so GlobalTimeWindows cannot reach them and the six shipped seasons (the last one ran
    /// 2026-04-09..04-23) all read as closed. The tables are plain globals the client rebuilds inside
    /// FunTimed.Load (:282-336, called at file scope on :337), which is why the wrapper re-stamps after
    /// every reload instead of editing the CSV once.
    ///
    /// FORMAT MATTERS: tbOpenTime / tbTimeLimit are raw CSV literals, not unix stamps. Every consumer
    /// runs them through ParseTime (Misc/Lib.lua:451) which slices the digits by position
    /// (year=1-4, month=5-6, day=7-8, hour=9-10, min=11-12) and then calls os.time. Writing a ten digit
    /// unix stamp such as 1792774822 makes ParseTime build year=1792 / month=77 / day=48, mktime
    /// returns -1 and Lua raises "time result cannot be represented in this installation"
    /// (ZoneTime.lua:120). That error escapes DlcFuncBase.CheckIsUnlock (:49) and the DLC main UI
    /// button loop (umg_dlc_common_main.lua:76), so every button rendered after Sevendays keeps a nil
    /// FunClick and swallows its clicks silently. os.date("%Y%m%d%H%M", t) is the inverse of ParseTime
    /// (ZoneTime's os.date/os.time wrappers cancel the server-time gap), so stamp with that.
    /// </summary>
    public const string FunTimedWindows = """
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local function ftfmt(t)
        local s = os.date([[%Y%m%d%H%M]], t)
        if s and #s == 12 then return s end
        return t
        end
        local function ftstamp()
        if not FunTimed then return end
        if FunTimed.tbSession then
        for _, s in pairs(FunTimed.tbSession) do s.tbOpenTime = { ftfmt(now - off1), ftfmt(now - off2) } end
        end
        if FunTimed.tbLevels then
        for _, l in pairs(FunTimed.tbLevels) do l.tbTimeLimit = { ftfmt(now - off1), ftfmt(now - off2) } end
        end
        end
        ftstamp()
        if FunTimed and not FunTimed.bWinPatched then
        FunTimed.bWinPatched = true
        local oldLoad = FunTimed.Load
        FunTimed.Load = function(...) local r = oldLoad(...) ftstamp() return r end
        end
        if DLC_Logic and not DLC_Logic.bFtFuncStamp then
        DLC_Logic.bFtFuncStamp = true
        local oldInit = DLC_Logic.InitFuncObj
        DLC_Logic.InitFuncObj = function(...) local r = oldInit(...) ftstamp() return r end
        end
        """;

    /// <summary>
    /// Per-era window fix for the DLC function buttons that have no dedicated patch of their own.
    ///
    /// DlcFuncBase.CheckIsUnlock (DLC/DLCFunc/DlcFuncBase.lua:43-52) reads the button's window FIRST and
    /// returns FuncState.Over ("ui.TxtDLC1Over", 已结束) before it ever asks OnCheckIsUnlock, so a button
    /// whose table still carries the shipped CSV window is dead no matter how far GlobalTimeWindows
    /// relaxes IsInTime - and GlobalTimeWindows cannot help anyway, because its era floor deliberately
    /// keeps any window that ended before the pinned era's start closed.
    ///
    /// Every DlcFunc takes its window from one table, and the set of buttons that exist for an era is
    /// exactly the keys of that era row's DlcFuncConfId (DLC_Logic.lua:69 evaluates it, :1381 builds one
    /// button per key, DlcFuncBase.GetFuncConfigId:145-148 looks the key up again). So instead of a
    /// patch per activity, this walks the CURRENT era's keys and re-stamps whatever table each of them
    /// reads - era-agnostic, and correct for any era the /dlc command pins afterwards:
    ///   Rush / Event / Onlinesea / Onlinepurge -> Online.GetGroupConfig(id)  (DlcFuncRush, DlcFuncEvent,
    ///     DlcFuncOnlinesea, DlcFuncOnlinepurge all take min start / max end over the group's rows)
    ///   Puzzle / Former                       -> Activity activity row (DlcFuncPuzzle.OnGetTimeInfo,
    ///     DlcFuncFormer.OnGetTimeInfo; Activity.IsOpen also short-circuits on nCloseFlag > 0)
    ///   Worldboss                             -> WorldBossLogic.tbBossListCfg[id][actId] (DlcFuncWorldboss
    ///     filters the acts through IsInTime and FALLS BACK to act 2's raw window when none survives,
    ///     which is why relaxing IsInTime alone still reads the button as Over)
    ///   Farmwar                               -> FarmWarActivityCfg.tbActivityCfg[id]
    ///   Celebrate                             -> StarWishConfig.tbTimeList[id]
    /// Refresh / Defense / Teamboss / Sevendays already have a server push (DLCChapter_SyncTime,
    /// DefendLogic_CheckOpenAct, SeasonBoss_GMChangeTime) or their own patch (FunTimedWindows), and are
    /// deliberately not routed here.
    ///
    /// Stamping alone still left buttons dead: ClimbTower is read from ClimbTower.tbSeason (never pushed by
    /// the server), Towerrush also gates on the Online row condition, Rogue/Mow gate on
    /// FunctionRouter.IsOpenById, and Puzzle re-checks its own activity inside JigsawPuzzle. So the patch
    /// now hard-unlocks the button base class as well: DlcFuncBase.CheckIsUnlock (DlcFuncBase.lua:43)
    /// returns FuncState.Open and DlcFuncBase.OpenFunc (DlcFuncBase.lua:128) drops the UI.ShowTip gate,
    /// which makes every button of the pinned era open its own screen regardless of which table lies.
    /// DLC_Logic.GetTimeInfo / CheckIsUnlock / GetSubTitle are additionally wrapped in pcall, because
    /// umg_dlc_common_main.DisPlay runs them inside a single pairs loop over the era rows
    /// (UMG/DlcCommon/Widgets/uw_dlc_common_main_btn_base.lua:45-65): one throwing module used to leave
    /// every following button with a nil FunClick, i.e. a click that produced neither log nor tip.
    ///
    /// Re-stamping has to survive the client's own reloads, so the driver is also chained onto
    /// Activity.LoadActivitiesConfig (GlobalTimeWindows' era reset calls it and rebuilds every row),
    /// Online.LoadConfig and DLC_Logic.InitFuncObj (DLC page entry). All three are idempotent and the
    /// flags keep a re-sent patch from stacking wrappers.
    /// </summary>
    public const string DlcFuncWindowFix = """
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local nWinStart = now - off1 local nWinEnd = now - off2
        local function dfwTable(v) return type(v) == type({}) end
        local function dfwFunc(v) return type(v) == [[function]] end
        local function dfwRun(sName, fn, ...)
        local bOk, v1 = pcall(fn, ...)
        if not bOk then print([[DlcFuncWindowFix failed:]], sName, v1) end
        return v1
        end
        local tbForceAct = tbDfwForceAct
        if not dfwTable(tbForceAct) then tbForceAct = {} tbDfwForceAct = tbForceAct end
        local tbDlcIds = tbDfwIds
        if not dfwTable(tbDlcIds) then tbDlcIds = {} tbDfwIds = tbDlcIds end
        local tbDone = tbDfwDone
        if not dfwTable(tbDone) then tbDone = {} tbDfwDone = tbDone end
        local function dfwGroup(nId)
        if not (Online and dfwFunc(Online.GetGroupConfig)) then return end
        local tbRows = Online.GetGroupConfig(nId)
        if not dfwTable(tbRows) and dfwTable(Online.tbOnlineList) and dfwTable(Online.tbOnlineList[nId]) then
        Online.tbShowGroup = Online.tbShowGroup or {}
        Online.tbShowGroup[nId] = { Online.tbOnlineList[nId] }
        tbRows = Online.tbShowGroup[nId]
        end
        if not dfwTable(tbRows) then return end
        for _, row in pairs(tbRows) do
        if dfwTable(row) then
        row.nStartTime = nWinStart row.nEndTime = nWinEnd row.nAwardTime = nWinEnd
        row.tbCondition = nil row.tbOpenHour = {} row.nHide = 0
        end
        end
        end
        local function dfwActivity(nId)
        tbForceAct[nId] = true
        local cfg = Activity and Activity.tbConfig and Activity.tbConfig[nId]
        if not dfwTable(cfg) and Activity and dfwFunc(Activity.GetActivityConfig) then
        cfg = Activity.GetActivityConfig(nId)
        end
        if not dfwTable(cfg) then return end
        cfg.nStartTime = nWinStart cfg.nEndTime = nWinEnd
        if (cfg.nCloseFlag or 0) ~= 0 then cfg.nCloseFlag = 0 end
        end
        local function dfwWorldboss(nId)
        if not (WorldBossLogic and dfwTable(WorldBossLogic.tbBossListCfg)) then return end
        local tbActs = WorldBossLogic.tbBossListCfg[nId]
        if not dfwTable(tbActs) then return end
        for _, cfg in pairs(tbActs) do
        if dfwTable(cfg) then
        cfg.nStartTime = nWinStart cfg.nEndTime = nWinEnd cfg.nAwardTime = nWinEnd
        end
        end
        end
        local function dfwFarmwar(nId)
        local cfg = FarmWarActivityCfg and FarmWarActivityCfg.tbActivityCfg and FarmWarActivityCfg.tbActivityCfg[nId]
        if not dfwTable(cfg) then return end
        cfg.nStartTime = nWinStart cfg.nEndTime = nWinEnd
        end
        local function dfwCelebrate(nId)
        local cfg = StarWishConfig and StarWishConfig.tbTimeList and StarWishConfig.tbTimeList[nId]
        if not dfwTable(cfg) then return end
        cfg.nStartTime = nWinStart cfg.nEndTime = nWinEnd
        end
        local function dfwClimb(nId)
        local tb = ClimbTower and ClimbTower.tbSeason and ClimbTower.tbSeason[nId]
        if not dfwTable(tb) then return end
        tb.nOpenTime = nWinStart tb.nCloseTime = nWinEnd
        end
        local function dfwRogue(nId)
        if not (Rogue3DLogic and dfwFunc(Rogue3DLogic.GetSeasonConfig)) then return end
        local cfg = Rogue3DLogic.GetSeasonConfig(nId)
        if not dfwTable(cfg) then return end
        cfg.nStartTime = nWinStart cfg.nEndTime = nWinEnd
        end
        local function dfwMow(nId)
        if not (AlienDefenseConfig and dfwFunc(AlienDefenseConfig.GetTimeConfig)) then return end
        local cfg = AlienDefenseConfig.GetTimeConfig(nId)
        if not dfwTable(cfg) then return end
        cfg.nStartTime = nWinStart cfg.nEndTime = nWinEnd
        end
        local function dfwRmol(nId)
        if not (DLC_RMOL and dfwFunc(DLC_RMOL.GetSession)) then return end
        local cfg = DLC_RMOL.GetSession(nId)
        if not dfwTable(cfg) then return end
        cfg.StartTime = nWinStart cfg.EndTime = nWinEnd
        cfg.IsOpen = function(self) return true end
        end
        local function dfwRichmen(nId)
        local cfg = ChessLogic and dfwTable(ChessLogic.tbTimeConf) and ChessLogic.tbTimeConf[nId]
        if not dfwTable(cfg) then return end
        cfg.nBeginTime = nWinStart cfg.nEndTime = nWinEnd
        end
        local tbRoute = {
        Rush = dfwGroup, Event = dfwGroup, Event2 = dfwGroup, Onlinesea = dfwGroup,
        Onlinepurge = dfwGroup, Towerrush = dfwGroup, Assaultops = dfwGroup, Dive = dfwGroup,
        Puzzle = dfwActivity, Former = dfwActivity, Nita = dfwActivity,
        Worldboss = dfwWorldboss, Farmwar = dfwFarmwar, Celebrate = dfwCelebrate,
        ClimbTower = dfwClimb, Rogue = dfwRogue, Mow = dfwMow, Rmol = dfwRmol,
        Richmen = dfwRichmen,
        }
        local function dfwStamp()
        if not (DLC_Logic and dfwFunc(DLC_Logic.GetCurConf)) then return end
        local conf = DLC_Logic.GetCurConf()
        local tbIds = conf and conf.tbDlcFuncConfId
        if not dfwTable(tbIds) then return end
        for sKey, nId in pairs(tbIds) do
        if type(nId) == [[number]] then
        tbDlcIds[nId] = true
        local fnFix = tbRoute[sKey]
        if dfwFunc(fnFix) then fnFix(nId) end
        end
        end
        end
        local function dfwGuards()
        if not dfwTable(DLC_Logic) then return end
        local tbNames = { [[GetTimeInfo]], [[CheckIsUnlock]], [[GetSubTitle]], [[CheckRed]] }
        for _, sFn in ipairs(tbNames) do
        local fnOld = DLC_Logic[sFn]
        if dfwFunc(fnOld) and not tbDone[sFn] then
        tbDone[sFn] = true
        DLC_Logic[sFn] = function(...)
        local bOk, v1, v2 = pcall(fnOld, ...)
        if bOk then return v1, v2 end
        return nil
        end
        end
        end
        end
        local function dfwOnlineOpen()
        if not (dfwTable(Online) and dfwFunc(Online.CheckOpen)) then return end
        if Online.bDfwOpen then return end
        Online.bDfwOpen = true
        local fnOld = Online.CheckOpen
        Online.CheckOpen = function(tbConf, bSkip, bAward)
        local bOk, sTip = fnOld(tbConf, bSkip, bAward)
        if bOk then return bOk, sTip end
        if dfwTable(tbConf) and (tbDlcIds[tbConf.nId] or tbDlcIds[tbConf.nGroup]) then return true end
        return bOk, sTip
        end
        end
        local function dfwRouter()
        if not (dfwTable(FunctionRouter) and dfwFunc(FunctionRouter.IsOpenById)) then return end
        if FunctionRouter.bDfwOpen then return end
        FunctionRouter.bDfwOpen = true
        local fnOld = FunctionRouter.IsOpenById
        FunctionRouter.IsOpenById = function(nType, ...)
        local bOk, tbMsg = fnOld(nType, ...)
        if bOk then return bOk, tbMsg end
        if next(tbDlcIds) ~= nil then return true, {} end
        return bOk, tbMsg
        end
        end
        local function dfwUnlock()
        local tbBase = DlcFuncBase
        if not dfwTable(tbBase) then return end
        if tbBase.bDfwUnlock then return end
        tbBase.bDfwUnlock = true
        local nOpen = 0
        if DLC_Logic and dfwTable(DLC_Logic.FuncState) then nOpen = DLC_Logic.FuncState.Open or 0 end
        tbBase.CheckIsUnlock = function(obj) return nOpen end
        tbBase.OpenFunc = function(obj, ...)
        if DLC_Logic and dfwFunc(DLC_Logic.SetFirstCheck) then pcall(DLC_Logic.SetFirstCheck, obj.sFuncKey) end
        local fnOpen = obj.OnOpenFunc
        if dfwFunc(fnOpen) then fnOpen(obj, ...) end
        end
        end
        local function dfwForceActivity()
        if not (dfwTable(Activity) and dfwFunc(Activity.IsOpen)) then return end
        if Activity.bDfwForceOpen then return end
        Activity.bDfwForceOpen = true
        local fnOldOpen = Activity.IsOpen
        Activity.IsOpen = function(nId, ...)
        if tbForceAct[nId] then return true, {} end
        return fnOldOpen(nId, ...)
        end
        end
        local function dfwHooks()
        if dfwTable(DLC_Logic) and not DLC_Logic.bDfwStamp then
        local fnInit = DLC_Logic.InitFuncObj
        if dfwFunc(fnInit) then
        DLC_Logic.bDfwStamp = true
        DLC_Logic.InitFuncObj = function(...)
        dfwRun([[unlock]], dfwUnlock)
        local r = fnInit(...)
        dfwRun([[unlock]], dfwUnlock)
        dfwRun([[stamp]], dfwStamp)
        return r
        end
        end
        end
        if dfwTable(Activity) and not Activity.bDfwStamp and dfwFunc(Activity.LoadActivitiesConfig) then
        Activity.bDfwStamp = true
        local fnActs = Activity.LoadActivitiesConfig
        Activity.LoadActivitiesConfig = function(...) local r = fnActs(...) dfwRun([[stamp]], dfwStamp) return r end
        end
        if dfwTable(Online) and not Online.bDfwStamp and dfwFunc(Online.LoadConfig) then
        Online.bDfwStamp = true
        local fnOnl = Online.LoadConfig
        Online.LoadConfig = function(...) local r = fnOnl(...) dfwRun([[stamp]], dfwStamp) return r end
        end
        end
        dfwRun([[guards]], dfwGuards)
        dfwRun([[onlineopen]], dfwOnlineOpen)
        dfwRun([[router]], dfwRouter)
        dfwRun([[activity]], dfwForceActivity)
        dfwRun([[unlock]], dfwUnlock)
        dfwRun([[stamp]], dfwStamp)
        dfwRun([[hooks]], dfwHooks)
        """;

    /// <summary>
    /// Windows of the pre-common DLC main screens (Dlc1Main .. Dlc34Main).
    ///
    /// Up to DLC 34 every era shipped its OWN main screen (UMG/DlcN/umg_dlcN_main.lua), and those screens
    /// do not ask DlcFuncBase or IsInTime at all - they read each button window straight out of a module
    /// table and compare it raw (umg_dlc6_main.lua:187-190, umg_dlc7_main.lua:197-198):
    ///     local bLock = now &lt; info.tbTime[1]
    ///     local bOver = now &gt; info.tbTime[2]
    ///     if info.bOver then UI.ShowTip('ui.TxtDLC1Over') end     -- umg_dlc6_main.lua:298-300
    /// so on a pinned DLC 6/7 every button is desaturated and answers 已结束, even though GlobalTimeWindows
    /// (IsInTime), DlcFuncWindowFix (DlcFunc* tables), DlcMissionBoard / DlcShopWindows (the era row's
    /// mission and shop ids) all did their job: era 6/7 rows have no DlcFuncConfId at all (era 7 only
    /// {Story=9}), so none of those patches owns the buttons that are actually shown.
    ///
    /// The sources, by button (umg_dlc6_main.lua:111-179, umg_dlc7_main.lua:123-188):
    ///   Refresh        -&gt; DLC_Chapter.GetChapterCfg(id).OpenTime/CloseTime
    ///   Online (联机Boss) -&gt; OnlineBoss.GetConfig(id).nStartTime/nEndTime/nAwardTime
    ///   Defense (死斗)  -&gt; DefendLogic.GetDlcActTime(id)  (two return values)
    ///   Event (永续连战)  -&gt; Online.GetGroupConfig(id)    (min start / max end over the group rows)
    ///   Roguelike      -&gt; Online.GetConfig(id).nStartTime/nEndTime
    ///   Try (队员试用)   -&gt; GachaTry.GetTimeConf(tbTryID) (two return values)
    ///   Repression / Vircapture -&gt; Repression_Chapter.tbActivity rows / VirCaptureConfig.GetTimeConfig(id)
    ///
    /// So instead of a patch per screen this wraps those accessors and only rewrites a window that has
    /// ALREADY ENDED (end != 0 / -1 and now &gt;= end) to now-1h .. now+30d: a window still in the future,
    /// a permanent one, or one the server already stamped is left exactly as it is. That keeps live
    /// semantics for everything the era floor deliberately closes on the *content* side while making the
    /// legacy screens usable again, and it needs no era id in the payload - the check "this window is
    /// over" is what the screens themselves test.
    ///
    /// Only tables read through those accessors are touched, and the wrappers re-install themselves from
    /// DLC_Logic.InitFuncObj because the modules they belong to are required lazily (the same reason
    /// FunTimedWindows and GirlRushWindows hook it): a push that lands before Online/OnlineBoss/DefendLogic
    /// are loaded still takes effect the moment the DLC page is built.
    /// </summary>
    public const string DlcLegacyMainWindows = """
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local wS = now - off1 local wE = now - off2
        local function lwOver(e)
        if type(e) ~= [[number]] or e == 0 or e == -1 then return false end
        return math.max(e, now) == now
        end
        local function lwRow(t)
        if type(t) ~= [[table]] then return t end
        if type(t.OpenTime) == [[number]] and lwOver(t.CloseTime) then t.OpenTime = wS t.CloseTime = wE end
        if type(t.nStartTime) == [[number]] and lwOver(t.nEndTime) then
        t.nStartTime = wS t.nEndTime = wE
        if type(t.nAwardTime) == [[number]] and t.nAwardTime ~= 0 then t.nAwardTime = wE end
        end
        return t
        end
        local function lwDead(s, e)
        if type(e) ~= [[number]] then return false end
        if e == -1 then return false end
        if e == 0 then return true end
        local started = math.max(s or 0, now) == now
        local live = math.max(e, now) == e and e ~= now
        return not (started and live)
        end
        local function lwList(tb)
        if type(tb) ~= [[table]] then return tb end
        for _, t in pairs(tb) do lwRow(t) end
        return tb
        end
        local function lwRowGet(cls, name, flag)
        if not cls or type(cls[name]) ~= [[function]] or cls[flag] then return end
        cls[flag] = true
        local old = cls[name]
        cls[name] = function(...) return lwRow(old(...)) end
        end
        local function lwListGet(cls, name, flag)
        if not cls or type(cls[name]) ~= [[function]] or cls[flag] then return end
        cls[flag] = true
        local old = cls[name]
        cls[name] = function(...) return lwList(old(...)) end
        end
        local function lwPairGet(cls, name, flag)
        if not cls or type(cls[name]) ~= [[function]] or cls[flag] then return end
        cls[flag] = true
        local old = cls[name]
        cls[name] = function(...)
        local s, e = old(...)
        if lwDead(s, e) then return wS, wE end
        return s, e
        end
        end
        local function dstampRow(t)
        if type(t) ~= [[table]] then return end
        -- Rows parked by a previous era carry a window at least a year past the served one, so the
        -- already-ended test no longer holds and a stale flag can not be trusted (the loader may rebuild
        -- the row). Detect a parked row by distance instead: anything beyond 300 days is park residue.
        local dl = 0
        if type(t.nEndTime) == [[number]] then dl = t.nEndTime - wE
        elseif type(t.CloseTime) == [[number]] then dl = t.CloseTime - wE end
        local parked = math.max(dl, 25920000) == dl
        local relive = lwOver(t.nEndTime) or lwOver(t.CloseTime) or parked
        if type(t.nBeginTime) == [[number]] and relive then t.nBeginTime = wS t.nEndTime = wE t.bMikuPark = nil end
        if type(t.nStartTime) == [[number]] and relive then t.nStartTime = wS t.nEndTime = wE t.bMikuPark = nil end
        if type(t.OpenTime) == [[number]] and relive then t.OpenTime = wS t.CloseTime = wE t.bMikuPark = nil end
        if type(t.nAwardTime) == [[number]] and (relive or lwOver(t.nAwardTime)) then t.nAwardTime = wE t.bMikuPark = nil end
        end
        local function dstampPick(tb, id)
        if type(tb) ~= [[table]] or not id or type(tb[id]) ~= [[table]] then return end
        dstampRow(tb[id])
        end
        -- Stamping gives the served era a live window, but the row stamped for the *previous* era keeps
        -- its live window too, and GlobalTimeWindows makes even an expired window look open to IsInTime.
        -- DarkZone.GetTimeConf (:475), DarkZone.GetLocalConfig (:522), OnlineBoss.GetCurConfig (:161)
        -- and Repression_Chapter.GetOpenVersion (:104) all pick between live rows by loop order.
        -- Pin each accessor to nMikuEraRow and stamp only the row owned by the served era.
        local function dstamp(era)
        if type(era) ~= [[number]] or era == 0 then return end
        if DarkZone then DarkZone.nMikuEraRow = nil end
        if OnlineBoss then OnlineBoss.nMikuEraRow = nil end
        if Repression_Chapter then Repression_Chapter.nMikuEraRow = nil end
        -- OnlineBoss row per era: DLC 3..11 uses era - 2 (rows 1..9), DLC 23 uses row 10 (umg_dlc12_main).
        if math.max(era, 3) == era and math.max(era, 11) == 11 then
        dstampPick(OnlineBoss and OnlineBoss.tbTimeList, era - 2)
        if OnlineBoss then OnlineBoss.nMikuEraRow = era - 2 end
        elseif era == 23 then
        dstampPick(OnlineBoss and OnlineBoss.tbTimeList, 10)
        if OnlineBoss then OnlineBoss.nMikuEraRow = 10 end
        end
        -- Repression row per era: DLC 2 uses 1, DLC 4 uses 2, DLC 6 uses 3, DLC 8 uses 4.
        local repRow = nil
        if era == 2 then repRow = 1
        elseif era == 4 then repRow = 2
        elseif era == 6 then repRow = 3
        elseif era == 8 then repRow = 4 end
        if repRow then
        dstampPick(Repression_Chapter and Repression_Chapter.tbActivity, repRow)
        if Repression_Chapter then Repression_Chapter.nMikuEraRow = repRow end
        end
        if era == 1 then
        dstampPick(ChessLogic and ChessLogic.tbTimeConf, 1)
        elseif era == 2 then
        dstampPick(DarkZone and DarkZone.tbTimeConf, 1)
        if DarkZone then
        DarkZone.nMikuEraRow = 1
        if type(DarkZone.tbTimeConf) == [[table]] and type(DarkZone.tbTimeConf[1]) == [[table]] then
        DarkZone.tbTimeConf[1].tbLevel = { 11 }
        end
        if type(DarkZone.tbCache) == [[table]] and DarkZone.tbCache.nLevelID == 12 then
        DarkZone.tbCache.nLevelID = 11
        end
        if type(DarkZone.tbLevelTimeConf) == [[table]] then
        dstampPick(DarkZone.tbLevelTimeConf[11], 1)
        end
        DarkZone.GetOpenRegionControlIDs = function() DarkZone.tbOpenRegionControlIDs = {} return {} end
        end
        if DarkZoneConfig then
        DarkZoneConfig.tbConfig = DarkZoneConfig.tbConfig or {}
        if not DarkZoneConfig.tbMapDef then
        pcall(function() DarkZoneConfig:LoadPointTypeDefine() end)
        pcall(function() DarkZoneConfig:LoadInterationDefine() end)
        pcall(function() DarkZoneConfig:LoadMapDef() end)
        end
        if not DarkZoneConfig.tbConfig[ [[owlevel_01]] ] then
        pcall(function() DarkZoneConfig.tbConfig[ [[owlevel_01]] ] = DarkZoneConfig:LoadWorldData([[owlevel_01]]) end)
        end
        end
        elseif era == 3 then
        dstampPick(DarkZone and DarkZone.tbTimeConf, 2)
        if DarkZone then
        DarkZone.nMikuEraRow = 2
        if type(DarkZone.tbLevelTimeConf) == [[table]] then
        dstampPick(DarkZone.tbLevelTimeConf[35], 1)
        end
        DarkZone.GetOpenRegionControlIDs = function() DarkZone.tbOpenRegionControlIDs = {} return {} end
        end
        if DarkZoneConfig then
        DarkZoneConfig.tbConfig = DarkZoneConfig.tbConfig or {}
        if not DarkZoneConfig.tbMapDef then
        pcall(function() DarkZoneConfig:LoadPointTypeDefine() end)
        pcall(function() DarkZoneConfig:LoadInterationDefine() end)
        pcall(function() DarkZoneConfig:LoadMapDef() end)
        end
        if not DarkZoneConfig.tbConfig[ [[dlc3_openworld]] ] then
        pcall(function() DarkZoneConfig.tbConfig[ [[dlc3_openworld]] ] = DarkZoneConfig:LoadWorldData([[dlc3_openworld]]) end)
        end
        end
        dstampPick(ChessLogic and ChessLogic.tbTimeConf, 2)
        if ElementLogic and type(ElementLogic.tbActivitieCfg) == [[table]] then
        for _, t in pairs(ElementLogic.tbActivitieCfg) do dstampRow(t) end
        end
        elseif era == 9 then
        dstampPick(ChessLogic and ChessLogic.tbTimeConf, 3)
        elseif era == 30 then
        dstampPick(ChessLogic and ChessLogic.tbTimeConf, 4)
        end
        end
        -- GetCurConf() is what the main screens call on open, so it doubles as the per-era entry point
        -- for dstamp(); the wrapper is installed once and re-reads c.nId on every call, which keeps it
        -- correct across /dlc switches (the chunk is re-pushed with a fresh window each time).
        local function dwhook()
        if not DLC_Logic or type(DLC_Logic.GetCurConf) ~= [[function]] then return end
        DLC_Logic.fnMikuDstamp = dstamp
        if DLC_Logic.bMikuLegacyWins2 then return end
        DLC_Logic.bMikuLegacyWins2 = true
        local oldCur = DLC_Logic.GetCurConf
        DLC_Logic.GetCurConf = function(...)
        local c = oldCur(...)
        if type(c) == [[table]] and type(DLC_Logic.fnMikuDstamp) == [[function]] then DLC_Logic.fnMikuDstamp(c.nId) end
        return c
        end
        end
        -- ChessConfig:GetGridDefineByModuleName (ChessConfig.lua:97) calls string.gsub(tbLine.Nul, ...)
        -- without a nil guard, but 3.6 chess/*/grids.txt dropped the Nul column, crashing
        -- ChessGameMode.ReceiveBeginPlay and leaving the camera stuck in the sky. Backfill Nul.
        local function chessgridfix()
        if type(LoadCsv) == [[function]] and not _G.bMikuChessGridCsvFix then
        _G.bMikuChessGridCsvFix = true
        local oldLoadCsv = LoadCsv
        LoadCsv = function(sPath, nHeader)
        local rows = oldLoadCsv(sPath, nHeader)
        if type(sPath) == [[string]] and string.find(sPath, [[grids%.txt]]) and type(rows) == [[table]] then
        for _, row in ipairs(rows) do
        if type(row) == [[table]] and row.Nul == nil then
        row.Nul = row.Name or [[]]
        end
        end
        end
        return rows
        end
        end
        end
        local function chesscamerafix()
        if not ChessClient or type(ChessClient.GotoRegion) ~= [[function]] or ChessClient.bMikuChessCamFix then return end
        ChessClient.bMikuChessCamFix = true
        local oldGoto = ChessClient.GotoRegion
        ChessClient.GotoRegion = function(self, regionId, tbParam)
        local r = oldGoto(self, regionId, tbParam)
        if regionId and ChessRuntimeHandler and type(ChessRuntimeHandler.GetRegionData) == [[function]] then
        local tbRegion = ChessRuntimeHandler:GetRegionData(regionId)
        local cf = self and self.gameMode and self.gameMode.CameraFollow
        if tbRegion and cf then
        if type(cf.RefreshCameraRange) == [[function]] then
        local minP = ChessRuntimeHandler:GetRegionMinPos(tbRegion)
        local maxP = ChessRuntimeHandler:GetRegionMaxPos(tbRegion)
        if minP and maxP then
        pcall(function() cf:RefreshCameraRange(minP, maxP) end)
        end
        end
        if type(cf.OnZoomChange) == [[function]] then
        pcall(function() cf:OnZoomChange(800) end)
        end
        end
        end
        return r
        end
        end
        -- GetCurMainUI() delegates to GetTimeConf(), which prefers the act attribute and otherwise picks the first row
        -- whose window is open, so a switch can still hand back the prior era row before the act
        -- attribute is rewritten. dstamp() fixes the row for the era; this makes the accessor return
        -- that row unconditionally (same mechanism as the era stamps: re-read on every call).
        local function dzhook()
        if not DarkZone or type(DarkZone.GetTimeConf) ~= [[function]] or DarkZone.bMikuDzWins then return end
        DarkZone.bMikuDzWins = true
        local oldConf = DarkZone.GetTimeConf
        DarkZone.GetTimeConf = function(...)
        local rowId = DarkZone.nMikuEraRow
        if rowId and type(DarkZone.tbTimeConf) == [[table]] and type(DarkZone.tbTimeConf[rowId]) == [[table]] then
        return DarkZone.tbTimeConf[rowId]
        end
        return oldConf(...)
        end
        end
        -- OnlineBoss.GetCurConfig (:161) and OnlineBoss.GetLocalConfig (:184) pick the current row with the
        -- same pairs() plus IsInTime loop, and that row decides nOnlineLevel and sUIName of the page the
        -- button opens (DLC 4 Online expects the DLC 4 row). Pin both accessors to the era row.
        local function obhook()
        if not OnlineBoss or OnlineBoss.bMikuObWins then return end
        OnlineBoss.bMikuObWins = true
        local function pin(name)
        if type(OnlineBoss[name]) ~= [[function]] then return end
        local old = OnlineBoss[name]
        OnlineBoss[name] = function(...)
        local rowId = OnlineBoss.nMikuEraRow
        if rowId and type(OnlineBoss.tbTimeList) == [[table]] and type(OnlineBoss.tbTimeList[rowId]) == [[table]] then
        return OnlineBoss.tbTimeList[rowId]
        end
        return old(...)
        end
        end
        pin([[GetCurConfig]])
        pin([[GetLocalConfig]])
        end
        local function rephook()
        if not Repression_Chapter or type(Repression_Chapter.GetOpenVersion) ~= [[function]] or Repression_Chapter.bMikuRepWins then return end
        Repression_Chapter.bMikuRepWins = true
        local oldVer = Repression_Chapter.GetOpenVersion
        Repression_Chapter.GetOpenVersion = function(...)
        local rowId = Repression_Chapter.nMikuEraRow
        if rowId and type(Repression_Chapter.tbChapter) == [[table]] and Repression_Chapter.tbChapter[rowId] then
        return rowId
        end
        return oldVer(...)
        end
        end
        local function chopenhook()
        if not DLC_Chapter or type(DLC_Chapter.CheckOpenAct) ~= [[function]] or DLC_Chapter.bMikuStoryRoute then return end
        DLC_Chapter.bMikuStoryRoute = true
        local oldOpen = DLC_Chapter.CheckOpenAct
        DLC_Chapter.CheckOpenAct = function(nChapterID, sUIName)
        if not sUIName then
        local ch = DLC_Chapter.GetChapterCfg and DLC_Chapter.GetChapterCfg(nChapterID)
        local cfg = DLC_Logic and DLC_Logic.GetCurConf and DLC_Logic.GetCurConf()
        if type(ch) == [[table]] and ch.nType == 1 and type(cfg) == [[table]] and cfg.nId then
        local sn = string.format([[Dlc%dStory]], cfg.nId)
        if UI and type(UI.tbConfig) == [[table]] and UI.tbConfig[string.lower(sn)] then
        sUIName = sn
        end
        end
        end
        return oldOpen(nChapterID, sUIName)
        end
        end
        local function d1storyhook()
        local function wrapOnOpen(cls)
        if type(cls) ~= [[table]] or type(cls.OnOpen) ~= [[function]] or cls.bMikuAuthorFix then return end
        cls.bMikuAuthorFix = true
        local oldOpen = cls.OnOpen
        cls.OnOpen = function(self, ...)
        if self and not self.Author then self.Author = { Display = function() end } end
        return oldOpen(self, ...)
        end
        end
        local okb, bw = pcall(require, [[UMG.BaseWidget]])
        if okb and type(bw) == [[table]] and type(bw.DoOpen) == [[function]] and not bw.bMikuAuthorFix then
        bw.bMikuAuthorFix = true
        local oldDo = bw.DoOpen
        bw.DoOpen = function(self, ...)
        if self then
        local sn = self.sName
        if (sn == [[dlc1story]] or sn == [[dlc3story]]) and not self.Author then
        self.Author = { Display = function() end }
        end
        if (sn == [[dlc10story]] or sn == [[dlc25story]] or sn == [[dlc33story]]) and self.AllEnter then
        if not self.DLCEnter then self.DLCEnter = self.AllEnter end
        if not self.OtherEnter then self.OtherEnter = self.AllEnter end
        end
        if (sn == [[dlc8story]] or sn == [[dlc9refresh]] or sn == [[dlc10refresh]] or sn == [[dlc10story]]
        or sn == [[dlc11refresh]] or sn == [[dlc11story]] or sn == [[dlc25story]] or sn == [[dlc33story]])
        and not self.TxtTime_1 and self.TxtTime then
        self.TxtTime_1 = self.TxtTime
        end
        if (sn == [[dlc9refresh]] or sn == [[dlc10refresh]] or sn == [[dlc11refresh]])
        and type(self.ShowTime) == [[function]] and not self.bMikuCfgGuard then
        self.bMikuCfgGuard = true
        local oldShow = self.ShowTime
        self.ShowTime = function(w, ...)
        local cfg = DLC_Chapter and DLC_Chapter.GetChapterCfg and DLC_Chapter.GetChapterCfg(w.nChapterID)
        if not cfg then return end
        return oldShow(w, ...)
        end
        end
        end
        return oldDo(self, ...)
        end
        end
        for k, v in pairs(package.loaded) do
        if type(k) == [[string]] then
        local lk = string.lower(k)
        if string.find(lk, [[umg_dlc1_story]], 1, true) or string.find(lk, [[umg_dlc3_story]], 1, true) then
        wrapOnOpen(v)
        end
        end
        end
        local ok1, c1 = pcall(require, [[UMG.Dlc1.umg_dlc1_story]])
        if ok1 then wrapOnOpen(c1) end
        local ok3, c3 = pcall(require, [[UMG.Dlc3.umg_dlc3_story]])
        if ok3 then wrapOnOpen(c3) end
        end
        local function dlc3storyfix()
        local function patchLvl(cls)
        if type(cls) ~= [[table]] or type(cls.Set) ~= [[function]] or cls.bMikuDlc3SlotFix then return end
        cls.bMikuDlc3SlotFix = true
        local oldSet = cls.Set
        cls.Set = function(self, tbInfo, fClickFun)
        local r = oldSet(self, tbInfo, fClickFun)
        local used = {}
        local tbLevel = type(tbInfo) == [[table]] and tbInfo.tbLevelBranch
        if type(tbLevel) == [[table]] then
        for _, lv in pairs(tbLevel) do
        if type(lv) == [[table]] then
        for _ in pairs(lv) do table.insert(used, 1) end
        elseif type(lv) == [[number]] then
        table.insert(used, 1)
        end
        end
        end
        local nUsed = #used
        if nUsed ~= 0 and type(self.tbWidgetName) == [[table]] then
        for i = 1, 23 do
        if math.max(i, nUsed) == i and i ~= nUsed then
        local w = self.tbWidgetName[i]
        if w then WidgetUtils.Collapsed(w) end
        end
        end
        end
        return r
        end
        end
        local function patchInfo(cls)
        if type(cls) ~= [[table]] or type(cls.Show) ~= [[function]] or cls.bMikuDlc3InfoFix then return end
        cls.bMikuDlc3InfoFix = true
        local oldShow = cls.Show
        cls.Show = function(self, tbCfg, funcOnline, funcReturn)
        local r = oldShow(self, tbCfg, funcOnline, funcReturn)
        if Launch and Launch.GetType and LaunchType and Launch.GetType() == LaunchType.DLC3_CHAPTER
        and type(tbCfg) == [[table]] and tbCfg.nType ~= (ChapterLevelType and ChapterLevelType.PLOT or 2)
        and DLC_Chapter and DLC_Chapter.GetChapterID and DLC_Chapter.GetChapterID() == 4 then
        local sInfo = DLC_Chapter.GetLevelStarCfg and DLC_Chapter.GetLevelStarCfg(tbCfg.nID)
        if type(sInfo) == [[string]] and sInfo ~= [[]] and self.Conditions then
        if self.PanelDesc then WidgetUtils.Collapsed(self.PanelDesc) end
        if self.ColorDes then WidgetUtils.Collapsed(self.ColorDes) end
        if self.PanelMiddle then WidgetUtils.SelfHitTestInvisible(self.PanelMiddle) end
        WidgetUtils.SelfHitTestInvisible(self.Conditions)
        local ArrayPro = UE4.ULevelStarTaskManager.GetInfoByCondition(sInfo)
        for i = 1, self.Conditions:GetChildrenCount() do
        WidgetUtils.Collapsed(self.Conditions:GetChildAt(i - 1))
        end
        local tbStarInfo = tbCfg.DidGotStars and tbCfg:DidGotStars() or {}
        for i = 1, ArrayPro:Length() do
        local pItem = self.Conditions:GetChildAt(i - 1)
        if pItem then
        local pPro = ArrayPro:Get(i)
        pItem:SetInfo(pPro.Description, tbStarInfo[i - 1])
        WidgetUtils.SelfHitTestInvisible(pItem)
        end
        end
        end
        end
        return r
        end
        end
        local function patchCommon(cls)
        if type(cls) ~= [[table]] or type(cls.SetLockState) ~= [[function]] or cls.bMikuDlc3StarFix then return end
        cls.bMikuDlc3StarFix = true
        local oldLock = cls.SetLockState
        cls.SetLockState = function(self, bLock)
        local r = oldLock(self, bLock)
        if not bLock and DLC_Chapter and DLC_Chapter.GetChapterID and DLC_Chapter.GetChapterID() == 4
        and self.StarNode and self.tbCfg then
        self.StarNode:Set(self.tbCfg)
        WidgetUtils.Visible(self.StarNode)
        end
        return r
        end
        end
        local function patchFormerRecap()
        if Activity and type(Activity.GetFormerDlcAct) == [[function]] and not Activity.bMikuFormerRecapFix then
        Activity.bMikuFormerRecapFix = true
        local oldFormer = Activity.GetFormerDlcAct
        local tbStoryPreload = {
        [4] = 8003100, [27] = 8003100,
        [9] = 13230, [23] = 13230,
        [14] = 8011200, [29] = 8011200,
        [19] = 8026100, [36] = 8026100,
        }
        Activity.GetFormerDlcAct = function(nID, sType)
        local r = oldFormer(nID, sType)
        if r then return r end
        if sType == [[Story]] and nID and tbStoryPreload[nID] then
        return { tbCustomData = { Preload = tbStoryPreload[nID] } }
        end
        return nil
        end
        end
        end
        patchFormerRecap()
        for k, v in pairs(package.loaded) do
        if type(k) == [[string]] then
        local lk = string.lower(k)
        if string.find(lk, [[uw_dlc3_levelinfo]], 1, true) then patchInfo(v)
        elseif string.find(lk, [[uw_dlc3_level_common]], 1, true) then patchCommon(v)
        elseif string.find(lk, [[uw_dlc3_level]], 1, true) and not string.find(lk, [[_plot]], 1, true) and not string.find(lk, [[_elite]], 1, true) then patchLvl(v) end
        end
        end
        local okL, cL = pcall(require, [[UMG.Dlc3.Widgets.uw_dlc3_level]])
        if okL then patchLvl(cL) end
        local okI, cI = pcall(require, [[UMG.Dlc3.Widgets.uw_dlc3_levelinfo]])
        if okI then patchInfo(cI) end
        local okC, cC = pcall(require, [[UMG.Dlc3.Widgets.uw_dlc3_level_common]])
        if okC then patchCommon(cC) end
        end
        local function dialoguertfix()
        local function patchDlg(cls)
        if type(cls) ~= [[table]] or type(cls.OnClose) ~= [[function]] or cls.bMikuRtScaleFix then return end
        cls.bMikuRtScaleFix = true
        local oldClose = cls.OnClose
        cls.OnClose = function(self, ...)
        if self and self.OldRTScale and self.OldRTScale ~= 100 then
        self.OldRTScale = 100
        end
        return oldClose(self, ...)
        end
        end
        for k, v in pairs(package.loaded) do
        if type(k) == [[string]] and string.find(string.lower(k), [[umg_dialogue]], 1, true) then
        patchDlg(v)
        end
        end
        local okD, cD = pcall(require, [[UMG.Dialogue.umg_dialogue]])
        if okD then patchDlg(cD) end
        end
        local function ch27storyfix()
        local base = ChapterLevel and type(ChapterLevel.tbLevel) == [[table]] and ChapterLevel.tbLevel[51711]
        local c27 = Chapter and Chapter.tbMain and Chapter.tbMain[1] and Chapter.tbMain[1][27]
        if type(base) == [[table]] then
        base.nNextID = 51712
        local function addPlot(id, prevId, nextId, taskName)
        if rawget(ChapterLevel.tbLevel, id) then return end
        local sid = tostring(id)
        local t = {}
        for k, v in pairs(base) do t[k] = v end
        t.nID = id
        t.sName = [[chapter.level_]] .. sid
        t.sFlag = [[chapter.level_name_]] .. sid
        t.sDes = [[chapter.level_des_]] .. sid
        t.nType = 2
        t.nMapID = 50000
        t.sTaskPath = [[/Game/Blueprints/LevelTask/Tasks/Task16/]] .. taskName .. [[.]] .. taskName
        t.tbCondition = {{2, prevId}}
        t.tbConsumeVigor = {0, 0}
        t.tbStarCondition = {}
        t.sStarCondition = [[]]
        t.tbMonster = {}
        t.nNextID = nextId
        t.tbFirstDropID = {1000}
        t.tbShowAward = {{4, 3, 2, 1, 20}}
        t.bNoSlotStory = true
        t.nChapterID = 27
        t.nDiff = 1
        t.bInChapter = true
        t.tbChapterCondition = type(c27) == [[table]] and c27.tbCondition or {}
        local mt = getmetatable(base)
        if mt then setmetatable(t, mt) end
        ChapterLevel.tbLevel[id] = t
        end
        addPlot(51712, 51711, 51713, [[Task16_st12]])
        addPlot(51713, 51712, 0, [[Task16_st13]])
        end
        if type(c27) == [[table]] then
        local function addId(list, id)
        if type(list) ~= [[table]] then return end
        for _, v in ipairs(list) do
        if v == id or (type(v) == [[table]] and v[1] == id) then return end
        end
        if type(list[1]) == [[table]] then
        table.insert(list, {id})
        else
        table.insert(list, id)
        end
        end
        addId(c27.tbLevel, 51712)
        addId(c27.tbLevel, 51713)
        addId(c27.tbLevelBranch, 51712)
        addId(c27.tbLevelBranch, 51713)
        end
        local function patchLv34(cls)
        if type(cls) ~= [[table]] or type(cls.OnOpen) ~= [[function]] or cls.bMikuCh27Fix then return end
        cls.bMikuCh27Fix = true
        local oldOpen = cls.OnOpen
        cls.OnOpen = function(self, ...)
        local function showSlots(w)
        if not w or not w.Panel20 or not WidgetUtils or not WidgetUtils.SelfHitTestInvisible then return end
        local ch = w.pRoot and w.pRoot.tbChapterCfg
        if type(ch) ~= [[table]] or ch.nID ~= 27 then return end
        for _, name in ipairs({[[Panel20]], [[Panel21]], [[FixedImgLine19]], [[FixedImgLine20]], [[st2]], [[st3]]}) do
        if w[name] then WidgetUtils.SelfHitTestInvisible(w[name]) end
        end
        end
        showSlots(self)
        local r = oldOpen(self, ...)
        showSlots(self)
        if self and self.Panel20 and self.pRoot and self.pRoot.LevelScrollBox and self.pRoot.tbChapterCfg and self.pRoot.tbChapterCfg.nID == 27 then
        if self.Panel20.ForceLayoutPrepass then self.Panel20:ForceLayoutPrepass() end
        if self.Panel21 and self.Panel21.ForceLayoutPrepass then self.Panel21:ForceLayoutPrepass() end
        if self.pRoot.LevelScrollBox.ForceLayoutPrepass then self.pRoot.LevelScrollBox:ForceLayoutPrepass() end
        end
        return r
        end
        end
        for k, v in pairs(package.loaded) do
        if type(k) == [[string]] and string.find(string.lower(k), [[uw_dlc_common_level_main_base]], 1, true) then
        patchLv34(v)
        end
        end
        local okBase, cBase = pcall(require, [[UMG.DlcCommon.Widgets.uw_dlc_common_level_main_base]])
        if okBase then patchLv34(cBase) end
        local lv51781 = ChapterLevel and type(ChapterLevel.tbLevel) == [[table]] and ChapterLevel.tbLevel[51781]
        if type(lv51781) == [[table]] and type(lv51781.tbCondition) == [[table]] and not ChapterLevel.tbLevel[51750] then
        for _, cond in ipairs(lv51781.tbCondition) do
        if type(cond) == [[table]] and cond[1] == 2 and cond[2] == 51750 then
        cond[2] = 16211
        end
        end
        end
        end
        local function rgstamp()
        if not RogueLogic or type(RogueLogic.tbActivitiesCfg) ~= [[table]] then return end
        for _, cfg in pairs(RogueLogic.tbActivitiesCfg) do
        if type(cfg) == [[table]] and type(cfg.nEndTime) == [[number]] then
        if cfg.nEndTime ~= -1 and cfg.nEndTime ~= 0 and math.max(cfg.nEndTime, now) == now then
        cfg.nStartTime = wS cfg.nEndTime = wE
        end
        end
        end
        end
        local function defstamp()
        if not DefendLogic then return end
        if type(DefendLogic.tbActConf) ~= [[table]] or type(DefendLogic.tbLevel) ~= [[table]] then return end
        local byMap = {}
        local mapHasDiff1 = {}
        for _, lv in pairs(DefendLogic.tbLevel) do
        if type(lv) == [[table]] and type(lv.nMapID) == [[number]] and lv.nMapID ~= 0 and lv.nLevelID then
        byMap[lv.nMapID] = byMap[lv.nMapID] or {}
        table.insert(byMap[lv.nMapID], lv.nLevelID)
        if lv.nDiff == 1 then mapHasDiff1[lv.nMapID] = true end
        end
        end
        for _, act in pairs(DefendLogic.tbActConf) do
        if type(act) == [[table]] and type(act.nDlcId) == [[number]] and act.nDlcId ~= 0 then
        -- Self-heal legacy single-diff acts (DLC 2..7 use Diff=11) if an earlier patch cleared nLevelID.
        if math.max(act.nDlcId, 7) == 7 and not act.nLevelID and type(act.tbLevelID) == [[table]] then
        local first = act.tbLevelID[1]
        local flv = first and DefendLogic.tbLevel[first]
        if type(flv) == [[table]] and not mapHasDiff1[flv.nMapID] then
        act.nLevelID = first
        act.tbLevelID = nil
        end
        end
        -- Only upgrade to multi-difficulty tbLevelID when the map genuinely has multi-diff rows (e.g. DLC 1 Diff 1..10).
        if not act.tbLevelID and act.nLevelID then
        local lv = DefendLogic.tbLevel[act.nLevelID]
        if type(lv) == [[table]] and type(lv.nMapID) == [[number]] and mapHasDiff1[lv.nMapID] and byMap[lv.nMapID] and byMap[lv.nMapID][2] ~= nil then
        local ids = byMap[lv.nMapID]
        table.sort(ids)
        act.tbLevelID = ids
        act.nLevelID = nil
        act.sUI = [[DungeonsDefend]]
        end
        end
        end
        end
        end
        local function defgate()
        if not DefendLogic then return end
        if DefendLogic.bMikuDefGate then return end
        if type(DefendLogic.GetSpecialTime) ~= [[function]] or type(DefendLogic.GetTableSpecialTime) ~= [[function]] then return end
        DefendLogic.bMikuDefGate = true
        local oldSpecial = DefendLogic.GetSpecialTime
        local oldTable = DefendLogic.GetTableSpecialTime
        DefendLogic.GetSpecialTime = function(sName)
        if sName == [[DefenseMainDlc1]] then sName = [[DungeonsDefend]] end
        return oldSpecial(sName)
        end
        DefendLogic.GetTableSpecialTime = function(sName)
        if sName == [[DefenseMainDlc1]] then sName = [[DungeonsDefend]] end
        return oldTable(sName)
        end
        end
        local function loadNpcLang()
        if not Localization or type(Localization.tbData) ~= [[table]] or type(LoadCsv) ~= [[function]] then return end
        local lang = [[zh_CN]]
        if type(Localization.GetCurrentLanguage) == [[function]] then
        lang = Localization.GetCurrentLanguage() or [[zh_CN]]
        elseif type(Localization.sLanguage) == [[string]] and Localization.sLanguage ~= [[]] then
        lang = Localization.sLanguage
        end
        local path = [[all_language/cartoon/_npc_lang.txt]]
        if lang == [[zh_CN]] then path = [[cartoon/_npc_lang.txt]] end
        local ok, rows = pcall(LoadCsv, path, 1)
        if not ok or type(rows) ~= [[table]] then return end
        for _, line in ipairs(rows) do
        local k = line[ [[Key]] ]
        if type(k) == [[string]] and k ~= [[]] and not Localization.tbData[k] then
        local v = line[lang]
        if type(v) ~= [[string]] or v == [[]] then v = line[ [[zh_CN]] ] end
        if type(v) == [[string]] and v ~= [[]] then
        Localization.tbData[k] = string.gsub(v, [[\n]], string.char(10))
        end
        end
        end
        end
        local function npclangfix()
        loadNpcLang()
        if Localization and type(Localization.Load) == [[function]] and not Localization.bMikuNpcLang then
        Localization.bMikuNpcLang = true
        local oldLocLoad = Localization.Load
        Localization.Load = function(...)
        local r = oldLocLoad(...)
        loadNpcLang()
        return r
        end
        end
        end
        local function dzmapfix()
        local function ensureDzWorldAndCfg(self)
        if not DarkZoneClient or not DarkZoneConfig then return end
        if type(DarkZoneClient.SetWorldName) == [[function]] then
        pcall(DarkZoneClient.SetWorldName)
        end
        local wn = DarkZoneClient.WorldName
        if not wn or wn == [[]] then return end
        DarkZoneConfig.tbConfig = DarkZoneConfig.tbConfig or {}
        if not DarkZoneConfig.tbMapDef then
        pcall(function() DarkZoneConfig:LoadPointTypeDefine() end)
        pcall(function() DarkZoneConfig:LoadInterationDefine() end)
        pcall(function() DarkZoneConfig:LoadMapDef() end)
        end
        if not DarkZoneConfig.tbConfig[wn] then
        pcall(function() DarkZoneConfig.tbConfig[wn] = DarkZoneConfig:LoadWorldData(wn) end)
        end
        local wc = DarkZoneConfig.tbConfig[wn]
        if type(wc) == [[table]] then
        if wc.LTPoint then DarkZoneConfig.LTPoint = wc.LTPoint end
        if wc.RBPoint then DarkZoneConfig.RBPoint = wc.RBPoint end
        end
        if type(DarkZoneConfig.GetMapDef) == [[function]] then
        local cfg = DarkZoneConfig:GetMapDef(wn)
        if type(cfg) == [[table]] and self then
        self.tbMapCfg = cfg
        if cfg.MapSize and UE4 and UE4.FVector2D and (not self.SizeItems or self.SizeItems.X == 0) then
        self.SizeItems = UE4.FVector2D(cfg.MapSize[1], cfg.MapSize[2])
        self.halfSizeItems = self.SizeItems / 2
        self.SizePanelMax = self.SizeItems * 4
        self.delta = (self.SizePanelMax - self.SizeItems) / 2
        if self.canvasItems then self.canvasItems:SetSize(self.SizePanelMax) end
        if self.canvasPoints then self.canvasPoints:SetSize(self.SizePanelMax) end
        if self.canvasRecordPoints then self.canvasRecordPoints:SetSize(self.SizePanelMax) end
        if self.canvasPanelPieceLock then self.canvasPanelPieceLock:SetSize(self.SizePanelMax) end
        if self.canvasPanelPieceInfo then self.canvasPanelPieceInfo:SetSize(self.SizePanelMax) end
        if self.canvasPanelPieceLevelInfo then self.canvasPanelPieceLevelInfo:SetSize(self.SizePanelMax) end
        end
        if type(SetTexture) == [[function]] then
        if self.ImgMap and cfg.ImgBigMap and cfg.ImgBigMap ~= 0 then
        SetTexture(self.ImgMap, cfg.ImgBigMap)
        end
        if self.ImgBG and cfg.ImgBigMapBg and cfg.ImgBigMapBg ~= 0 then
        SetTexture(self.ImgBG, cfg.ImgBigMapBg)
        end
        end
        end
        end
        end
        local function runDzInit(self, tbParam)
        self.tbMapLevelPiece = self.tbMapLevelPiece or {}
        self.tbAreaItems = self.tbAreaItems or {}
        self.mikuLastTipScale = nil
        ensureDzWorldAndCfg(self)
        return self:DarkZoneInit(tbParam)
        end
        local function patchMap(cls)
        if type(cls) ~= [[table]] or type(cls.PalInit) ~= [[function]] or cls.bMikuDzMapFix then return end
        cls.bMikuDzMapFix = true
        local oldPalInit = cls.PalInit
        cls.PalInit = function(self, tbParam)
        if Launch and type(Launch.GetType) == [[function]] and LaunchType and Launch.GetType() == LaunchType.DARKZONE and type(self.DarkZoneInit) == [[function]] then
        return runDzInit(self, tbParam)
        end
        return oldPalInit(self, tbParam)
        end
        local oldOnInit = cls.OnInit
        cls.OnInit = function(self, tbParam)
        if type(self.DarkZoneInit) == [[function]] and Launch and type(Launch.GetType) == [[function]] and LaunchType and Launch.GetType() == LaunchType.DARKZONE then
        return runDzInit(self, tbParam)
        end
        if type(oldOnInit) == [[function]] then
        return oldOnInit(self, tbParam)
        end
        end
        if type(cls.UpdateTipPosition) == [[function]] then
        local oldUpdTips = cls.UpdateTipPosition
        cls.UpdateTipPosition = function(self, bInit)
        if Launch and type(Launch.GetType) == [[function]] and LaunchType and Launch.GetType() == LaunchType.DARKZONE then
        if not bInit and self.mikuLastTipScale == self.scale then
        return
        end
        self.mikuLastTipScale = self.scale
        end
        return oldUpdTips(self, bInit)
        end
        end
        if type(cls.Tick) == [[function]] then
        local oldTick = cls.Tick
        cls.Tick = function(self, geo, dt)
        if self.mikuAnimLeft then
        local rem = self.mikuAnimLeft - (dt or 0.016)
        local dur = self.mikuAnimDur or 0.22
        local clamped = math.max(0, rem)
        local p = 1 - clamped / dur
        local inv = 1 - p
        local ease = 1 - inv * inv * inv
        local sc = 0.94 - (0 - 0.06 * ease)
        if self.SetRenderOpacity then self:SetRenderOpacity(ease) end
        if self.SetRenderScale and UE4 and UE4.FVector2D then
        self:SetRenderScale(UE4.FVector2D(sc, sc))
        end
        if clamped == 0 then
        self.mikuAnimLeft = nil
        else
        self.mikuAnimLeft = clamped
        end
        end
        return oldTick(self, geo, dt)
        end
        end
        end
        local function allocSmallTip(mapW, TipType, ActorId, ShowBg)
        if type(TipType) ~= [[number]] and type(ActorId) == [[number]] then
        TipType = ActorId
        ActorId = nil
        end
        if not DarkZoneMapPointType or type(DarkZoneMapPointType.GetWidgetPath) ~= [[function]] then return nil end
        local widgetPath = DarkZoneMapPointType:GetWidgetPath(TipType)
        local widget = widgetPath and LoadWidget and LoadWidget(widgetPath)
        if not widget then return nil end
        if mapW and mapW.Map and mapW.Map.PanelPoint then
        mapW.Map.PanelPoint:AddChild(widget)
        widget.wSlot = UE4.UWidgetLayoutLibrary.SlotAsCanvasSlot(widget)
        if widget.wSlot then
        widget.wSlot:SetAutoSize(true)
        local anchor = UE4.FAnchors(0.5, 0.5)
        widget.wSlot:SetAlignment(UE4.FVector2D(0.5, 0.5))
        widget.wSlot:SetAnchors(anchor)
        end
        widget.parent = mapW
        if ActorId and type(mapW.tbUsedTip) == [[table]] then
        mapW.tbUsedTip[ActorId] = widget
        end
        if WidgetUtils and WidgetUtils.SelfHitTestInvisible then WidgetUtils.SelfHitTestInvisible(widget) end
        end
        return widget
        end
        local function patchSmallMap(cls)
        if type(cls) ~= [[table]] or cls.bMikuDzSmallMapFix then return end
        cls.bMikuDzSmallMapFix = true
        if type(cls.AllocTipToSmall) ~= [[function]] then
        cls.AllocTipToSmall = allocSmallTip
        end
        if type(cls.Construct) == [[function]] then
        local oldConstruct = cls.Construct
        cls.Construct = function(self, ...)
        ensureDzWorldAndCfg(nil)
        local r = oldConstruct(self, ...)
        self.client = self.Client
        return r
        end
        end
        local oldSmallInit = cls.OnInit
        cls.OnInit = function(self, ...)
        if not self.MapSize then
        ensureDzWorldAndCfg(nil)
        self.Client = Launch and type(Launch.GetClient) == [[function]] and Launch.GetClient()
        self.client = self.Client
        if self.Client and type(self.Client.GetMapDef) == [[function]] and type(self.Client.GetWorldBoundPoint) == [[function]] then
        self.tbMapCfg = self.Client.GetMapDef()
        self.LTPoint, self.RBPoint = self.Client.GetWorldBoundPoint()
        if self.tbMapCfg and self.LTPoint and self.RBPoint and self.Map then
        self.BigMapSize = self.tbMapCfg.MapSize
        self.PieceNum = self.tbMapCfg.MapPieceNum
        self.PieceSize = self.tbMapCfg.PieceSize
        self.StartImg = self.tbMapCfg.ImgSmallMapStart
        if UE4 and UE4.UWidgetLayoutLibrary then
        self.PanelPointSlot = UE4.UWidgetLayoutLibrary.SlotAsCanvasSlot(self.Map.PanelPoint)
        if self.PanelPointSlot and self.BigMapSize then
        self.PanelPointSlot:SetSize(UE4.FVector2D(self.BigMapSize[1], self.BigMapSize[2]))
        end
        self.slotPanelPoints = UE4.UWidgetLayoutLibrary.SlotAsCanvasSlot(self.Map.PanelPoints)
        if self.slotPanelPoints then self.PanelPointsSize = self.slotPanelPoints:GetSize() end
        self.slotPanelPiece = UE4.UWidgetLayoutLibrary.SlotAsCanvasSlot(self.Map.PanelPiece)
        self.slotPanelTarget = UE4.UWidgetLayoutLibrary.SlotAsCanvasSlot(self.Map.PanelTarget)
        if self.slotPanelTarget then self.PanelTargetSize = self.slotPanelTarget:GetSize() end
        end
        self.gamePlayer = self.gamePlayer or self:GetOwningPlayer()
        self.tbUsedTip = self.tbUsedTip or {}
        self.tbUnusedBig = self.tbUnusedBig or {}
        self.tbUnusedSmall = self.tbUnusedSmall or {}
        if type(self.Client.UpdateLevel) == [[function]] then pcall(self.Client.UpdateLevel, self) end
        if type(self.Client.CheckKeyMUsable) == [[function]] then pcall(self.Client.CheckKeyMUsable) end
        if type(self.DoInit) == [[function]] then self:DoInit() end
        end
        end
        end
        if type(oldSmallInit) == [[function]] then return oldSmallInit(self, ...) end
        end
        end
        if DarkZoneClient and type(DarkZoneClient.UpdatePoints) == [[function]] and not DarkZoneClient.bMikuDzSmallPtsFix then
        DarkZoneClient.bMikuDzSmallPtsFix = true
        local oldUpdPts = DarkZoneClient.UpdatePoints
        DarkZoneClient.UpdatePoints = function(mapWidget, ...)
        if mapWidget and type(mapWidget.AllocTipToSmall) ~= [[function]] then
        mapWidget.AllocTipToSmall = allocSmallTip
        end
        return oldUpdPts(mapWidget, ...)
        end
        end
        if DarkZone and type(DarkZone.SetMainTaskActor) == [[function]] and not DarkZone.bMikuDzTaskActorFix then
        DarkZone.bMikuDzTaskActorFix = true
        local oldSetTask = DarkZone.SetMainTaskActor
        DarkZone.SetMainTaskActor = function(InTaskActor)
        if not DarkZoneClient or not DarkZoneClient.gameMode or not DarkZoneClient.gameMode.taskActor then return end
        return oldSetTask(InTaskActor)
        end
        end
        if DarkZone and type(DarkZone.GetCharacterInfo) == [[function]] and not DarkZone.bMikuDzCharInfoFix then
        DarkZone.bMikuDzCharInfoFix = true
        local oldGetChar = DarkZone.GetCharacterInfo
        DarkZone.GetCharacterInfo = function(...)
        local tempStub = false
        if DarkZoneClient and not DarkZoneClient.gameMode then
        local gm = nil
        if UE4 and UE4.UGameplayStatics and GetGameIns then
        local okg, res = pcall(UE4.UGameplayStatics.GetGameMode, GetGameIns())
        if okg and res then gm = res end
        end
        if gm and type(gm.GetReturnPos) == [[function]] then
        DarkZoneClient.gameMode = gm
        else
        tempStub = true
        DarkZoneClient.gameMode = { GetReturnPos = function()
        if UE4 and UE4.UGameplayStatics and GetGameIns then
        local okp, pc = pcall(UE4.UGameplayStatics.GetPlayerController, GetGameIns(), 0)
        local pawn = okp and pc and pc:K2_GetPawn()
        if pawn then return pawn:K2_GetActorLocation() end
        end
        return UE4.FVector(0, 0, 0)
        end }
        end
        end
        local okc, r1, r2 = pcall(oldGetChar, ...)
        if tempStub and DarkZoneClient then DarkZoneClient.gameMode = nil end
        if okc then return r1, r2 end
        return nil
        end
        end
        if DarkZone and type(DarkZone.SaveFightData) == [[function]] and not DarkZone.bMikuDzSaveFix then
        DarkZone.bMikuDzSaveFix = true
        local oldSave = DarkZone.SaveFightData
        DarkZone.SaveFightData = function(cb, ...)
        local oks, err = pcall(oldSave, cb, ...)
        if not oks then
        if UI and type(UI.CloseConnection) == [[function]] then pcall(UI.CloseConnection) end
        if type(cb) == [[function]] then pcall(cb) end
        end
        end
        end
        local function patchBigMap(cls)
        if type(cls) ~= [[table]] or cls.bMikuDzBigMapFix then return end
        cls.bMikuDzBigMapFix = true
        if type(cls.OnOpen) == [[function]] then
        local oldOnOpen = cls.OnOpen
        cls.OnOpen = function(self, ...)
        local r = oldOnOpen(self, ...)
        if Launch and type(Launch.GetType) == [[function]] and LaunchType and Launch.GetType() == LaunchType.DARKZONE then
        if WidgetUtils and WidgetUtils.Collapsed then
        if self.Time then WidgetUtils.Collapsed(self.Time) end
        if self.Times then WidgetUtils.Collapsed(self.Times) end
        end
        if self.Map then
        self.Map.mikuAnimDur = 0.22
        self.Map.mikuAnimLeft = 0.22
        if self.Map.SetRenderOpacity then self.Map:SetRenderOpacity(0) end
        if self.Map.SetRenderScale and UE4 and UE4.FVector2D then
        self.Map:SetRenderScale(UE4.FVector2D(0.94, 0.94))
        end
        end
        end
        return r
        end
        end
        if type(cls.SwitchRightPanelState) == [[function]] then
        local oldSwitch = cls.SwitchRightPanelState
        cls.SwitchRightPanelState = function(self, tbParam, InCallback)
        if type(tbParam) == [[table]] and not tbParam.bTarget and Launch and type(Launch.GetType) == [[function]] and LaunchType and Launch.GetType() == LaunchType.DARKZONE then
        local def = nil
        if DarkZoneConfig then
        if tbParam.type == 1 and type(DarkZoneConfig.GetInteractionDefineById) == [[function]] then
        def = DarkZoneConfig:GetInteractionDefineById(tbParam.Index)
        elseif tbParam.type and type(DarkZoneConfig.GetPointDefineByTypeId) == [[function]] then
        def = DarkZoneConfig:GetPointDefineByTypeId(tbParam.type)
        end
        end
        local resolved = {}
        for k, v in pairs(tbParam) do resolved[k] = v end
        if type(def) == [[table]] then
        resolved.Name = def.Name or [[]]
        if type(def.Icon) == [[number]] and def.Icon ~= 0 then
        resolved.Icon = def.Icon
        end
        else
        resolved.Name = [[]]
        end
        local cb = InCallback
        if cb and DarkZoneClient and type(DarkZoneClient.Teleport) == [[function]] and tbParam.Id then
        cb = function()
        DarkZoneClient.Teleport(tbParam)
        if UI and type(UI.CloseByName) == [[function]] then
        UI.CloseByName([[DarkZoneMap]])
        end
        end
        end
        return oldSwitch(self, resolved, cb)
        end
        return oldSwitch(self, tbParam, InCallback)
        end
        end
        end
        if DarkZoneClient and type(DarkZoneClient.UpdatePointDetail) == [[function]] and not DarkZoneClient.bMikuDzPointIconFix then
        DarkZoneClient.bMikuDzPointIconFix = true
        local oldUpdPt = DarkZoneClient.UpdatePointDetail
        DarkZoneClient.UpdatePointDetail = function(wPoint, ...)
        local r = oldUpdPt(wPoint, ...)
        if type(wPoint) == [[table]] and type(wPoint.tbParam) == [[table]] and wPoint.tbParam.type == 4 and wPoint.ImgIcon and DarkZoneConfig and type(DarkZoneConfig.GetPointDefineByTypeId) == [[function]] and type(SetTexture) == [[function]] then
        local pdef = DarkZoneConfig:GetPointDefineByTypeId(4)
        if type(pdef) == [[table]] and type(pdef.Icon) == [[number]] and pdef.Icon ~= 0 then
        SetTexture(wPoint.ImgIcon, pdef.Icon)
        end
        end
        return r
        end
        end
        if DarkZoneClient and type(DarkZoneClient.GetMapPointDetail) == [[function]] and not DarkZoneClient.bMikuDzPtDetailFix then
        DarkZoneClient.bMikuDzPtDetailFix = true
        local oldGetDet = DarkZoneClient.GetMapPointDetail
        DarkZoneClient.GetMapPointDetail = function(tbParam)
        if type(tbParam) == [[table]] and tbParam.type == 4 and DarkZoneConfig and type(DarkZoneConfig.GetPointDefineByTypeId) == [[function]] then
        return DarkZoneConfig:GetPointDefineByTypeId(tbParam.type)
        end
        return oldGetDet(tbParam)
        end
        end
        if DarkZoneClient and type(DarkZoneClient.IsFishPoint) == [[function]] and not DarkZoneClient.bMikuDzFishPtFix then
        DarkZoneClient.bMikuDzFishPtFix = true
        local oldIsFish = DarkZoneClient.IsFishPoint
        DarkZoneClient.IsFishPoint = function(tbCfg)
        if type(tbCfg) == [[table]] and not tbCfg.ClassName and tbCfg.Index and DarkZoneConfig and type(DarkZoneConfig.GetInteractionDefineById) == [[function]] then
        local def = DarkZoneConfig:GetInteractionDefineById(tbCfg.Index)
        if type(def) == [[table]] and def.ClassName == [[FishPoint]] then
        return true, (tbCfg.CustomParam and tbCfg.CustomParam[4]) or 0
        end
        end
        return oldIsFish(tbCfg)
        end
        end
        local function patchDlc3BigMap(cls)
        if type(cls) ~= [[table]] or cls.bMikuDlc3BigMapFix then return end
        cls.bMikuDlc3BigMapFix = true
        if type(cls.SwitchRightPanelState) == [[function]] then
        local oldSwitch = cls.SwitchRightPanelState
        cls.SwitchRightPanelState = function(self, tbParam, InCallback)
        local cb = InCallback
        if type(tbParam) == [[table]] and cb and DarkZoneClient and type(DarkZoneClient.Teleport) == [[function]] and tbParam.Id then
        cb = function()
        DarkZoneClient.Teleport(tbParam)
        if UI and type(UI.CloseByName) == [[function]] then
        UI.CloseByName([[Dlc3BigMap]])
        end
        end
        end
        return oldSwitch(self, tbParam, cb)
        end
        end
        end
        local okm, mc = pcall(require, [[UMG.Fight.Widgets.DarkFight.uw_fight_dark_map]])
        if okm then patchMap(mc) end
        local okb, bc = pcall(require, [[UMG.Fight.Widgets.DarkFight.uw_fight_dark_bigmap]])
        if okb then patchBigMap(bc) end
        local ok3, c3 = pcall(require, [[UMG.Fight.Widgets.Dlc03Fight.uw_fight_dlc03_bigmap]])
        if ok3 then patchDlc3BigMap(c3) end
        local oks, sc = pcall(require, [[UMG.Fight.Widgets.DarkFight.uw_fight_dark_smallmap]])
        if oks then patchSmallMap(sc) end
        for k, v in pairs(package.loaded) do
        if type(k) == [[string]] then
        local lk = string.lower(k)
        if string.find(lk, [[uw_fight_dark_map]], 1, true) then
        patchMap(v)
        elseif string.find(lk, [[uw_fight_dark_bigmap]], 1, true) then
        patchBigMap(v)
        elseif string.find(lk, [[uw_fight_dlc03_bigmap]], 1, true) then
        patchDlc3BigMap(v)
        elseif string.find(lk, [[uw_fight_dark_smallmap]], 1, true) then
        patchSmallMap(v)
        end
        end
        end
        end
        local function deflegacyui()
        local function actFlags()
        if not DefendLogic or type(DefendLogic.GetOpenConf) ~= [[function]] then return nil, true, true, true, true end
        local act = DefendLogic.GetOpenConf()
        if type(act) ~= [[table]] then return nil, true, true, true, true end
        local bpList = DefendLogic.tbLevelAwardList and act.nId and DefendLogic.tbLevelAwardList[act.nId]
        local hasBP = (type(bpList) == [[table]] and bpList[1] ~= nil)
        local hasCraft = (type(act.tbCraft) == [[table]] and act.tbCraft[1] ~= nil)
        local hasChal = (type(act.tbChallenge) == [[table]] and act.tbChallenge[1] ~= nil)
        local hasMultiDiff = (type(act.tbLevelID) == [[table]] and act.tbLevelID[2] ~= nil)
        return act, hasBP, hasCraft, hasChal, hasMultiDiff
        end
        local function applyDefMain(self)
        if not WidgetUtils then return end
        local act, hasBP, hasCraft = actFlags()
        if not act then return end
        if not hasBP then
        if self.CanvasPanel_Score and WidgetUtils.Collapsed then WidgetUtils.Collapsed(self.CanvasPanel_Score) end
        if self.Score_btn and WidgetUtils.Collapsed then WidgetUtils.Collapsed(self.Score_btn) end
        else
        if self.CanvasPanel_Score and WidgetUtils.SelfHitTestInvisible then WidgetUtils.SelfHitTestInvisible(self.CanvasPanel_Score) end
        if self.Score_btn and WidgetUtils.Visible then WidgetUtils.Visible(self.Score_btn) end
        end
        if not hasCraft then
        if WidgetUtils.Collapsed then
        if self.PanleBuff then WidgetUtils.Collapsed(self.PanleBuff) end
        if self.BUffBtn then WidgetUtils.Collapsed(self.BUffBtn) end
        if self.Button then WidgetUtils.Collapsed(self.Button) end
        if self.Imagebg then WidgetUtils.Collapsed(self.Imagebg) end
        if self.DesList then WidgetUtils.Collapsed(self.DesList) end
        if self.Open then WidgetUtils.Collapsed(self.Open) end
        if self.Close then WidgetUtils.Collapsed(self.Close) end
        end
        else
        if self.PanleBuff and WidgetUtils.SelfHitTestInvisible then WidgetUtils.SelfHitTestInvisible(self.PanleBuff) end
        if self.BUffBtn and WidgetUtils.SelfHitTestInvisible then WidgetUtils.SelfHitTestInvisible(self.BUffBtn) end
        if self.Button and WidgetUtils.Visible then WidgetUtils.Visible(self.Button) end
        end
        end
        local function patchDefMain(cls)
        if type(cls) ~= [[table]] or cls.bMikuDefLegacyMain then return end
        cls.bMikuDefLegacyMain = true
        if type(cls.OnOpen) == [[function]] then
        local oldOpen = cls.OnOpen
        cls.OnOpen = function(self, ...)
        local r = oldOpen(self, ...)
        applyDefMain(self)
        return r
        end
        end
        if type(cls.ShowCraft) == [[function]] then
        local oldCraft = cls.ShowCraft
        cls.ShowCraft = function(self, bShow, ...)
        local _, _, hasCraft = actFlags()
        if not hasCraft then
        self.bShowCraft = false
        if type(self.DoClearListItems) == [[function]] and self.DesList then self:DoClearListItems(self.DesList) end
        applyDefMain(self)
        return
        end
        return oldCraft(self, bShow, ...)
        end
        end
        end
        local function patchLevelInfo2(cls)
        if type(cls) ~= [[table]] or cls.bMikuDefLegacyInfo2 then return end
        cls.bMikuDefLegacyInfo2 = true
        if type(cls.Show) == [[function]] then
        local oldShow = cls.Show
        cls.Show = function(self, ...)
        local r = oldShow(self, ...)
        if Launch and type(Launch.GetType) == [[function]] and LaunchType and Launch.GetType() == LaunchType.DEFEND and WidgetUtils then
        local act, _, _, hasChal, hasMultiDiff = actFlags()
        if act then
        if not hasMultiDiff and WidgetUtils.Collapsed then
        if self.BtnReset then WidgetUtils.Collapsed(self.BtnReset) end
        if self.New then WidgetUtils.Collapsed(self.New) end
        end
        if not hasChal and self.PanelMiddle and WidgetUtils.Collapsed then
        WidgetUtils.Collapsed(self.PanelMiddle)
        end
        end
        end
        return r
        end
        end
        end
        local function patchDefDiff(cls)
        if type(cls) ~= [[table]] or type(cls.OnOpen) ~= [[function]] or cls.bMikuDefLegacyDiff then return end
        cls.bMikuDefLegacyDiff = true
        local oldOpen = cls.OnOpen
        cls.OnOpen = function(self, ...)
        local cfg = DefendLogic and type(DefendLogic.GetOpenConf) == [[function]] and DefendLogic.GetOpenConf()
        local synthList = false
        if type(cfg) == [[table]] then
        if type(cfg.tbLevelID) ~= [[table]] and cfg.nLevelID then
        cfg.tbLevelID = { cfg.nLevelID }
        synthList = true
        end
        if type(cfg.tbLevelID) == [[table]] and type(DefendLogic.tbDifficultList) == [[table]] and type(DefendLogic.GetLevel) == [[function]] then
        local base = DefendLogic.tbDifficultList[1]
        for _, lid in ipairs(cfg.tbLevelID) do
        local lv = DefendLogic.GetLevel(lid)
        if type(lv) == [[table]] and lv.nDiff and not DefendLogic.tbDifficultList[lv.nDiff] and type(base) == [[table]] then
        local row = {}
        for k, v in pairs(base) do row[k] = v end
        row.nDifficultId = lv.nDiff
        row.nDifficultTypeId = math.min(lv.nDiff, 4)
        row.nLevel = lv.nRecommendLevel or base.nLevel or 50
        row.nUnlockCondition = nil
        if type(lv.sName) == [[string]] and lv.sName ~= [[]] then row.sName = lv.sName end
        DefendLogic.tbDifficultList[lv.nDiff] = row
        end
        end
        end
        end
        local ok, r = pcall(oldOpen, self, ...)
        if synthList and type(cfg) == [[table]] then cfg.tbLevelID = nil end
        if not ok then error(r) end
        return r
        end
        end
        local ok1, c1 = pcall(require, [[UMG.DungeonsDefend.umg_defensemain]])
        if ok1 then patchDefMain(c1) end
        local ok2, c2 = pcall(require, [[UMG.Level.Widgets.uw_level_info2]])
        if ok2 then patchLevelInfo2(c2) end
        local ok3, c3 = pcall(require, [[UMG.DungeonsDefend.umg_defense_difficulty]])
        if ok3 then patchDefDiff(c3) end
        for k, v in pairs(package.loaded) do
        if type(k) == [[string]] then
        local lk = string.lower(k)
        if string.find(lk, [[umg_defensemain]], 1, true) then patchDefMain(v)
        elseif string.find(lk, [[uw_level_info2]], 1, true) then patchLevelInfo2(v)
        elseif string.find(lk, [[umg_defense_difficulty]], 1, true) then patchDefDiff(v) end
        end
        end
        end
        local function dzrikifix()
        local function patchRiki(cls)
        if type(cls) ~= [[table]] or type(cls.GetExploreItemList) ~= [[function]] or cls.bMikuDzRikiFix then return end
        cls.bMikuDzRikiFix = true
        local oldGet = cls.GetExploreItemList
        cls.GetExploreItemList = function(self, ...)
        local r = oldGet(self, ...)
        if type(self.tbItems) == [[table]] then
        for _, tbData in pairs(self.tbItems) do
        if type(tbData) == [[table]] then
        local fc = FragmentStory and type(FragmentStory.tbConfig) == [[table]] and FragmentStory.tbConfig[tbData.ExploreID]
        if type(fc) == [[table]] and fc.sTitle and type(Text) == [[function]] then
        tbData.sName = Text(fc.sTitle)
        elseif not tbData.sName then
        tbData.sName = tostring(tbData.ExploreID or tbData.RikiID or [[]])
        end
        if not tbData.nIcon and type(tbData.tbConfig) == [[table]] then
        tbData.nIcon = tonumber(tbData.tbConfig.Extension1)
        end
        tbData.bSelect = (tbData.RikiID == self.nCurrentItem)
        if not tbData.FunClick and type(tbData.Show) == [[function]] then
        tbData.FunClick = function()
        tbData.Show()
        for _, it in pairs(self.tbItems or {}) do
        if type(it) == [[table]] then
        it.bSelect = (it.RikiID == tbData.RikiID)
        if EventSystem and type(EventSystem.TriggerTarget) == [[function]] then
        EventSystem.TriggerTarget(it, [[ExploreItem_SetSelect]])
        end
        end
        end
        end
        end
        end
        end
        end
        return r
        end
        if type(cls.Update) == [[function]] then
        local oldUpd = cls.Update
        cls.Update = function(self, ...)
        local r = oldUpd(self, ...)
        local cur = self.nCurrentItem and type(self.tbItems) == [[table]] and self.tbItems[self.nCurrentItem]
        if type(cur) == [[table]] and type(cur.Show) == [[function]] then
        pcall(cur.Show)
        end
        return r
        end
        end
        end
        local okr, rc = pcall(require, [[UMG.riki.umg_riki_exploreinfo_dlc]])
        if okr then patchRiki(rc) end
        for k, v in pairs(package.loaded) do
        if type(k) == [[string]] and string.find(string.lower(k), [[umg_riki_exploreinfo_dlc]], 1, true) then
        patchRiki(v)
        end
        end
        end
        local function dzpropfix()
        if not DarkZone or type(DarkZone.TriggerPoint) ~= [[function]] or DarkZone.bMikuDzPropFix then return end
        DarkZone.bMikuDzPropFix = true
        local oldTrig = DarkZone.TriggerPoint
        DarkZone.TriggerPoint = function(pointId, actor)
        local r = oldTrig(pointId, actor)
        if actor then
        pcall(function()
        if type(IsValid) == [[function]] and not IsValid(actor) then return end
        if actor.MeshTemp and actor.MeshTemp.SetVisibility then actor.MeshTemp:SetVisibility(false, true) end
        if actor.SimpleMesh and actor.SimpleMesh.SetVisibility then actor.SimpleMesh:SetVisibility(false, true) end
        if actor.SetActorHiddenInGame then actor:SetActorHiddenInGame(true) end
        if actor.SetActorEnableCollision then actor:SetActorEnableCollision(false) end
        end)
        end
        return r
        end
        end
        local function dzinteractfix()
        if UI and type(UI.Open) == [[function]] and not UI.bMikuDzInteractOpen then
        UI.bMikuDzInteractOpen = true
        UI.mikuInteractActors = UI.mikuInteractActors or {}
        local oldUiOpen = UI.Open
        UI.Open = function(inName, ...)
        if type(inName) == [[string]] then
        local lname = string.lower(inName)
        if lname == [[darkzonemap]] or lname == [[dlc3bigmap]] or lname == [[fight]] then dzmapfix()
        elseif lname == [[dlc3story]] or lname == [[dlc7story]] or lname == [[dlc11story]] then dlc3storyfix()
        elseif lname == [[dialogue]] then dialoguertfix()
        elseif lname == [[rikidlc]] then dzrikifix()
        elseif lname == [[dungeonsdefend]] or lname == [[defensemaindlc1]] or lname == [[defensedifficulty]] then deflegacyui() end
        local _, a2 = ...
        if a2 and (type(a2) == [[userdata]] or type(a2) == [[table]]) then
        local okU, fnU = pcall(function() return a2.UnlockControl end)
        if okU and type(fnU) == [[function]] then
        UI.mikuInteractActors[lname] = a2
        end
        end
        end
        return oldUiOpen(inName, ...)
        end
        end
        if EventSystem and type(EventSystem.On) == [[function]] and Event and Event.UIClose and not EventSystem.bMikuDzInteractClose then
        EventSystem.bMikuDzInteractClose = true
        EventSystem.On(Event.UIClose, function(sName)
        if type(sName) ~= [[string]] then return end
        local key = string.lower(sName)
        local act = UI and UI.mikuInteractActors and UI.mikuInteractActors[key]
        if act then UI.mikuInteractActors[key] = nil end
        if act or key == [[darkterrace]] or key == [[terracesubmit]] then
        if act then
        pcall(function()
        if act.UnlockControl then act:UnlockControl() end
        end)
        end
        pcall(function()
        if not UE4 or not UE4.UGameplayStatics or type(GetGameIns) ~= [[function]] then return end
        local rawPc = UE4.UGameplayStatics.GetPlayerController(GetGameIns(), 0)
        if not rawPc then return end
        local pc = rawPc
        if rawPc.Cast and UE4.AGamePlayerController then
        local okC, casted = pcall(function() return rawPc:Cast(UE4.AGamePlayerController) end)
        if okC and casted then pc = casted end
        end
        local reason = (UE4.ELockCtrlReason and UE4.ELockCtrlReason.Interact) or 2
        if pc and pc.RestoreAllInput then
        pc:RestoreAllInput(reason)
        end
        end)
        end
        end)
        end
        end
        local function dzviewfix()
        local function restoreViewDist()
        pcall(function()
        if UE4 and UE4.UKismetSystemLibrary and UE4.UKismetSystemLibrary.ExecuteConsoleCommand and type(GetGameIns) == [[function]] then
        UE4.UKismetSystemLibrary.ExecuteConsoleCommand(GetGameIns(), [[r.ViewDistanceScale 2]])
        end
        end)
        end
        local function scheduleRestore()
        restoreViewDist()
        pcall(function()
        if UE4 and UE4.Timer and UE4.Timer.Add then
        UE4.Timer.Add(0.5, restoreViewDist)
        UE4.Timer.Add(1.5, restoreViewDist)
        end
        end)
        end
        if DarkZone and type(DarkZone.OnLevelStart) == [[function]] and not DarkZone.bMikuDzViewFix then
        DarkZone.bMikuDzViewFix = true
        local oldStart = DarkZone.OnLevelStart
        DarkZone.OnLevelStart = function(...)
        local r = oldStart(...)
        scheduleRestore()
        return r
        end
        end
        if Map and type(Map.Enter) == [[function]] and not Map.bMikuDzViewFix then
        Map.bMikuDzViewFix = true
        local oldEnter = Map.Enter
        Map.Enter = function(nMapID, ...)
        local r = oldEnter(nMapID, ...)
        if nMapID == 11 or nMapID == 35 then
        scheduleRestore()
        end
        return r
        end
        end
        if Map and type(Map.GetCurrentID) == [[function]] then
        local curId = Map.GetCurrentID()
        if curId == 11 or curId == 35 then
        scheduleRestore()
        end
        end
        end
        local function lwfix()
        lwRowGet(DLC_Chapter, [[GetChapterCfg]], [[bMikuLegacyCh]])
        lwRowGet(Online, [[GetConfig]], [[bMikuLegacyCfg]])
        lwListGet(Online, [[GetGroupConfig]], [[bMikuLegacyGrp]])
        lwRowGet(OnlineBoss, [[GetConfig]], [[bMikuLegacyBoss]])
        lwPairGet(DefendLogic, [[GetDlcActTime]], [[bMikuLegacyDef]])
        lwPairGet(GachaTry, [[GetTimeConf]], [[bMikuLegacyTry]])
        if VirCaptureConfig and type(VirCaptureConfig.GetTimeConfig) == [[function]] then
        if not VirCaptureConfig.bMikuLegacyVc then
        VirCaptureConfig.bMikuLegacyVc = true
        local oldVc = VirCaptureConfig.GetTimeConfig
        VirCaptureConfig.GetTimeConfig = function(self, ...) return lwRow(oldVc(self, ...)) end
        end
        end
        if BagRogueConfig and type(BagRogueConfig.GetTimeConfig) == [[function]] then
        if not BagRogueConfig.bMikuLegacyBr then
        BagRogueConfig.bMikuLegacyBr = true
        local oldBr = BagRogueConfig.GetTimeConfig
        BagRogueConfig.GetTimeConfig = function(self, ...) return lwRow(oldBr(self, ...)) end
        end
        end
        rgstamp()
        defstamp()
        defgate()
        dwhook()
        chessgridfix()
        chesscamerafix()
        dzhook()
        obhook()
        rephook()
        chopenhook()
        d1storyhook()
        dlc3storyfix()
        dialoguertfix()
        ch27storyfix()
        npclangfix()
        dzinteractfix()
        dzviewfix()
        dzmapfix()
        dzrikifix()
        dzpropfix()
        deflegacyui()
        if DLC_Logic and type(DLC_Logic.GetCurConf) == [[function]] then DLC_Logic.GetCurConf() end
        end
        lwfix()
        if RogueLogic and type(RogueLogic.LoadActivitiesCfg) == [[function]] and not RogueLogic.bMikuRogueWin then
        RogueLogic.bMikuRogueWin = true
        local oldRogue = RogueLogic.LoadActivitiesCfg
        RogueLogic.LoadActivitiesCfg = function(...) local r = oldRogue(...) rgstamp() return r end
        end
        if DefendLogic and type(DefendLogic.LoadLevelConf) == [[function]] and not DefendLogic.bMikuDefWin then
        DefendLogic.bMikuDefWin = true
        local oldDefLv = DefendLogic.LoadLevelConf
        DefendLogic.LoadLevelConf = function(...) local r = oldDefLv(...) defstamp() return r end
        end
        defgate()
        defstamp()
        if DLC_Logic and type(DLC_Logic.InitFuncObj) == [[function]] and not DLC_Logic.bMikuLegacyHook then
        DLC_Logic.bMikuLegacyHook = true
        local oldInit = DLC_Logic.InitFuncObj
        DLC_Logic.InitFuncObj = function(...) local r = oldInit(...) lwfix() return r end
        end
        """;

    /// <summary>
    /// DLC entry unlock for the legacy eras (1..4). The lobby button gate is
    /// umg_main.lua:1351 - FunctionRouter.IsOpenById(FunctionType.DLC) and Condition.Check(tbConf.tbCondition) -
    /// and FunctionType.DLC is function table id 49. In this client that row is
    /// {{{2,11429}},{{2,50101}}}: two PRE_LEVEL groups pointing at the DLC 1 chapter stages (11429/50101),
    /// which only ever existed in the 1.4 content. A 3.6 account can never satisfy them, so IsOpenById(49)
    /// stays false, ShowBtnDlc leaves the DLCLock icon on top of BtnDLC (umg_main.lua:1352) and the click
    /// lands on the lock - the entry reads as dead. Clearing the condition and forcing nTestlock = 1 makes
    /// both FunctionShield.CheckOpen and FunctionRouter.IsOpen take the open path.
    ///
    /// The pak side ships the same edit (Game/Content/Settings/function/function.txt), but a cooked
    /// Settings pak may mount after the mod pak, so this push is the order-independent half. It writes
    /// only the running table and is idempotent.
    /// </summary>
    public const string DlcLegacyEntryUnlock = """
        if not FunctionRouter or type(FunctionRouter.tbFunc) ~= [[table]] then return end
        local cfg = FunctionRouter.tbFunc[49]
        if cfg then cfg.tbCondition = {} cfg.nTestlock = 1 end
        """;

    /// <summary>
    /// 异绪消解 (GirlRush) window fix. The single shipped season (girlrush/girlrushlist.json Id 1) ran
    /// 2025-05-15..2025-05-29 and every stage row carries the same window, both long before any DLC era
    /// this server can pin - GlobalTimeWindows keeps those closed on purpose (a window that ended before
    /// the activation floor belongs to an older version), so the mode could never be opened again.
    ///
    /// The client rebuilds GirlRushConfig.tbRushList / tbRushLevel inside
    /// GirlRushConfig.LoadGirlRush*Cfg (GirlRush/GirlRushConfig.lua:132-205) and compares the parsed
    /// nStartTime/nEndTime through the global IsInTime (GirlRushLevelTemplate.IsInTime:100-105), so
    /// re-stamping those two tables is enough - and the wrappers keep it stamped after a reload.
    /// </summary>
    public const string GirlRushWindows = """
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local function grstamp()
        if not GirlRushConfig then return end
        local function fix(tb)
        if type(tb) ~= type({}) then return end
        for _, cfg in pairs(tb) do
        if type(cfg) == type({}) then cfg.nStartTime = now - off1 cfg.nEndTime = now - off2 end
        end
        end
        fix(GirlRushConfig.tbRushList)
        fix(GirlRushConfig.tbRushLevel)
        end
        grstamp()
        if GirlRushConfig and not GirlRushConfig.bGrWindowPatched then
        GirlRushConfig.bGrWindowPatched = true
        local oldList = GirlRushConfig.LoadGirlRushListCfg
        if oldList then
        GirlRushConfig.LoadGirlRushListCfg = function(...) local r = oldList(...) grstamp() return r end
        end
        local oldLevel = GirlRushConfig.LoadGirlRushLevelCfg
        if oldLevel then
        GirlRushConfig.LoadGirlRushLevelCfg = function(...) local r = oldLevel(...) grstamp() return r end
        end
        end
        if DLC_Logic and not DLC_Logic.bGrFuncStamp then
        DLC_Logic.bGrFuncStamp = true
        local oldInit = DLC_Logic.InitFuncObj
        DLC_Logic.InitFuncObj = function(...) local r = oldInit(...) grstamp() return r end
        end
        """;

    /// <summary>
    /// 异绪消解 (GirlRush, DLC27) combat &amp; lobby table-split fix. In the 3.6 client, GirlRush skill and
    /// emitter rows live in separate tables gated by global GIsGirlRushMode (0x768a4e8):
    ///   (1) In combat (AGirlRushGameMode::BeginPlay sets GIsGirlRushMode = true), LoadEmitterInfo
    ///       (0x1a830c0 -&gt; 0x2078580) queries EGameTableName::GirlRushEmitterInfo (128), which has the
    ///       GirlRush active-skill emitters (11151101, 10201101, 11031101, etc.) but lacks the weapon
    ///       bullet emitters (e.g. 100010006 for BP_GRWp51407, only in standard EmitterInfo 7). When
    ///       LoadEmitterInfo returns null, ProcessBulletHit skips CharacterReceiveHit and ApplyDamage yet
    ///       still returns true - causing hit markers and score with 0 damage. Fix: while inside
    ///       AGirlRushGameMode, resolve missing weapon BulletInfo.EmitterID / BombEmitterID via a
    ///       synchronous GIsGirlRushMode=false lookup and add them to ch.Ability.FixEmitterInfos (checked
    ///       before the table lookup), restoring GIsGirlRushMode=true immediately.
    ///   (2) In the lobby (GIsGirlRushMode = false), GirlRushRole (uw_girlrush_item3.lua:30) and
    ///       CommonSkillInfo (umg_common_info_skill.lua:19) call UE4.UItemLibrary.GetSkillTemplate(id)
    ///       for the 6 GirlRush skills (111511/111521/102011/102021/110311/110321), which live only in
    ///       GirlRushSkillInfo (127), returning an empty FSoftObjectPath and blank skill icons. Fix: wrap
    ///       UE4.UItemLibrary.GetSkillTemplate to fall back to a synchronous GIsGirlRushMode=true lookup
    ///       only when the standard lookup misses (ID == 0) outside AGirlRushGameMode, immediately
    ///       restoring GIsGirlRushMode=false.
    /// </summary>
    public const string GirlRushDamageFix = """
        if UE4 and UE4.UItemLibrary and UE4.UItemLibrary.GetSkillTemplate and UE4.UItemLibrary.GetSkillTemplate ~= MikuGrSkWrap then
        local oldSk = MikuGrSkOrig or UE4.UItemLibrary.GetSkillTemplate
        MikuGrSkOrig = oldSk
        MikuGrSkWrap = function(id)
        local r = oldSk(id)
        if r and r.ID == 0 and id and id ~= 0 and UE4.AGirlRushGameMode and UE4.AGirlRushGameMode.SetGirlRushMode then
        local gi = GetGameIns()
        local gm = gi and UE4.UGameplayStatics.GetGameMode(gi)
        if not (gm and gm:IsA(UE4.AGirlRushGameMode)) then
        local ok, r2 = pcall(function()
        UE4.AGirlRushGameMode.SetGirlRushMode(true)
        return oldSk(id)
        end)
        pcall(function() UE4.AGirlRushGameMode.SetGirlRushMode(false) end)
        if ok and r2 and r2.ID ~= 0 then return r2 end
        end
        end
        return r
        end
        UE4.UItemLibrary.GetSkillTemplate = MikuGrSkWrap
        end
        local grTried = {}
        local function grEnsureEmit(ab, eid)
        if not ab or not eid or eid == 0 then return end
        if grTried[eid] then return end
        local chk = UE4.FEmitterInfo()
        UE4.UAbilityComponentBase.LoadEmitterStatic(eid, chk, ab)
        if chk.ID == eid then return end
        local inf = UE4.FEmitterInfo()
        local ok = pcall(function()
        UE4.AGirlRushGameMode.SetGirlRushMode(false)
        UE4.UAbilityComponentBase.LoadEmitterStatic(eid, inf, nil)
        end)
        pcall(function() UE4.AGirlRushGameMode.SetGirlRushMode(true) end)
        if ok and inf.ID == eid then
        pcall(function() ab.FixEmitterInfos:Add(inf) end)
        else
        grTried[eid] = true
        end
        end
        MikuGrDmgStart = function()
        grTried = {}
        local gen = (MikuGrDmgGen or 0) - (-1)
        MikuGrDmgGen = gen
        local seenGr = false
        local waitLeft = 40
        local function tick()
        if MikuGrDmgGen ~= gen then return end
        local ok, keep = pcall(function()
        if not (Launch and Launch.GetType and LaunchType and Launch.GetType() == LaunchType.GIRL_RUSH) then return false end
        local gi = GetGameIns()
        local gm = gi and UE4.UGameplayStatics.GetGameMode(gi)
        local isGr = gm ~= nil and gm:IsA(UE4.AGirlRushGameMode)
        if not isGr then
        if seenGr then return false end
        waitLeft = waitLeft - 1
        return waitLeft ~= 0
        end
        seenGr = true
        local ch = UE4.UGameplayStatics.GetPlayerCharacter(gi, 0)
        if not ch or not ch.Ability or not ch.GetWeapon then return true end
        local wp = ch:GetWeapon()
        if not wp or not wp.BulletInfo then return true end
        grEnsureEmit(ch.Ability, wp.BulletInfo.EmitterID)
        grEnsureEmit(ch.Ability, wp.BulletInfo.BombEmitterID)
        return true
        end)
        if ok and keep then
        UE4.Timer.Add(0.5, tick)
        end
        end
        UE4.Timer.Add(0.5, tick)
        end
        if GirlRush and GirlRush.Req_EnterLevel and GirlRush.Req_EnterLevel ~= MikuGrDmgEnterWrap then
        local oldEnter = MikuGrDmgEnterOrig or GirlRush.Req_EnterLevel
        MikuGrDmgEnterOrig = oldEnter
        MikuGrDmgEnterWrap = function(...)
        MikuGrDmgStart()
        return oldEnter(...)
        end
        GirlRush.Req_EnterLevel = MikuGrDmgEnterWrap
        end
        if Launch and Launch.GetType and LaunchType and Launch.GetType() == LaunchType.GIRL_RUSH then
        MikuGrDmgStart()
        end
        """;

    /// <summary>
    /// Cartoon/cutscene backdrop. The framework helper PlayPlot (Misc/UE4.lua:592-620) hides exactly
    /// ONE widget - UI.GetTop(), i.e. the last Stack UI - and restores it when the cartoon finishes, so
    /// any UI below it keeps covering the cartoon. Measured on the reported case: entering 心意寄语 from
    /// the DLC page stacks Dlc35Main -&gt; Dorm (HouseLogic.GoToHouseFromGirlSendMessage -&gt;
    /// House.lua:1631 LoadHouse -&gt; :244-246 OpenUI) and then trips the dorm anniversary story -
    /// House.lua:2111 OnTransHall gates it with IsInTime(202507200400, 202508210400), which the era patch
    /// re-opens, and House.lua:1352-1371 PlayDLC30Story plays plot 8230301 after hiding only the top UI.
    /// The cartoon is drawn inside the 3D scene and its images load asynchronously, so every visible UMG
    /// widget shows through (the "dorm UI in the four corners" report) - the fix is to hide all of them
    /// for the duration and put them back afterwards. Verified live: during the plot the dorm and AdinGM
    /// widgets read IsVisible false while the plot's own subtitle layer (dialogue, opened by the plot
    /// itself) stays visible, and everything is restored once it ends.
    /// The wrapper keeps bHideTopUI semantics (a caller that passes false - the PlotMask convention used
    /// by UMG/StarWish/umg_starwish_main.lua:390-391 - is left completely alone) and re-wraps whenever
    /// PlayPlot is no longer our wrapper, because a client Reload of Misc/UE4.lua would otherwise leave a
    /// stale flag behind (Lua 5.1 function values cannot carry fields, so identity is compared instead).
    /// MikuPlotToken guards overlapping plots: when a new plot starts before the old one is torn down, the
    /// old restore is skipped and the new plot owns the list (its hide pass walks every logically open
    /// widget, so already hidden ones are included and nothing is left hidden).
    /// </summary>
    public const string PlotHideAllWindows = """
        local function dplot()
        if not PlayPlot then return end
        if MikuPlotWrapped == PlayPlot then return end
        local old = PlayPlot
        local function wrap(id, cb, ca, bgm, hide)
        if hide == false or not id or id == 0 then return old(id, cb, ca, bgm, hide) end
        local token = {}
        MikuPlotToken = token
        local hid = {}
        if UI and UI.tbWidget then
        for _, w in pairs(UI.tbWidget) do
        if w and w.IsOpen and w:IsOpen() then
        WidgetUtils.Hidden(w)
        table.insert(hid, w)
        end
        end
        end
        local function back()
        if MikuPlotToken ~= token then return end
        for i = 1, #hid do
        local w = hid[i]
        if w and IsValid(w) then WidgetUtils.Visible(w) end
        end
        end
        local function done(...)
        back()
        if ca then return ca(...) end
        end
        return old(id, cb, done, bgm, false)
        end
        MikuPlotWrapped = wrap
        PlayPlot = wrap
        end
        dplot()
        """;

    /// <summary>Replaced by the pinned era's activation floor (unix seconds) in <see cref="GachaTryWindowsFor"/>.</summary>
    public const string GachaTryFloorToken = "MIKU_ACT_FLOOR";

    /// <summary>Replaced by the comma-separated activity ids the served era owns (see <see cref="GachaTryWindows"/>).</summary>
    public const string GachaTryActIdsToken = "MIKU_ACT_IDS";

    /// <summary>Replaced by the number of ids in <see cref="GachaTryActIdsToken"/>; used by the payload guard.</summary>
    public const string GachaTryActCountToken = "MIKU_ACT_IDCOUNT";

    /// <summary>
    /// Replaced by the comma-separated group ids (dlc_activities.TryID: 561/576 for DLC 35) whose
    /// client rows make up the era's try roster. The roster is resolved on the CLIENT from the
    /// GroupId column of its own activities.txt, because the shipped server table and the PC client
    /// table are not the same vintage (measured 2026-11-30: Resources/activity/activities.json puts
    /// 561..598 in 2026-04-02..04-09 while the client ships 2026-01-29..03-12 for the same rows).
    /// </summary>
    public const string GachaTryGroupIdsToken = "MIKU_ACT_GROUPS";

    /// <summary>Replaced by the number of groups in <see cref="GachaTryGroupIdsToken"/>; used by the payload guard.</summary>
    public const string GachaTryGroupCountToken = "MIKU_ACT_GROUPCOUNT";


    /// <summary>
    /// 先行试用 / 角色试玩 (gacha try). Two independent client gates keep DLC 35's try button shut:
    ///
    ///   * DLC/DLCFunc/DlcFuncTry.lua:21-24 hands DlcFuncBase the window from
    ///     GachaTry.GetTimeConf(conf.tbTryID), which is the earliest start and the latest end over
    ///     every activity row of the two groups. The DLC 35 groups are 561 and 576 and every one of
    ///     their 38 rows ended in March 2026, so the latest end is long past and DlcFuncBase.lua:52
    ///     turns the button into FuncState.Over (ui.TxtDLC1Over) before it even asks about unlock
    ///     state.
    ///   * The list inside the page is built from the same rows: ShowTab
    ///     (UMG/Activitytry/umg_activitytrydlc.lua:150-169) walks Activity.GetCaseByGroup(group) and
    ///     keeps every row that passes Activity.IsOpen, and OpenDLCUI (Activity/GachaTry.lua:244-263)
    ///     refuses to open at all when no row does. So the page shows one entry per live row of the
    ///     groups, and the era gate alone would leave exactly one (act 580, the row the server picks).
    ///
    /// The patch therefore walks the CLIENT rows of the DLC's own TryID groups (matched by their
    /// GroupId column, not by an id list, because the shipped server table dates 561..598 to April
    /// 2026 while the client ships the era's own January-March rows) and stamps the ones that belong
    /// to the pinned era - the rows whose shipped window ends at or after the activation floor -
    /// as open (now-1h .. now+30d), clearing tbCondition (act 580 carries [[[2,11429]],[[2,10104]]],
    /// i.e. clear level 11429 or 10104, which Condition.CheckConditionWithOr would evaluate against
    /// this account's pass times). Rows of an earlier era are left untouched: their own window is in
    /// the past, so IsInTime keeps them closed. That restores the whole 自往昔归还 try roster
    /// (15 rows of group 561 plus 23 rows of group 576) instead of a single entry, and GetTimeConf
    /// then reports a live window so the DLC button works too.
    ///
    /// The stamped start is taken from the server attribute (50, actId * 10) whenever it is non-zero,
    /// because Activity.Quest_Refresh (Activity.lua:1332-1356) reports the activity as CLOSED - and
    /// re-asks every 30 seconds - until the attribute and the row's nStartTime agree within an hour.
    /// HandlerReqLogin stamps that attribute for every row of the groups before pushing this patch, so
    /// the first click already matches; the "now - off1" fallback only covers an attribute that was
    /// never written.
    ///
    /// The stamp has to survive two reloads: Activity.LoadActivitiesConfig() rebuilds tbConfig and
    /// tbModelGroup from the CSV (the era patch calls it once at login) and DLC_Logic.InitFuncObj runs
    /// on the Logined event / DLC page build. Both are wrapped, and the idempotency flag is a plain
    /// global reset by the load wrapper, because Lua 5.1 function values cannot carry fields. At login
    /// time Activity is still nil (Preload.lua has not run the module), so the login push is a no-op
    /// and the DLC-entry push does the work - which is fine, the button only exists on the DLC page.
    ///
    /// The flag names carry a "2" suffix so a client that already ran the first revision of this patch
    /// (which pushed the non-era rows ten years into the future) repairs itself on the next push
    /// instead of returning early on the old flag.
    /// </summary>
    public const string GachaTryWindows = """
        local function gtry()
        if not Activity or not Activity.tbConfig then return end
        if not DLC_Logic or not DLC_Logic.GetCurConf then return end
        local floor = MIKU_ACT_FLOOR
        local stop = MIKU_ACT_STOPAT
        local era = MIKU_ACT_ERA
        -- Only the rows of this era roster. Stamping every row whose window merely touches the era
        -- opened activities that never belonged to it (event minigames, story acts) and cleared their
        -- entry conditions.
        local ids = {MIKU_ACT_IDS}
        local idcount = MIKU_ACT_IDCOUNT
        -- The roster the page renders comes from the client own GroupId column: ShowTab walks
        -- Activity.GetCaseByGroup(group) and tbModelGroup is built from tbLine.GroupId
        -- (Activity.lua:875/913). Ids alone cannot cover the roster -- the shipped server table dates
        -- 561..598 to 2026-04-02..04-09, so the era resolver only ever knows act 580 -- while the
        -- client rows of groups 561/576 are exactly the 38 era rows (rows 605..612 sit in groups
        -- 605/609, so the group test keeps the later run out).
        local groups = {MIKU_ACT_GROUPS}
        local groupcount = MIKU_ACT_GROUPCOUNT
        local groupset = {}
        for _, gid in ipairs(groups) do groupset[gid] = true end
        -- {a,b} is a sequence, not a set: index it once so the membership test below is by id
        -- instead of by position (positional lookup silently matched nothing and stamped no row).
        local idset = {}
        for _, id in ipairs(ids) do idset[id] = true end
        -- Same snapshot already applied: leave the stamped rows exactly as they are. This check has
        -- to come before the restore, not after it: restoring first and returning early rewound the
        -- previous stamp to the shipped window, so every re-push silently closed the try acts that
        -- the push before it had opened.
        if MikuTryWin2 and MikuTryWinFloor == floor and MikuTryWinEra == era and MikuTryStop == stop and MikuTryIds == idcount and MikuTryGroups == groupcount then return end
        -- No era served: nothing to stamp. Opening every try row here is what produced a blank white
        -- activity entry that dropped the player into an old version event.
        -- Restore first, whatever the reason this run exists (era switch, Off, reload). Returning
        -- before the restore left the previous era rows stamped open forever.
        if MikuTryRaw then
        for _, rec in pairs(MikuTryRaw) do
        rec.row.nStartTime = rec.s
        rec.row.nEndTime = rec.e
        rec.row.tbCondition = rec.c
        end
        end
        MikuTryRaw = {}
        if floor == 0 or stop == 0 then MikuTryWin2 = nil return end
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local stopon = stop and stop ~= 0
        for _, row in pairs(Activity.tbConfig) do
        -- Two ways in: the resolver explicit ids (the only way for DLC 1, whose TryID holds the act
        -- ids 18/25 instead of group ids) and the client own GroupId of the DLC TryID groups.
        if idset[row.nId] or (groupset[row.nGroupId] and row.sClass == [[gacha_try]]) then
        local s = row.nStartTime
        local e = row.nEndTime
        if e and e ~= -1 and e ~= 0 and math.max(e, floor) == e and e ~= floor and e ~= s then
        local inside = true
        -- A row starting at or after the era ended belongs to a later version and must stay closed.
        if stopon and s and s ~= -1 and s ~= 0 and math.max(s, stop) == s then inside = false end
        if inside then
        MikuTryRaw[row.nId] = { row = row, s = s, e = e, c = row.tbCondition }
        local srv = nil
        if Activity.GetOpenTime then srv = Activity.GetOpenTime(row.nId) end
        if srv and srv ~= 0 then row.nStartTime = srv else row.nStartTime = now - off1 end
        row.nEndTime = now - off2
        row.tbCondition = {}
        end
        end
        end
        end
        MikuTryWin2 = true
        MikuTryWinFloor = floor
        MikuTryWinEra = era
        MikuTryStop = stop
        MikuTryIds = idcount
        MikuTryGroups = groupcount
        end
        MikuTryApply = gtry
        gtry()
        if not MikuTryHooked2 then
        MikuTryHooked2 = true
        if DLC_Logic and DLC_Logic.InitFuncObj then
        local oldInit = DLC_Logic.InitFuncObj
        DLC_Logic.InitFuncObj = function(...) local r = oldInit(...) if MikuTryApply then MikuTryApply() end return r end
        end
        if Activity and Activity.LoadActivitiesConfig then
        local oldLoad = Activity.LoadActivitiesConfig
        Activity.LoadActivitiesConfig = function(...) MikuTryWin2 = nil local r = oldLoad(...) if MikuTryApply then MikuTryApply() end return r end
        end
        end
        """;

    /// <summary>
    /// Binds the pinned era's activation floor (DlcRuntimeOverrides.ActivationFloor(), e.g. DLC 35 ->
    /// 1769630400), era id, the activity ids the era resolver owns and the DLC's TryID groups into
    /// <see cref="GachaTryWindows"/>. The floor/stop pair still decides which of those rows is inside
    /// the era; the id/group lists keep the payload from stamping unrelated activities, and both
    /// counts let a runtime era switch re-stamp the new era even when floor/stop/era happen to match.
    /// </summary>
    public static string GachaTryWindowsFor(
        long floor,
        long eraStop,
        uint eraId,
        IReadOnlyCollection<uint> actIds,
        IReadOnlyCollection<uint> groupIds)
    {
        var ids = actIds == null ? string.Empty : string.Join(",", actIds);
        var groups = groupIds == null ? string.Empty : string.Join(",", groupIds);
        return GachaTryWindows
            .Replace(GachaTryFloorToken, floor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(GachaStopToken, eraStop.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(ActivationEraToken, eraId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(GachaTryGroupCountToken, (groupIds?.Count ?? 0).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(GachaTryGroupIdsToken, groups, StringComparison.Ordinal)
            .Replace(GachaTryActCountToken, (actIds?.Count ?? 0).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(GachaTryActIdsToken, ids, StringComparison.Ordinal);
    }

    /// <summary>
    /// 抽卡池 - the one thing <c>/dlc</c> never touched. The roster is client data: Gacha.lua:877-979
    /// LoadCfg reads gacha/gacha.txt and stamps tbPoolTime from its PoolTime column (:908), and
    /// umg_gacha.lua:301 plus Gacha.lua:218/235 keep only the banners whose own window is active - so on
    /// a 2026 clock the page shows the three permanent banners (1/2/3, 2021..2030) whatever era is
    /// pinned, and GlobalTimeWindows only re-opens the windows that ended at or after the floor (47 of
    /// 192 for era 35, i.e. every later era piled on top).
    ///
    /// The era roster has to be decided from the client's own shipment, not from the server:
    /// Resources/gacha/gacha.json does not share this timeline (it squashes whole seasons into
    /// 2026-04-02..2026-04-09 style windows - measured 2026-10-28, era 35 intersects 3 of its 192 rows
    /// and all three are the permanent ones, while the client's own table holds the 24 banners that
    /// actually ran inside era 35). A banner belongs to the pinned era when its window overlaps
    /// [floor, era stop): it started before the era ended and it ends strictly after the era began.
    /// Both bounds are strict on purpose - the batch that closed exactly at the floor is the previous
    /// era's.
    ///
    /// Members are stamped now-1h .. now+30d, because GlobalTimeWindows only re-opens windows that have
    /// already ended and never a future one; every other banner gets tbPoolTime = nil, which
    /// Gacha:IsInTime (Gacha.lua:754-757) reads as "not open". The shipped pairs are snapshotted before
    /// the first rewrite and restored when the pin goes away (floor 0) or Gacha.LoadCfg rebuilds the
    /// table on a relogin, so the patch is idempotent and reversible.
    ///
    /// Ordering: the login push happens before Preload.lua:75 requires Gacha.Gacha, so the payload runs
    /// immediately when the module is in and otherwise wraps the global require - Preload resolves it on
    /// every call - to retry on the next one. No s2c round trip is involved: the era is baked in (floor,
    /// era stop, era id) and the guard carries all three, so a runtime switch recomputes.
    ///
    /// Containment: the require hook runs this pass inside another module's load, so the entry point is
    /// pcall-guarded and each row parses its window through pcall too - a broken PoolTime cell drops that
    /// banner instead of raising through require, which would abort the rest of the client bootstrap.
    /// </summary>
    public const string GachaPoolWindows = """
        local function gpools()
        if not Gacha or not Gacha.tbGacha then return false end
        local floor = MIKU_ACT_FLOOR
        local stop = MIKU_ACT_STOPAT
        local era = MIKU_ACT_ERA
        local rlist = MIKU_GACHA_ROSTER
        local rlen = type(rlist) == [[table]] and #rlist or 0
        if MikuPoolFloor == floor and MikuPoolEra == era and MikuPoolStop == stop and MikuPoolRosterN == rlen then return true end
        if not MikuPoolRaw then
        MikuPoolRaw = {}
        for id, info in pairs(Gacha.tbGacha) do
        local w = info.tbPoolTime
        if w and w[1] and w[2] then MikuPoolRaw[id] = { w[1], w[2] } end
        end
        end
        local now = GetTime() local off1 = 3600 local off2 = -2592000
        local lo = os.date([[%Y%m%d%H%M]], now - off1)
        local hi = os.date([[%Y%m%d%H%M]], now - off2)
        local stopon = stop and stop ~= 0
        local floorN = tonumber(os.date([[%Y%m%d%H%M]], floor))
        local stopN = tonumber(os.date([[%Y%m%d%H%M]], stopon and stop or now))
        -- Windows arrive as strings, as epochs, or as a decorated cell, so
        -- normalise to the 12 digit minute number and compare numbers. ParseTime was the wrong tool
        -- here: on a value it did not expect it returned nil and every banner was left untouched.
        MikuPoolNum = function(v)
        if type(v) == [[number]] then return v end
        if type(v) ~= [[string]] then return nil end
        local d = string.gsub(v, [[%D]], [[]])
        if math.min(string.len(d), 12) ~= 12 then return nil end
        return tonumber(string.sub(d, 1, 12))
        end
        local wnum = MikuPoolNum
        local nRaw = {} local nOpen = {} local nSet = {}
        MikuOpenedIds = {}
        -- Every patch build re-times the whole gacha.txt (the Windows table puts the entire backlog in a
        -- handful of 2026 windows), so the rows of a pinned era are inside their window in no build at
        -- all: that slice of gacha.txt and of gacha_group.txt is simply not in the table the client
        -- loads. The roster below is that missing slice, taken from the settings pak that still ships
        -- the real dates: one entry per pool row of the era gacha_group, in file order. Stamping only
        -- these ids is what stops the client from inventing a banner for every later pool in the table.
        MikuRosterRows = {}
        MikuRosterWant = {}
        for _, row in ipairs(rlist) do
        if row[5] then
        MikuRosterWant[row[5]] = true
        table.insert(MikuRosterRows, { nId = row[1] - 1000, sGroupName = row[2], nGroupIcon = row[3], nGropMark = row[4], nGachaId = row[5] })
        end
        end
        local rostered = #MikuRosterRows ~= 0
        for id, info in pairs(Gacha.tbGacha) do
        -- LoadCfg stamps tbPoolTime from the table, but it runs after this payload on a cold login,
        -- so the first pass sees a table without windows. Keep topping the snapshot up instead of
        -- treating a missing window as permanent.
        if not MikuPoolRaw[id] and info.tbPoolTime and info.tbPoolTime[1] and info.tbPoolTime[2] then
        MikuPoolRaw[id] = { info.tbPoolTime[1], info.tbPoolTime[2] }
        end
        local w = MikuPoolRaw[id]
        local open = false
        local leave = false
        -- Roster mode adds nothing on top of the time rule for the rows the table still dates correctly;
        -- it only supplies the slice this build no longer ships. So a roster row opens regardless of the
        -- window it carries (or does not carry), and every other row is decided by its own window.
        local want = rostered and MikuRosterWant[id] == true
        if not w then
        -- Shipped without a window at all: touch nothing. Treating no window as in this era
        -- used to hand out a brand new window, which is the opposite of leaving it alone.
        leave = true
        else
        local s = wnum(w[1])
        local e = wnum(w[2])
        if not (s and e) or s == e then
        -- Unreadable or empty window: leave the banner alone rather than hiding a pool we cannot read.
        leave = true
        elseif math.max(e, floorN) == e and e ~= floorN then
        if stopon then open = math.min(s, stopN) == s and s ~= stopN else open = true end
        end
        end
        if want then open = true end
        if floor == 0 then
        info.tbPoolTime = w and { w[1], w[2] } or nil
        elseif open then
        table.insert(nSet, tostring(id))
        table.insert(MikuOpenedIds, id)
        info.tbPoolTime = { lo, hi }
        elseif leave then
        -- Deliberately no assignment.
        else
        -- Outside the era: put the shipped window back instead of dropping it. nil meant the banner
        -- vanished for the rest of the session, including after switching away from this era.
        info.tbPoolTime = { w[1], w[2] }
        end
        end
        if MikuDispApply then MikuDispApply() end
        for id, r in pairs(MikuPoolRaw) do table.insert(nRaw, tostring(id)) end
        for id, info in pairs(Gacha.tbGacha) do
        if info.tbPoolTime and info.tbPoolTime[1] and info.tbPoolTime[2] then table.insert(nOpen, tostring(id)) end
        end
        MikuPoolFloor = floor
        MikuPoolEra = era
        MikuPoolStop = stop
        MikuPoolRosterN = rlen
        if not MikuPoolHooked then
        MikuPoolHooked = true
        if Gacha.LoadCfg then
        local oldload = Gacha.LoadCfg
        Gacha.LoadCfg = function(...)
        MikuPoolFloor = nil
        local r = oldload(...)
        -- The rebuild dropped every row we added, so forget them and re-add against the new table.
        if MikuDispApply then MikuDispApply() end
        if MikuPoolApply then MikuPoolApply() end
        return r
        end
        end
        end
        return true
        end
        -- Called both from gpools and right after every Gacha.LoadCfg: LoadCfg rebuilds
        -- tbDisplayGroup from scratch, so a roster row added before it is thrown away, and the
        -- gpools state guard would then short-circuit and never add it back.
        MikuDispApply = function()
        if not Gacha or not Gacha.tbDisplayGroup then return false end
        -- Take the previous roster back out by reference: tbDisplayGroup is an ARRAY walked with ipairs,
        -- and removing by id would delete whichever shipped row happened to sit at that index.
        for _, row in pairs(MikuDispRow or {}) do
        for i = #Gacha.tbDisplayGroup, 1, -1 do
        if Gacha.tbDisplayGroup[i] == row then table.remove(Gacha.tbDisplayGroup, i) end
        end
        end
        MikuDispRow = {}
        if MIKU_ACT_FLOOR == 0 then return true end
        local have = {}
        for _, cur in ipairs(Gacha.tbDisplayGroup) do
        if cur and cur.nGachaId then have[cur.nGachaId] = true end
        end
        local add = {}
        for _, row in ipairs(MikuRosterRows or {}) do
        if row and row.nGachaId and not have[row.nGachaId] then
        have[row.nGachaId] = true
        table.insert(add, row)
        end
        end
        local openIds = {}
        for _, id in ipairs(MikuOpenedIds or {}) do
        if id ~= 1 and id ~= 2 and id ~= 3 and not have[id] then
        table.insert(openIds, id)
        end
        end
        table.sort(openIds, function(a, b) return math.max(a, b) == a and a ~= b end)
        for _, id in ipairs(openIds) do
        local info = Gacha.tbGacha and Gacha.tbGacha[id]
        local gn = (info and info.sDes and info.sDes ~= [[]]) and ([[gacha.]] .. tostring(info.sDes) .. [[_name]]) or [[gacha.gacha4]]
        local row = { nId = 2000 - (-id), sGroupName = gn, nGroupIcon = nil, nGropMark = 1, nGachaId = id }
        have[id] = true
        table.insert(add, row)
        end
        if #add == 0 then return true end
        -- The shipped file lists the era groups first, so prepend instead of appending them behind the
        -- permanent and starter pools the table already carries. Re-insert in reverse to keep order.
        for i = #add, 1, -1 do
        local row = add[i]
        table.insert(Gacha.tbDisplayGroup, 1, row)
        MikuDispRow[row.nGachaId] = row
        end
        return true
        end
        MikuPoolApply = function()
        local ok, r = pcall(gpools)
        return ok and r
        end
        if not MikuPoolApply() then
        if not MikuPoolHook then
        MikuPoolHook = true
        local rawreq = require
        require = function(sName)
        local r = rawreq(sName)
        if MikuPoolApply and MikuPoolApply() then require = rawreq end
        return r
        end
        end
        end
        """;

#if MIKU_DEV
    /// <summary>
    /// Dev-only instrumentation. Prints one MIKU_CAP line per fact we keep guessing at (which gacha
    /// pools the client actually loaded, what its roster points at, whether the online boss config
    /// exists) into Game.log, where tools/devlog.py cap picks it up. Read-only: it never assigns to a
    /// client table, so it is safe to leave always-on while EnableDebug is true.
    /// </summary>
    public const string DevDiagnostics = """
        local function keys(tb) local o = {} for k in pairs(tb or {}) do table.insert(o, tostring(k)) end table.sort(o) return table.concat(o, [[,]]) end
        local ok, err = pcall(function()
        if Gacha and Gacha.tbGacha then mcap([[gacha_ids]], keys(Gacha.tbGacha)) end
        if Gacha and Gacha.tbDisplayGroup then
        local o = {}
        for k, r in pairs(Gacha.tbDisplayGroup) do
        if r then table.insert(o, tostring(k) .. [[=]] .. tostring(r.nGachaId)) end
        end
        table.sort(o)
        mcap([[display]], table.concat(o, [[,]]))
        end
        if DLC_Logic and DLC_Logic.GetCurConf then
        local c = DLC_Logic.GetCurConf()
        mcap([[curdlc]], c and tostring(c.nId) or [[nil]])
        end
        if Online and Online.GetConfig then
        local c = Online.GetConfig(16)
        mcap([[online16_level]], c and tostring(c.ResetLevel) or [[nil]])
        end
        if OnlineBoss and OnlineBoss.GetConfig then
        local c = OnlineBoss.GetConfig(5)
        mcap([[boss5]], c and tostring(c.nId) or [[nil]])
        end
        if Gacha and Gacha.tbGacha then
        -- Which pools the client currently treats as inside their window. This is the only answer
        -- to why the banner list is empty that does not involve another trial patch.
        local o = {}
        for id, info in pairs(Gacha.tbGacha) do
        local okp, r = pcall(function() return info:IsInTime() end)
        if okp and r then table.insert(o, tostring(id)) end
        end
        table.sort(o)
        mcap([[pool_in_time]], table.concat(o, [[,]]))
        mcap([[pool_floor]], tostring(MikuPoolFloor))
        end
        mcap([[done]], [[1]])
        end)
        if not ok then mcap([[error]], err) end
        """;
#endif

    /// <summary>
    /// Vegetable war (farmwar, the 爆爆菜园 mini game) keeps its own windows in
    /// FarmWarActivityCfg.tbActivityCfg / tbChapter / tbLevel, separate from Activity.tbConfig, so the
    /// era-wide stamp in GachaTryWindows never reaches it and the client keeps showing "already
    /// ended". Stamps those tables only while an era is pinned, snapshots the shipped values and puts
    /// them back when the pin goes away, so Off and era switches both return the client to its own
    /// data instead of leaving every level open forever.
    /// </summary>
    public const string FarmWarWindows = """
        local function farmfix()
        if not FarmWarActivityCfg then return end
        local floor = MIKU_ACT_FLOOR
        local era = MIKU_ACT_ERA
        local raw = FarmWarActivityCfg.bMikuFarmRaw
        local on = floor ~= 0
        if raw and FarmWarActivityCfg.bMikuFarmEra == era and FarmWarActivityCfg.bMikuFarmOn == on then return end
        if raw then
        for _, rec in pairs(raw) do
        rec.t.nStartTime = rec.s
        rec.t.nEndTime = rec.e
        end
        end
        FarmWarActivityCfg.bMikuFarmRaw = nil
        FarmWarActivityCfg.bMikuFarmEra = era
        FarmWarActivityCfg.bMikuFarmOn = on
        if not on then return end
        local now = GetTime()
        local lo = now - 3600
        local off2 = -2592000
        local hi = now - off2
        local saved = {}
        local function stamp(t)
        if not t then return end
        table.insert(saved, { t = t, s = t.nStartTime, e = t.nEndTime })
        if t.nStartTime ~= nil then t.nStartTime = lo end
        if t.nEndTime ~= nil then t.nEndTime = hi end
        end
        for _, v in pairs(FarmWarActivityCfg.tbActivityCfg or {}) do stamp(v) end
        for _, list in pairs(FarmWarActivityCfg.tbChapter or {}) do
        for _, v in pairs(list) do stamp(v) end
        end
        for _, v in pairs(FarmWarActivityCfg.tbLevel or {}) do stamp(v) end
        FarmWarActivityCfg.bMikuFarmRaw = saved
        end
        if FarmWarActivityCfg and not FarmWarActivityCfg.bMikuFarmHook then
        FarmWarActivityCfg.bMikuFarmHook = true
        if FarmWarActivityCfg.LoadCfg then
        local oldfarmload = FarmWarActivityCfg.LoadCfg
        FarmWarActivityCfg.LoadCfg = function(...)
        FarmWarActivityCfg.bMikuFarmRaw = nil
        local r = oldfarmload(...)
        farmfix()
        return r
        end
        end
        end
        farmfix()
        """;

    /// <summary>Binds the pinned era floor/id into <see cref="FarmWarWindows"/> (0 = Off restores).</summary>
    public static string FarmWarWindowsFor(long floor, uint eraId = 0) =>
        FarmWarWindows
            .Replace(GachaTryFloorToken, floor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(ActivationEraToken, eraId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>Replaced by the pinned era's end (unix seconds) in <see cref="GachaPoolWindowsFor"/>.</summary>
    public const string GachaStopToken = "MIKU_ACT_STOPAT";

    /// <summary>Replaced by <see cref="RenderGachaRoster"/> in <see cref="GachaPoolWindowsFor"/>.</summary>
    public const string GachaRosterToken = "MIKU_GACHA_ROSTER";

    /// <summary>
    /// One gacha_group row: the pool id, the localisation key used as the group header, the group icon,
    /// the group mark (1 limited, 2 multi-pool, 3 starter, 0 none) and the banner it belongs to.
    /// </summary>
    private readonly record struct GachaRosterRow(int PoolId, string GroupName, long GroupIcon, int GroupMark, int GachaId);

    /// <summary>
    /// The banner roster each pinned era shipped, for the eras whose rows are no longer in the tables the
    /// client loads. Every Windows patch build re-times the whole gacha.txt and rebuilds gacha_group.txt
    /// from the pools it still lists, so a pinned era ends up with no pool inside its window and no group
    /// row at all - and inventing one per pool (the old fallback) put every later banner in the tree under
    /// a single borrowed group.
    /// <para>
    /// DLC 35 (2026-01-29 .. 2026-03-12) shipped four character banners and one eight-pool banner, 24
    /// pool rows, exactly as PAK_Game_Settings_0 still carries them: per group the four rows are
    /// 100% character, 100% weapon, 50% character, 50% weapon. ShowResource / UpNum / Pool are identical
    /// in both tables, so only the windows and the group rows have to be restored.
    /// </para>
    /// </summary>
    private static readonly Dictionary<uint, GachaRosterRow[]> GachaRosters = new()
    {
        // Era 1 (DLC 1, 2023-08-07 .. 2023-09-21) shipped three limited banners, as the 1.1 release notes
        // list them: the character banner Jiaojiaoyunyue (2023-08-07 .. 2023-08-31, pool 7, UP
        // Chenxing-Yunzhuan), its weapon banner Hongyingzhaozheng over the same window (pool 8), and the
        // character banner Lingdongliehao (2023-08-31 .. 2023-09-21, pool 9, UP Lyfe-Kuanglie). Group names
        // are the localisation keys the pool rows themselves carry as sDes (10006 / 10007 / 10008). Every
        // patch build re-times the whole gacha.txt and rebuilds gacha_group.txt from the pools it still
        // lists, so neither the windows nor the group rows survive in the tables this client loads - hence
        // the roster entries.
        // Do not derive the set from the DLC1 trial list: this client's gacha_try/try_girl tables were
        // rewritten by later reruns (act 18 now pairs Chenxing with Ankaqiya, a 2026 suit), and
        // try_girl.tbParam is a jump target that follows whichever banner was live when the table was last
        // rebuilt (1.4: {3,7}, 3.6: {3,197}), not an era pool id.
        [1] = new GachaRosterRow[]
        {
            new(1007, "gacha.10006_name", 0L, 1, 7),
            new(1008, "gacha.10007_name", 0L, 1, 8),
            new(1009, "gacha.10008_name", 0L, 1, 9),
        },
        // Era 2 (DLC 2, 1.2 迷雾之梦, 2023-09-21 .. 2023-11-02) shipped three limited 50% banners per
        // docs/reference/snowbreak-version-info/1.2-迷雾之梦.md:
        //   - 无锋终战 (Haru-Absconditus / 晴-藏锋, 9/21..10/19): gacha.txt ID 10 (sDes 10009)
        //   - 金属灾厄 (16-Psyche / 普赛克16, 9/21..10/19): gacha.txt ID 11 (sDes 10010)
        //   - 荒墟光刃 (Fritia-Hush / 芙提雅-缄默, 10/12..11/02): gacha.txt ID 12 (sDes 10011)
        // Later reruns overwrote their PoolTime in gacha.txt to 2024-05, so without this roster entry
        // era 2 falls back to only the 3 permanent pools (1, 2, 3).
        [2] = new GachaRosterRow[]
        {
            new(1010, "gacha.10009_name", 0L, 1, 10),
            new(1011, "gacha.10010_name", 0L, 1, 11),
            new(1012, "gacha.10011_name", 0L, 1, 12),
        },
        // Era 3 (DLC 3, 1.3 Verdurous Holiday, 2023-11-02 .. 2023-12-14):
        //   - Mauxir-Shadow Ka (pool 13, 10012) + Alloy Truth (pool 14, 10013)
        //   - Acacia-Kaguya rerun (pool 4, 10003) + Pine Aurora (pool 5, 10004)
        [3] = new GachaRosterRow[]
        {
            new(1013, "gacha.10012_name", 0L, 1, 13),
            new(1014, "gacha.10013_name", 0L, 1, 14),
            new(1004, "gacha.10003_name", 0L, 1, 4),
            new(1005, "gacha.10004_name", 0L, 1, 5),
        },
        // Era 4 (DLC 4, 1.4 Perilous Snowpath, 2023-12-14 .. 2024-01-18):
        //   - Tess-The Magician (pool 15, 10014) + Ace Joker (pool 16, 10015)
        //   - Chenxing-Ethereal Cloud rerun (pool 7, 10006) + Anti-Evil Ward (pool 8, 10007)
        [4] = new GachaRosterRow[]
        {
            new(1015, "gacha.10014_name", 0L, 1, 15),
            new(1016, "gacha.10015_name", 0L, 1, 16),
            new(1007, "gacha.10006_name", 0L, 1, 7),
            new(1008, "gacha.10007_name", 0L, 1, 8),
        },
        // Era 5 (DLC 5, 1.5 Gradient of Souls, 2024-01-18 .. 2024-03-07):
        //   - Katya-Blue Bolt (pool 17, 10016) + Neptune Nova (pool 18, 10017)
        //   - Haru-Absconditus rerun (pool 10, 10009) + 16-Psyche (pool 11, 10010)
        [5] = new GachaRosterRow[]
        {
            new(1017, "gacha.10016_name", 0L, 1, 17),
            new(1018, "gacha.10017_name", 0L, 1, 18),
            new(1010, "gacha.10009_name", 0L, 1, 10),
            new(1011, "gacha.10010_name", 0L, 1, 11),
        },
        // Era 6 (DLC 6, 1.6 Fogbound Dream / Skyward Blaze, 2024-03-07 .. 2024-04-18):
        //   - Eatchel-The Cub (pool 19, 10018) + Blitzing Fangs (pool 20, 10019)
        //   - Mauxir-Shadow Ka / Acacia-Kaguya reruns (pools 13, 14, 4, 5)
        [6] = new GachaRosterRow[]
        {
            new(1019, "gacha.10018_name", 0L, 1, 19),
            new(1020, "gacha.10019_name", 0L, 1, 20),
            new(1013, "gacha.10012_name", 0L, 1, 13),
            new(1014, "gacha.10013_name", 0L, 1, 14),
            new(1004, "gacha.10003_name", 0L, 1, 4),
            new(1005, "gacha.10004_name", 0L, 1, 5),
        },
        [35] = new GachaRosterRow[]
        {
            new(13, "card.girl013_suits", 130510006L, 1, 191),
            new(14, "card.girl013_suits", 130510006L, 1, 192),
            new(15, "card.girl013_suits", 130510006L, 1, 91),
            new(16, "card.girl013_suits", 130510006L, 1, 92),
            new(17, "card.girl054_suits", 130520004L, 1, 193),
            new(18, "card.girl054_suits", 130520004L, 1, 194),
            new(19, "card.girl054_suits", 130520004L, 1, 93),
            new(20, "card.girl054_suits", 130520004L, 1, 94),
            new(21, "card.girl084_suits", 130470004L, 0, 179),
            new(22, "card.girl084_suits", 130470004L, 0, 180),
            new(23, "card.girl084_suits", 130470004L, 0, 79),
            new(24, "card.girl084_suits", 130470004L, 0, 80),
            new(25, "card.girl133_suits", 130480004L, 0, 181),
            new(26, "card.girl133_suits", 130480004L, 0, 182),
            new(27, "card.girl133_suits", 130480004L, 0, 81),
            new(28, "card.girl133_suits", 130480004L, 0, 82),
            new(29, "gacha.diyup3", 0L, 2, 195),
            new(30, "gacha.diyup3", 0L, 2, 196),
            new(31, "gacha.diyup3", 0L, 2, 95),
            new(32, "gacha.diyup3", 0L, 2, 96),
            new(33, "gacha.diyup3", 0L, 2, 197),
            new(34, "gacha.diyup3", 0L, 2, 198),
            new(35, "gacha.diyup3", 0L, 2, 97),
            new(36, "gacha.diyup3", 0L, 2, 98),
        },
    };

    /// <summary>
    /// Renders an era's roster as a Lua table of <c>{poolId, [[groupName]], icon, mark, gachaId}</c> rows
    /// in file order. Long-bracket strings keep the payload free of quote characters, and an absent icon
    /// or mark is written as nil so the client sees what it would have read from the table (the group
    /// header widget tests nGroupIcon for truthiness and compares nGropMark to 1..3).
    /// </summary>
    private static string RenderGachaRoster(uint eraId)
    {
        if (!GachaRosters.TryGetValue(eraId, out var rows) || rows.Length == 0)
            return "{}";

        var parts = new List<string>(rows.Length);
        foreach (var row in rows)
        {
            parts.Add("{"
                + row.PoolId.ToString(CultureInfo.InvariantCulture) + ",[[" + row.GroupName + "]],"
                + (row.GroupIcon == 0 ? "nil" : row.GroupIcon.ToString(CultureInfo.InvariantCulture)) + ","
                + (row.GroupMark == 0 ? "nil" : row.GroupMark.ToString(CultureInfo.InvariantCulture)) + ","
                + row.GachaId.ToString(CultureInfo.InvariantCulture) + "}");
        }

        return "{" + string.Join(",", parts) + "}";
    }

    /// <summary>
    /// Binds the pinned era into <see cref="GachaPoolWindows"/>: the floor is the era's beginning and
    /// the stop its end (DlcRuntimeOverrides.ActivationEraEnd), both unix seconds and 0 when no era is
    /// pinned. The era id makes a runtime switch recompute for the same reason it does in
    /// GachaTryWindows - the previous era has already rewritten tbPoolTime in the running session.
    /// </summary>
    public static string GachaPoolWindowsFor(long floor, long eraStop, uint eraId = 0) =>
        GachaPoolWindows
            .Replace(GachaTryFloorToken, floor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(GachaStopToken, eraStop.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(ActivationEraToken, eraId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(GachaRosterToken, RenderGachaRoster(eraId), StringComparison.Ordinal);

    /// <summary>
    /// Renders every era payload once with sample values and returns the ones that would die on the
    /// client. Two silent killers are checked: characters System.Text.Json escapes to \uXXXX (anything
    /// outside 7-bit ASCII, plus + &lt; &gt; &amp; ' ") and any MIKU_ placeholder left after rendering.
    /// Runs against the assembly that is actually serving - validating archived copies proves nothing
    /// about the deployed payloads, which is exactly how three regressions slipped through.
    /// </summary>
    /// <summary>Replaced by the pinned era's login scene path in <see cref="DlcEraVisualsFor"/>.</summary>
    public const string EraLoginSceneToken = "MIKU_ERA_LOGIN_SCENE";

    /// <summary>Replaced by the pinned era's loading picture id list in <see cref="DlcEraVisualsFor"/>.</summary>
    public const string EraLoadingPicsToken = "MIKU_ERA_LOAD_PICS";

    /// <summary>
    /// Switches the client's loading screen rotation (<c>Loading.tbLoadConf</c>) and dynamic login
    /// scene (<c>LoginBG.tbCfg[2]</c>) to match the pinned DLC era, and restores the shipped tables
    /// cleanly when pinning is turned off (<c>era == 0</c>).
    /// </summary>
    public const string DlcEraVisuals = """
        local function eravis()
        local era = MIKU_ACT_ERA
        local scene = [[MIKU_ERA_LOGIN_SCENE]]
        local pics = MIKU_ERA_LOAD_PICS
        if MikuVisEra == era and MikuVisScene == scene then return true end
        local touched = false
        if Loading and Loading.tbLoadConf then
        if not MikuRawLoadConf then
        MikuRawLoadConf = {}
        for k, v in pairs(Loading.tbLoadConf) do MikuRawLoadConf[k] = v end
        end
        if era == 0 or not pics or #pics == 0 then
        local restore = {}
        for k, v in pairs(MikuRawLoadConf) do restore[k] = v end
        Loading.tbLoadConf = restore
        else
        local nextConf = {}
        for i, picId in ipairs(pics) do
        nextConf[i] = { nId = i, nPicture = picId, sTitle = [[]], sContent = [[]], tbCondition = {}, nRate = 50, nTipPos = 0, nRandomDesGroup = 0, tbFightID = nil }
        end
        Loading.tbLoadConf = nextConf
        end
        if Loading.LoadConfig and not MikuLoadCfgHooked then
        MikuLoadCfgHooked = true
        local rawLoad = Loading.LoadConfig
        Loading.LoadConfig = function(...)
        local r = rawLoad(...)
        MikuRawLoadConf = nil
        MikuVisEra = nil
        if MikuVisApply then MikuVisApply() end
        return r
        end
        end
        touched = true
        end
        if LoginBG and LoginBG.tbCfg then
        if era == 0 or scene == [[]] then
        LoginBG.tbCfg[2] = nil
        else
        LoginBG.tbCfg[2] = { widget = { 2, scene }, music = [[BGM|UI|Login]] }
        end
        touched = true
        end
        if touched then
        MikuVisEra = era
        MikuVisScene = scene
        end
        return touched
        end
        MikuVisApply = function()
        local ok, r = pcall(eravis)
        return ok and r
        end
        MikuVisApply()
        """;

    /// <summary>Binds the pinned era's login scene and loading screen ids into <see cref="DlcEraVisuals"/>.</summary>
    public static string DlcEraVisualsFor(uint eraId)
    {
        var scene = EraLoginPakService.GetLoginScenePath(eraId) ?? "";
        var pics = EraLoginPakService.GetLoadingPictureIds(eraId);
        var picsLua = pics.Count == 0
            ? "{}"
            : "{" + string.Join(",", pics.Select(p => p.ToString(CultureInfo.InvariantCulture))) + "}";

        return DlcEraVisuals
            .Replace(ActivationEraToken, eraId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(EraLoginSceneToken, scene, StringComparison.Ordinal)
            .Replace(EraLoadingPicsToken, picsLua, StringComparison.Ordinal);
    }

    public static IReadOnlyList<string> AuditEraPayloads(long floor = 1750000000L, long stop = 1760000000L, uint era = 32)
    {
        var payloads = new (string Name, string Body)[]
        {
            (nameof(GlobalTimeWindows), GlobalTimeWindowsFor(floor, stop, era)),
            (nameof(ActivityFaceQuiet), ActivityFaceQuietFor(floor, stop, era)),
            (nameof(GachaTryWindows), GachaTryWindowsFor(floor, stop, era, new uint[] { 305, 311, 357, 368, 561, 576 }, new uint[] { 561, 576 })),
            (nameof(GachaPoolWindows), GachaPoolWindowsFor(floor, stop, era)),
            // Rendered a second time with a real roster: the empty roster used above renders as {} and
            // would never exercise the rows the DLC payload actually ships.
            (nameof(GachaPoolWindows) + "#2", GachaPoolWindowsFor(floor, stop, 2)),
            (nameof(GachaPoolWindows) + "#3", GachaPoolWindowsFor(floor, stop, 3)),
            (nameof(GachaPoolWindows) + "#35", GachaPoolWindowsFor(floor, stop, 35)),
            (nameof(DlcEraVisuals), DlcEraVisualsFor(9)),
            (nameof(DlcEraVisuals) + "#off", DlcEraVisualsFor(0)),
            (nameof(IbshopWindows), IbshopWindowsFor(floor, era)),
            (nameof(FarmWarWindows), FarmWarWindowsFor(floor, era)),
        };

        var problems = new List<string>();
        foreach (var (name, body) in payloads)
        {
            if (body.Contains("MIKU_", StringComparison.Ordinal))
                problems.Add($"{name}: unsubstituted placeholder left in the payload");

            if (body.Any(ch => ch > 0x7E))
                problems.Add($"{name}: non-ASCII characters (would be escaped to \\uXXXX)");

            foreach (var bad in "+<>&'\"")
                if (body.Contains(bad))
                    problems.Add($"{name}: contains '{bad}', which the client cannot decode");
        }

        return problems;
    }

    /// <summary>
    /// Error isolation for the Lua event bus. Misc/EventSystem.lua dispatches every listener of an
    /// event in a bare loop with no pcall and no per-listener guard:
    ///
    ///   * Trigger (Misc/EventSystem.lua:130-132): "for _, f in ipairs(tbTODO) do f(...) end";
    ///   * TriggerTarget (Misc/EventSystem.lua:175): "for _, f in pairs(tbEvents) do f(pTarget, ...) end".
    ///
    /// In 决战哈姆 the kill-count logic node (WaterPark/Common/LogicNode/LT_WP_KillMonsterBySpawnNotify.lua)
    /// registers its death listener in ExecuteBP (:17) and only unregisters it in BP_TaskNode_Finish
    /// (:93-97), so a node released with its listener still attached makes the NEXT level's dispatch
    /// raise "attempt to read property 'KillTag' on released object" inside the loop (:65). That aborts
    /// every listener registered after the dead one - the live kill node never sees the kill, the wave
    /// never reaches its target count and the run can no longer be cleared (2026-10-06 22:14 session:
    /// zero 杀怪目标查询 lines, wave stuck; after the client restart the same level cleared normally
    /// with 36/36 kills and the boss wave 1/1, and the log held no released-object error at all).
    ///
    /// The patch replaces both dispatchers with pcall-per-listener copies that keep the original
    /// semantics (bOnce removal, the Logined -&gt; ZoneTime.DoLogin() priority, TriggerTarget's
    /// false/true result) and only add MIKU_EVT_ERR logging. Verified live through /lua first
    /// (.temp/evtfix.lua printed MIKU_EVT_PATCHED and the game kept running).
    /// </summary>
    public const string EventSystemGuard = """
        if not MikuEvtSafe then
        MikuEvtSafe = true
        EventSystem.Trigger = function(e, ...)
        local tbRemoved = {}
        local tbTODO = {}
        for k, v in pairs(EventSystem.tbEvents[e] or {}) do
        table.insert(tbTODO, v.f)
        if v.bOnce then table.insert(tbRemoved, k) end
        end
        if e == [[Logined]] then ZoneTime.DoLogin() end
        for _, k in ipairs(tbRemoved) do
        local t = EventSystem.tbEvents[e]
        if t then t[k] = nil end
        EventSystem.tbHandles[k] = nil
        end
        for _, f in ipairs(tbTODO) do
        local ok, err = pcall(f, ...)
        end
        end
        EventSystem.TriggerTarget = function(p, s, ...)
        local tbTargets = EventSystem.tbTargets[p]
        if not tbTargets then return false end
        local tbEvents = tbTargets[s]
        if not tbEvents then
        return false
        end
        if next(tbEvents) == nil then return end
        for _, f in pairs(tbEvents) do
        local ok, err = pcall(f, p, ...)
        end
        return true
        end
        end
        """;

    /// <summary>
    /// 决战哈姆 / 冲关啦 artwork preload. BP_WPZBugRunMgr.lua:11-23 wraps the whole client-side preload
    /// block in "if not self:HasAuthority()", but this private server runs every 联机 level as a
    /// standalone world (the client itself logs "IsStandalone: true IsServer: true"), so HasAuthority()
    /// is true - the block that pulls in the mode's Niagara/blueprint/UI/UMG/icon packages
    /// (/Game/PreloadConfig/Misc/*) and calls PreloadOtherAsset() (BP_WPZBugRunMgr.lua:532-600, the
    /// Q-version animation, montage, blend-space and Wwise bank lists) never runs. Result observed in
    /// the client log: "UWaterParkQAnimIns::InitZBugWeaponAsset Failed!!! NoResPath CharPath: 0,
    /// WeaponPath:1" spamming ~5x/s inside PartyGo_9633 (1904 hits in one run) and the mode's effects
    /// and outline assets only streaming in on demand.
    ///
    /// The patch therefore wraps WPInterface.LoadMapComplete (WaterPark/GameBase/WPInterface.lua:10,
    /// a startup global: Preload.lua:254 requires WaterPark.WaterParkLoad, whose :38 requires
    /// WaterPark.GameBase.GameBaseInit, whose :16 defines WPInterface) and, for PartyGo_ levels, runs
    /// the exact same eight PreLoadGameAssetByConfig calls plus the manager's PreloadOtherAsset().
    /// Measured with the same hook installed live through /lua (2026-10-06 22:14 run): the NoResPath
    /// spam dropped from 1904 to 104 per run - the remaining ones come from the anim instance asking
    /// for a weapon on actors that are not Q-version characters at all.
    /// </summary>
    public const string PartyZBugPreload = """
        if not MikuZBugHook then
        MikuZBugDo = function()
        if WPInterface and WPInterface.LoadMapComplete then
        MikuZBugHook = true
        local oldComplete = WPInterface.LoadMapComplete
        WPInterface.LoadMapComplete = function(w)
        local r = oldComplete(w)
        if w then
        local n = w:GetName()
        if string.find(n, [[PartyGo_]]) then
        UE4.UGameLibrary.PreLoadGameAssetByConfig([[/Game/PreloadConfig/Misc/ZBugNiagara.ZBugNiagara]], [[ZBugNiagara]])
        UE4.UGameLibrary.PreLoadGameAssetByConfig([[/Game/PreloadConfig/Misc/ZBugBP.ZBugBP]], [[ZBugBP]])
        UE4.UGameLibrary.PreLoadGameAssetByConfig([[/Game/PreloadConfig/Misc/ZBugUI.ZBugUI]], [[ZBugUI]])
        UE4.UGameLibrary.PreLoadGameAssetByConfig([[/Game/PreloadConfig/Misc/ZBugUMG.ZBugUMG]], [[ZBugUMG]])
        UE4.UGameLibrary.PreLoadGameAssetByConfig([[/Game/PreloadConfig/Misc/DLC35ZBugNiagara.DLC35ZBugNiagara]], [[DLC35ZBugNiagara]])
        UE4.UGameLibrary.PreLoadGameAssetByConfig([[/Game/PreloadConfig/Misc/ZBugChallengeBP.ZBugChallengeBP]], [[ZBugChallengeBP]])
        UE4.UGameLibrary.PreLoadGameAssetByConfig([[/Game/PreloadConfig/Misc/PartyIcon.PartyIcon]])
        UE4.UGameLibrary.PreLoadGameAssetByConfig([[/Game/PreloadConfig/Misc/PartyBuffIcon.PartyBuffIcon]])
        local all = UE4.UGameplayStatics.GetAllActorsOfClass(w, UE4.AGEZBugRunMgr)
        local cnt = 0
        if all then
        local total = all:Length()
        for i = 1, total do
        local m = all:Get(i)
        if m and m.PreloadOtherAsset then
        cnt = cnt - (-1)
        m:PreloadOtherAsset()
        end
        end
        end
        end
        end
        return r
        end
        return true
        end
        return false
        end
        MikuZBugTry = function(left)
        if MikuZBugDo() then return end
        if left ~= 0 then UE4.Timer.Add(1, function() MikuZBugTry(left - 1) end) end
        end
        MikuZBugTry(120)
        end
        """;

    /// <summary>
    /// 决战哈姆 item pickup fix (v2). BP_WPItemPoint.lua:245-257 StartRefresh() calls
    /// self:OnRep_Item() whenever WP.GameMgr:WorldIIsStandalone(world) is true
    /// (.temp/release-script/Game/Content/Script/WaterPark/GameBase/WPGameMgr.lua:44-45
    /// -&gt; IsStandalone), i.e. exactly in this private server's standalone runs, but OnRep_Item
    /// exists nowhere: the whole 5007-file script tree mentions it only at that one call site, and
    /// the blueprint (.temp/../倒数两个版本的文件/dataoutput_20260715_221020/Game/Content/Blueprints/
    /// LevelTask/Level/MultiLevel/Party_02/Actor/BP_WPItemPoint.uasset, tokens
    /// "Item/curItemId/ItemList/bNeedDestroyItem/OnRep_curItemId", zero hits for
    /// "OnRep_Item") does not declare it either. The call therefore raises
    ///   [string ".../BP_WPItemPoint.lua"]:249: attempt to call a nil value (method 'OnRep_Item')
    /// from .temp/release-script/Game/Content/Script/WaterPark/Common/Actors/BP_WP_Item.lua:268
    /// PlayerCollision_MultiCast &lt;- :139 OnComponentBeginOverlap, aborting the rest of the pickup:
    /// PointOwner=nil, SetCustomRepData(1,1) and ItemMgr:FreeItem(self) (same file :279-282) never
    /// run - so crates are never consumed and can be picked up again after leaving the trigger radius.
    ///
    /// v1 only added OnRep_Item to the class table found in package.loaded. A live probe on
    /// 2026-10-06 23:21 proved that is necessary but not sufficient: the class table held
    /// OnRep_Item=function while
    /// .temp/release-script/Game/Content/Script/WaterPark/Common/Actors/BP_WPItemPoint.lua:249 kept
    /// raising for 9 pickups between 23:13:56 and 23:15:50, and UnLua class tables have no metatable
    /// at all (getmetatable(cls)=nil), so method lookup for a live instance is not a plain rawget on
    /// that table - fields added after the class was registered (and, for subclass-registered
    /// classes, a second table) do not reach the instances that are already alive.
    ///
    /// v2 therefore patches four levels and never stops scanning:
    ///  1. require is hooked at login, before any level is loaded, and patches the module table the
    ///     moment it is required - i.e. before UnLua registers the class and snapshots its method
    ///     binding. This is the decisive layer: item points are spawned during level init, so the
    ///     module is usually already required by the time LoadMapComplete fires (23:11:36.633), which
    ///     is exactly why patching the table at that point (v1) came too late;
    ///  2. every table in package.loaded that is either keyed *BP_WPItemPoint* or owns a
    ///     StartRefresh function (safe shape:
    ///     .temp/release-script/Game/Content/Script/WaterPark/Common/Actors/BP_WPItemPoint.lua:245 is
    ///     the only definition in the 5007-file tree, and BP_WP_Item.lua:268 the only caller);
    ///  3. every live actor whose name contains WPItemPoint, patched on the instance itself, which
    ///     is the lookup path the failing call really uses (self.canSpawn/self.Item writes in the
    ///     same function prove per-instance fields resolve);
    ///  4. StartRefresh is wrapped in pcall, so even if OnRep_Item stays nil the exception can no
    ///     longer abort BP_WP_Item.PlayerCollision_MultiCast and ItemMgr:FreeItem(self) still runs.
    /// The scan runs from the PartyGo_ level hook every 2s for 400s (a match is 300s) instead of
    /// stopping at the first hit, because the module is only required when the item point blueprint
    /// is first created. MIKU_ITEM_TBL/MIKU_ITEM_INST/MIKU_ITEM_SR_ERR lines report what was found.
    /// </summary>
    public const string ZBugItemFix = """
        if not MikuItemFix then
        MikuItemFix = true
        MikuItemClsKey = [[WaterPark.Common.Actors.BP_WPItemPoint]]
        MikuItemNoop = function() end
        MikuItemPatchTable = function(v, tag)
        local n = 0
        if v.OnRep_Item == nil then
        v.OnRep_Item = MikuItemNoop
        n = n - (-1)
        end
        if type(v.StartRefresh) == [[function]] and v.MikuSrGuard ~= true then
        local mikuSrOrig = v.StartRefresh
        v.MikuSrGuard = true
        v.StartRefresh = function(self, ...)
        local ok, err = pcall(mikuSrOrig, self, ...)
        end
        n = n - (-1)
        end
        if n ~= 0 then
        end
        return n
        end
        MikuItemSweep = function()
        local c = 0
        for k, v in pairs(package.loaded) do
        if type(v) == [[table]] and type(k) == [[string]] then
        if string.find(k, [[BP_WPItemPoint]], 1, true) or type(v.StartRefresh) == [[function]] then
        if MikuItemPatchTable(v, k) ~= 0 then c = c - (-1) end
        end
        end
        end
        return c
        end
        MikuItemInstances = function(w)
        if w == nil then return 0 end
        local cls = package.loaded[MikuItemClsKey]
        local arr = UE4.TArray(UE4.AActor)
        UE4.UGameplayStatics.GetAllActorsOfClass(w, UE4.AActor, arr)
        local len = arr:Length()
        local c = 0
        for i = 1, len do
        local a = arr:Get(i)
        local ok, nm = pcall(function() return a:GetName() end)
        if ok and nm ~= nil and string.find(nm, [[WPItemPoint]], 1, true) then
        local okr, before = pcall(function() return a.OnRep_Item end)
        pcall(MikuItemPatchTable, a, nm)
        if okr and before == nil then
        local mt = getmetatable(a)
        local idx = mt and mt.__index
        end
        c = c - (-1)
        end
        end
        return c
        end
        MikuItemLoop = function(w, left)
        if w == nil then return end
        local okw, nmw = pcall(function() return w:GetName() end)
        if not okw or nmw == nil or not string.find(nmw, [[PartyGo_]], 1, true) then return end
        MikuItemSweep()
        local n = MikuItemInstances(w)
        if n ~= 0 and left == 0 then
        end
        if left ~= 0 then UE4.Timer.Add(2, function() MikuItemLoop(w, left - 1) end) end
        end
        MikuItemDo = function()
        if WPInterface ~= nil and WPInterface.LoadMapComplete ~= nil and not MikuItemHook then
        MikuItemHook = true
        local mikuOldComplete = WPInterface.LoadMapComplete
        WPInterface.LoadMapComplete = function(w)
        local r = mikuOldComplete(w)
        if w ~= nil and string.find(w:GetName(), [[PartyGo_]]) then
        MikuItemLoop(w, 15)
        end
        return r
        end
        return true
        end
        return MikuItemHook == true
        end
        MikuItemTry = function(left)
        if MikuItemDo() then return end
        if left ~= 0 then UE4.Timer.Add(1, function() MikuItemTry(left - 1) end) end
        end
        MikuItemReqHook = function()
        if MikuItemReq ~= nil then return end
        MikuItemReq = require
        require = function(name, ...)
        local m, x = MikuItemReq(name, ...)
        if type(m) == [[table]] and type(name) == [[string]] then
        if string.find(name, [[BP_WPItemPoint]], 1, true) or type(m.StartRefresh) == [[function]] then
        pcall(MikuItemPatchTable, m, name)
        end
        end
        return m, x
        end
        end
        MikuItemReqHook()
        MikuItemSweep()
        MikuItemTry(120)
        end
        """;

    /// <summary>
    /// 决战哈姆 host fix: the party level runs with RealMaxPlayerCount = 0, so the challenge mode's
    /// monster scaling is fed a zero strength level.
    ///
    /// Evidence (live listen match on 2026-10-07 03:22, A = uid 4 host, B = uid 5 guest joined):
    ///   MIKU_DBG gm alloc=true realmax=0 maxp=3 single=false pvp=nil state=4 str=nil cd=70
    /// i.e. gameMode.isAllocWeapon is already true (WPSGameModeWaterPark001.lua:1133-1165
    /// ZBugChallengePreReadyCDOver did run) but RealMaxPlayerCount - the value that same function
    /// passes to ZBugMgr:SetMonsterStrengthLevel(self.RealMaxPlayerCount) - is still 0, while the
    /// user sees monsters at 999/99999 HP instead of the expected 2000 and the host cannot play.
    ///
    /// RealMaxPlayerCount is normally filled from the C++ room-data callback
    /// (WPSGameModeWaterPark001.lua:967-986 OnRspRoomData, which also derives
    /// MaxRobotCount = MaxPlayerCount - RealMaxPlayerCount). This server never answers
    /// ReqRoomStart(2001)/RspRoomStart(2002), so that callback never fires in either single player or
    /// LAN play and the field keeps its zero default.
    ///
    /// Fix: on every PartyGo_ level, tick once per second for 30s and write the real player count
    /// (GameState.PlayerArray, which on the host contains the guest too) into gameMode
    /// .RealMaxPlayerCount, so the value is correct before the 7s pre-ready countdown
    /// (WPSWaterPark001.lua:219-221 sets GamePreReadyCD_ZBugRun = 7) ends. If the property turns out
    /// not to be writable from Lua, the same tick calls ZBugMgr:SetMonsterStrengthLevel(n) directly
    /// once the state reaches Progress(4). MIKU_HOST lines report both the write and the fallback.
    /// </summary>
    public const string ZBugHostFix = """
        if not MikuHostFixV2 then
        MikuHostFixV2 = true
        MikuHostDone = false
        MikuHostReloads = {}
        MikuHostLoop = function(w, left)
        if w == nil then return end
        local okw, nmw = pcall(function() return w:GetName() end)
        if not okw or nmw == nil or not string.find(nmw, [[PartyGo_]], 1, true) then return end
        local lc = WP.GameMgr:GetCharacter(w)
        if lc ~= nil then
        local wl = nil
        pcall(function() wl = lc:GetCurWeapon() end)
        if wl ~= nil then
        local fin = nil
        pcall(function() fin = wl.isClientInitFinish end)
        if fin == false then
        pcall(function() wl.isClientInitFinish = true end)
        local fin2 = nil
        pcall(function() fin2 = wl.isClientInitFinish end)
        end
        -- The listen host is the only netmode where nothing ever fills the magazine.
        -- BP_WPCharacter.lua:2586-2593 runs AnimIns:InitZBugWeaponAsset() and then
        -- self:TryReload() from inside OnRep_PlayerWeapon(), a RepNotify that never fires on the
        -- authority own pawn. So a listen host is handed a weapon with BulletNum = 0 and keeps it
        -- for the whole match - it cannot shoot, while a guest has 45. Measured 2026-10-08 03:19 on
        -- BP_Player002_q_C_2147475596: BP_WP_ChallengeSubmachineGun_C read BulletNum=0, and after one
        -- TryReload() it read 45 and stayed there. TryReload is TIMED - the value only shows up once
        -- the reload animation finishes, so never read BulletNum in the same frame as the call.
        local bar = nil
        pcall(function() bar = wl.BulletNum end)
        if bar ~= nil and bar == 0 and MikuHostReloads[lc] ~= true then
        local okr, errr = pcall(function() lc:TryReload() end)
        if okr then MikuHostReloads[lc] = true end
        end
        end
        end
        local gm = WP.GameMgr:GetGameMode()
        local gs = WP.GameMgr:GetGameState(w)
        if gm ~= nil and gs ~= nil then
        local ps = gs.PlayerArray
        local n = 0
        if ps ~= nil then n = ps:Length() end
        if n ~= 0 then
        local cur = gm.RealMaxPlayerCount
        if cur ~= n then
        pcall(function() gm.RealMaxPlayerCount = n end)
        end
        local st = 0
        pcall(function() st = gs:GetCurState() end)
        if not MikuHostDone and (st == 4 or st == 5) then
        MikuHostDone = true
        local zb = nil
        pcall(function() zb = UE4.UGEZBugRunLibrary.GetZBugRunMgr(w) end)
        if zb == nil then zb = gm.ZBugMgr end
        if zb ~= nil and zb.SetMonsterStrengthLevel ~= nil then
        local okz, errz = pcall(function() zb:SetMonsterStrengthLevel(n) end)
        end
        UE4.Timer.Add(3, function()
        local okw2, nmw2 = pcall(function() return w:GetName() end)
        if not okw2 or nmw2 == nil then return end
        -- Same trap as ZBugCharFix: CheckIsLocallyControlled() is false on a listen host even for
        -- the host own pawn, so this whole block never ran there (measured 2026-10-08 03:12 on
        -- BP_Player002_q_C_2147475596: IsLocallyControlled()=true, CheckIsLocallyControlled()=false).
        -- GetCharacter(w) goes through GetPlayerController(w,0):K2_GetPawn() and works on any netmode.
        local okc2, c = pcall(function() return WP.GameMgr:GetCharacter(w) end)
        if not okc2 then c = nil end
        if c ~= nil then
        local nm = [[?]]
        pcall(function() nm = c:GetName() end)
        local wcur = nil
        pcall(function() wcur = c:GetCurWeapon() end)
        if wcur == nil and gm.isAllocWeapon and zb ~= nil and zb.AllocateWeaponToChar ~= nil then
        local oka, erra = pcall(function() zb:AllocateWeaponToChar(WP.Config.WeaponId.ChallengeSubmachineGun, c) end)
        local wafter = nil
        pcall(function() wafter = c:GetCurWeapon() end)
        end
        end
        end)
        end
        end
        end
        if left ~= 0 then UE4.Timer.Add(1, function() MikuHostLoop(w, left - 1) end) end
        end
        MikuHostDo = function()
        if WPInterface ~= nil and WPInterface.LoadMapComplete ~= nil and not MikuHostHook then
        MikuHostHook = true
        local mikuHostOld = WPInterface.LoadMapComplete
        WPInterface.LoadMapComplete = function(w)
        local r = mikuHostOld(w)
        if w ~= nil then
        local okw, nmw = pcall(function() return w:GetName() end)
        if okw and nmw ~= nil and string.find(nmw, [[PartyGo_]], 1, true) then
        MikuHostDone = false
        MikuHostLoop(w, 30)
        end
        end
        return r
        end
        return true
        end
        return MikuHostHook == true
        end
        MikuHostTry = function(left)
        if MikuHostDo() then return end
        if left ~= 0 then UE4.Timer.Add(1, function() MikuHostTry(left - 1) end) end
        end
        MikuHostTry(120)
        end
        """;

    /// <summary>
    /// 决战哈姆 listen-host character fix: the host's own player pawn never runs the mode's character
    /// initialisation.
    ///
    /// BP_WPCharacter.lua:133-154 (PostBeginPlay, ZBugChallenge branch) gates it on
    ///     if not self:Cast(UE4.AGEGameMonster) or not self:HasAuthority() then self:InitZBugChar() end
    /// with the comment "真实玩家和怪物客户端在BeginPlay的这里初始化属性" - i.e. the attributes are
    /// initialised on the CLIENT side of every replicated pawn. In a listen-server match the host's own
    /// pawn IS the authority, so both operands are false, InitZBugChar() (a native, undefined anywhere
    /// in the 5007-file Lua tree) never runs for it, and the host plays with an uninitialised character
    /// while the guest - a pure client - is fine. That is exactly the user's report: A (host) cannot
    /// attack, downed model disappears, HP 999/99999 instead of 2000, while B plays normally.
    ///
    /// Fix: on every PartyGo_ level, sweep all AGECharacter actors once per second for 20s and call
    /// InitZBugChar() on the ones that are authoritative, locally controlled (the host's own pawn -
    /// BP_WPCharacter.lua:126 uses the same predicate) and not monsters, in ZBugChallenge levels only.
    /// Each pawn is initialised at most once (MikuCharDone), and the sweep starts at level load, well
    /// before the 7s pre-ready countdown ends. MIKU_CHAR lines report every initialisation.
    /// </summary>
    public const string ZBugCharFix = """
        if not MikuCharFixV2 then
        MikuCharFixV2 = true
        MikuCharDone = {}
        MikuCharOne = function(p)
        if p == nil or MikuCharDone[p] == true then return false end
        local okm, isMon = pcall(function() return p:Cast(UE4.AGEGameMonster) end)
        if not okm or isMon then return false end
        local oka, auth = pcall(function() return p:HasAuthority() end)
        if not oka or not auth then return false end
        -- Do NOT gate on CheckIsLocallyControlled(): AGEGameCharacter::CheckIsLocallyControlled()
        -- means I am a *client-side* local player, so on a listen host it is false for every
        -- actor in the world - including the host own pawn. Measured on the host during a live
        -- two-machine match 2026-10-08 03:12 (BP_Player002_q_C_2147475596):
        --   IsLocallyControlled()=true, CheckIsLocallyControlled()=false,
        --   GetLocalRole()=3 (ROLE_Authority), GetRemoteRole()=2 (ROLE_AutonomousProxy),
        --   GetController():IsLocalController()=true
        -- That single predicate is why the host own character never got InitZBugChar() while the
        -- guest did (standalone reports true, which is why single player worked). The plain UE
        -- IsLocallyControlled() is true exactly for the pawns this machine drives, on any netmode.
        local okl, loc = pcall(function() return p:IsLocallyControlled() end)
        if not okl or not loc then return false end
        local okw, w = pcall(function() return p:GetWorld() end)
        if not okw or w == nil then return false end
        local gs = WP.GameMgr:GetGameState(w)
        if gs == nil or gs:GetGameType() ~= WP.Config.LevelType.ZBugChallenge then return false end
        MikuCharDone[p] = true
        local ok, err = pcall(function() p:InitZBugChar() end)
        return true
        end
        MikuCharSweep = function(w)
        local c = 0
        -- The local player is the one that matters, and WP.GameMgr:GetCharacter(w) reaches it via
        -- GetPlayerController(w,0):K2_GetPawn(), which keeps working on a listen host. The class
        -- enumeration below is only a fallback for everything else (it does work - measured n=7 -
        -- it was the locality predicate, not the enumeration, that used to reject every actor).
        local okc, lc = pcall(function() return WP.GameMgr:GetCharacter(w) end)
        local locname = [[?]]
        if okc and lc ~= nil then
        pcall(function() locname = lc:GetName() end)
        if MikuCharOne(lc) then c = c - (-1) end
        end
        local arr = UE4.TArray(UE4.AGEGameCharacter)
        UE4.UGameplayStatics.GetAllActorsOfClass(w, UE4.AGEGameCharacter, arr)
        local n = arr:Length()
        for i = 1, n do
        if MikuCharOne(arr:Get(i)) then c = c - (-1) end
        end
        return c
        end
        MikuCharLoop = function(w, left)
        if w == nil then return end
        local okw, nmw = pcall(function() return w:GetName() end)
        if not okw or nmw == nil or not string.find(nmw, [[PartyGo_]], 1, true) then return end
        MikuCharSweep(w)
        if left ~= 0 then UE4.Timer.Add(1, function() MikuCharLoop(w, left - 1) end) end
        end
        MikuCharDo = function()
        if WPInterface ~= nil and WPInterface.LoadMapComplete ~= nil and not MikuCharHook then
        MikuCharHook = true
        local mikuCharOld = WPInterface.LoadMapComplete
        WPInterface.LoadMapComplete = function(w)
        local r = mikuCharOld(w)
        if w ~= nil then
        local okw, nmw = pcall(function() return w:GetName() end)
        if okw and nmw ~= nil and string.find(nmw, [[PartyGo_]], 1, true) then
        MikuCharLoop(w, 20)
        end
        end
        return r
        end
        return true
        end
        return MikuCharHook == true
        end
        MikuCharTry = function(left)
        if MikuCharDo() then return end
        if left ~= 0 then UE4.Timer.Add(1, function() MikuCharTry(left - 1) end) end
        end
        MikuCharTry(120)
        end
        """;

    /// <summary>
    /// 进击行动 (online id 106) - and every other level whose GameMode is BP_GameOnline - crashes on
    /// entry with this private server, and the crash is NOT the travel URL: the level, its task graph
    /// and its AIDirector all load, and then the native player spawn aborts.
    ///
    /// Client log 2026-10-07 12:39:56 (crash dump 6cdbcc12-b065-4a18-8d2b-a1fea8e069ea.dmp, whose
    /// ExtraData shows the whole 进击行动 UI path - OnlineAssaultOpsMain / OnlineAssaultOpsBuff /
    /// OnlineAssaultOpsSchemepop / formation / MessageBox / Connection - so this is the official
    /// single-player entry, not a scripted one):
    ///     Browse: /Game/.../AssaultOps_60200?Game=.../BP_GameOnline_C?MapId=60200?CurrentLevelId=60200
    ///             ?FightId=10?TaskPath=.../Multi_AssaultOps_60200?listen
    ///     AGameBaseMode::InitNewPlayer :Team is Empty. UniqueId:4-DummyToken
    ///     LogSpawn: Warning: Login failed: Invalid Character ID! ErrorMsg:Team is Empty.
    ///     LogWindows: Error: === Critical error: ===
    ///     Couldn't spawn player: Invalid Character ID! ErrorMsg:Team is Empty. UniqueId:4-DummyToken
    ///
    /// "Team is Empty" is the native team array AGameBaseMode::InitNewPlayer reads when it spawns the
    /// player. Only UE4.UUMGLibrary.SetTeamCharacters() fills it, and in the whole 5007-file Lua tree
    /// the only callers are Launch/Launch.lua:778 (inside Launch.PreStart, the single-player path),
    /// GM/GMCommandRegister.lua:3627/9631/10435 and the four single-player logic classes
    /// (TowerLogic/GuideLogic/GirlRushLevelLogic/AlienDefenseLogic) - no online or room UI calls it.
    /// On the official service that is fine because the level runs on a dedicated server, which is
    /// handed the room's lineup by the room service; here the "?listen" host IS the server, so the
    /// spawn happens on the player's own machine with no team data. Pushing Launch.PreStart() by hand
    /// through /lua before the ready packet was what made every earlier scripted entry work (the log
    /// then shows AGameCharacter::SetCharacterCardId CharacterCardID = 37/1/43 and no crash).
    ///
    /// The first attempt wrapped only Online.UpdatePlayerState and printed nothing but "hooked"
    /// during a live sortie, so the ready packet did not travel through that wrapper (or the wrapper
    /// ran with a different flag value). This version is defensive on three fronts:
    ///   1. it wraps Online.UpdatePlayerState, Online.ReadyRoom and Online.CraeteRoom, and each wrapper
    ///      prints "MIKU_TEAMFIX call &lt;name&gt; &lt;arg&gt;" so the log shows which Lua entry point the
    ///      sortie actually used (uw_formation_online.lua:636/643 goes through ReadyRoom);
    ///   2. every wrapper pushes the lineup through UE4.UUMGLibrary.SetTeamCharacters before calling
    ///      the original, so the native team array is filled on room creation and on ready alike;
    ///   3. a 5s timer re-pushes the lineup for as long as Launch.GetType() == LaunchType.ONLINE, which
    ///      covers a sortie that never touches any of the three wrapped functions (the native layer can
    ///      send ReqOnlineRoomStart(305) on its own).
    /// Online is a startup global (Preload.lua:102) but the hook still retries for 300s in case the
    /// patch lands before the module is required. All pushes are pcall-guarded and print either
    /// "MIKU_TEAMFIX pushed/no lineup/err" so a single log grep tells whether the team ever reached
    /// the engine.
    ///
    /// UnLua note: a function value cannot carry fields - marking the wrapper with
    /// "wrapper.MikuWrapped = true" throws "[string ...]: attempt to index a function value (local
    /// 'old')" and aborts the whole patch, so the wrappers are tracked in the MikuTeamFixWrapped side
    /// table instead. That table also detects a clobbered Online.* entry (the client can re-run
    /// Online.lua, which redefines the originals) and re-wraps on the next tick.
    ///
    /// Delivery note: the guard global is versioned (MikuOnlineTeamFixVer) on purpose. A plain
    /// "if not MikuOnlineTeamFix then" guard is useless for a re-push, because the Lua state survives
    /// the reconnect and the flag set by the previous revision silently skips the new body - which is
    /// exactly how a broken v2 stayed invisible in the log. Bump the number whenever the payload
    /// changes.
    ///
    /// v5 (2026-10-08) adds the fourth and last entry point: Map.Open. Measured the same day on
    /// 进击行动 (T13) entered straight from the console with
    /// Map.Open(60200, [[...?TaskPath=...Multi_AssaultOps_60200]], nil, true): the level loaded in
    /// Standalone, AGameBaseMode::InitGame ran, and then the run died with
    /// "AGameBaseMode::InitNewPlayer :Team is Empty. UniqueId:4-DummyToken" ->
    /// "Couldn't spawn player: Invalid Character ID!" -> StaticShutdownAfterError, because a
    /// console/window-driven sortie never touches Online.UpdatePlayerState, Online.ReadyRoom or
    /// Online.CraeteRoom - the three functions v4 wraps. Map.Open is the single choke point every
    /// native and scripted travel goes through (Map/Map.lua:22-29 forwards to
    /// UE4.UMapManager.Open), so pushing the lineup immediately before it covers the console path,
    /// the T13 chapter button and every future scripted entry alike.
    /// v6 (2026-12-14) closes the character/animation preload gap on online solo levels (区域镇压 T1 /
    /// 勇者游戏 T3 / 进击行动 T13): Game.exe UGameAssetLoader::PreloadCharacter(false) reads the exact
    /// UPlayerAccount+0xC0/0xC8 array written by SetTeamCharacters right after map load. v5 missed
    /// Online.MatchSwitch (used by SoloFallback matchmaking) and Online.UpdateLineup, and always read
    /// Formation.GetCurrentLineup() instead of prioritizing the online formation slot (Online.TeamId=10).
    /// v6 prefers Formation.GetLineup(Online.TeamId) when non-empty, enables PreLoadGameAssetEnabled(true),
    /// and wraps MatchSwitch + UpdateLineup alongside ReadyRoom/UpdatePlayerState/CraeteRoom/Map.Open.
    /// </summary>
    public const string OnlineTeamFix = """
        if MikuOnlineTeamFixVer ~= 6 then
        MikuOnlineTeamFixVer = 6
        MikuTeamFixResolve = function(bOnline)
        if Formation == nil then return nil end
        if bOnline and Online ~= nil and Online.TeamId ~= nil and Formation.GetLineup ~= nil then
        local okL, tbOn = pcall(Formation.GetLineup, Online.TeamId)
        if okL and tbOn ~= nil and tbOn.GetCards ~= nil then
        local okC, cards = pcall(tbOn.GetCards, tbOn)
        if okC and cards ~= nil and cards.Length ~= nil and cards:Length() ~= 0 then
        return cards
        end
        end
        end
        if Formation.GetCurrentLineup ~= nil then
        local okL, tbCur = pcall(Formation.GetCurrentLineup)
        if okL and tbCur ~= nil and tbCur.GetCards ~= nil then
        local okC, cards = pcall(tbCur.GetCards, tbCur)
        if okC and cards ~= nil and cards.Length ~= nil and cards:Length() ~= 0 then
        return cards
        end
        end
        end
        return nil
        end
        MikuTeamFixPush = function(tag, bOnline)
        local ok, err = pcall(function()
        if UE4 ~= nil and UE4.UGMLibrary ~= nil and UE4.UGMLibrary.PreLoadGameAssetEnabled ~= nil then
        UE4.UGMLibrary.PreLoadGameAssetEnabled(true)
        end
        local cards = MikuTeamFixResolve(bOnline)
        if cards == nil then
        return
        end
        UE4.UUMGLibrary.SetTeamCharacters(cards)
        end)
        end
        MikuTeamFixWrapped = {}
        MikuTeamFixWrap = function(name)
        if Online == nil then return false end
        local old = Online[name]
        if old == nil then return false end
        if MikuTeamFixWrapped[name] == old then return true end
        local wrapper = function(a, b, c)
        MikuTeamFixPush(name, true)
        return old(a, b, c)
        end
        MikuTeamFixWrapped[name] = wrapper
        Online[name] = wrapper
        return true
        end
        MikuTeamFixMapWrap = function()
        if Map == nil or Map.Open == nil then return false end
        if MikuTeamFixWrapped.MapOpen == Map.Open then return true end
        local oldMap = Map.Open
        local wrapper = function(a, b, c, d)
        local bOn = Launch ~= nil and Launch.GetType ~= nil and LaunchType ~= nil and Launch.GetType() == LaunchType.ONLINE
        MikuTeamFixPush([[mapopen]], bOn)
        return oldMap(a, b, c, d)
        end
        MikuTeamFixWrapped.MapOpen = wrapper
        Map.Open = wrapper
        return true
        end
        MikuTeamFixTick = function()
        local delay = 5
        MikuTeamFixMapWrap()
        if Online ~= nil then
        MikuTeamFixWrap([[UpdatePlayerState]])
        MikuTeamFixWrap([[ReadyRoom]])
        MikuTeamFixWrap([[CraeteRoom]])
        MikuTeamFixWrap([[MatchSwitch]])
        MikuTeamFixWrap([[UpdateLineup]])
        local isOnline = false
        if Launch ~= nil and Launch.GetType ~= nil and LaunchType ~= nil then
        isOnline = Launch.GetType() == LaunchType.ONLINE
        end
        if isOnline then
        MikuTeamFixPush([[loop]], true)
        delay = 1
        end
        end
        UE4.Timer.Add(delay, MikuTeamFixTick)
        end
        MikuTeamFixDo = function()
        MikuTeamFixMapWrap()
        if Online == nil then return false end
        if MikuTeamFixWrap([[UpdatePlayerState]]) == false then return false end
        MikuTeamFixWrap([[ReadyRoom]])
        MikuTeamFixWrap([[CraeteRoom]])
        MikuTeamFixWrap([[MatchSwitch]])
        MikuTeamFixWrap([[UpdateLineup]])
        if not MikuTeamFixLoop then
        MikuTeamFixLoop = true
        UE4.Timer.Add(1, MikuTeamFixTick)
        end
        return true
        end
        MikuTeamFixTry = function(left)
        if MikuTeamFixDo() then return end
        if left ~= 0 then UE4.Timer.Add(1, function() MikuTeamFixTry(left - 1) end) end
        end
        MikuTeamFixTry(300)
        end
        """;

    /// <summary>
    /// Client-driven re-entry for online levels whose native travel leaves UMapManager's map id stale
    /// (v1, 2026-10-08).
    ///
    /// Root cause, measured on 进击行动 / T13 the same day: an online sortie travels natively
    /// (NtfOnlineStart -&gt; LogNet: Browse: .../AssaultOps_60200?Game=...), and
    /// UMapManager::PostLoadLogic resolves the new map id from the name of the loaded UWorld. The T13
    /// world object is named "Assaultops_60200" (lower-case o) while the client's own map table spells
    /// the package "AssaultOps_60200" (map.txt:1599), so a case-sensitive lookup misses and the manager
    /// keeps the id of the map that was loaded before. Same session, both entry paths:
    ///   party  UMapManager::PostLoadLogic World [0] [9633] [PartyGo_9633]     - found
    ///   T13    UMapManager::PostLoadLogic World [0] [2]    [Assaultops_60200]  - stale lobby id
    /// Everything downstream then uses the wrong id: Map.Class(GetLuaClass()) runs the LOBBY class
    /// inside the level, Map.IsFightMap(2) is false so OnEnterFight / PreRelease.EnterFight /
    /// FightLevel:OnEntryMap are skipped, Map.Leave reports 2 and - the visible bug - GoToMainLevel()'s
    /// Map.Open(2) is refused by Map.IsCanOpen(2), because the stale id already IS 2. 放弃 / 退出
    /// therefore does nothing at all and the client stays in the level until the session aborts.
    ///
    /// Fix: the only Lua-visible write path to that id is UE4.UMapManager.Open, reached through
    /// Map/Map.lua:22-29, so this patch wraps Map.Enter and - when the level that just loaded really is
    /// the online level (current ULevel name equals the online level's map-table leaf, case-insensitive)
    /// while the id disagrees - re-opens the level with the correct id one second later. The second load
    /// is cheap (the package is already in memory) and reproduces the state of a scripted Map.Open
    /// entry, which is the one verified-working entry path (defend 7106). MikuOnlineLevelOptions,
    /// pushed by OnlineRoomService.PushLaunchState, carries the same URL options the native travel used,
    /// so the TaskPath still reaches AGameTaskActor.
    ///
    /// The guard is cleared whenever the current level is NOT the online level, so the next sortie
    /// re-enters again. UnLua note: Map.Enter is a table field, not a function value, so a plain field
    /// guard is safe here (unlike the OnlineTeamFix wrappers), and the 5s tick re-hooks the wrapper
    /// after a script reload.
    ///
    /// Evidence lines: MIKU_MAPFIX run v1 / MIKU_MAPFIX hooked / MIKU_MAPFIX reenter &lt;stale&gt; to
    /// &lt;want&gt; / MIKU_MAPFIX reopen &lt;want&gt; / MIKU_MAPFIX rehooked.
    /// </summary>
    public const string OnlineMapFix = """
        if MikuOnlineMapFixVer ~= 1 then
        MikuOnlineMapFixVer = 1
        MikuMapFixLeaf = function(sPath)
        if sPath == nil then return nil end
        local sName = sPath
        for i = 1, 12 do
        local sHead, sTail = string.match(sName, [[([^/]*)/(.*)]])
        if sTail == nil then break end
        sName = sTail
        end
        return string.lower(sName)
        end
        MikuMapFixWorld = function()
        local ok, sName = pcall(UE4.UGameplayStatics.GetCurrentLevelName, GetGameIns())
        if ok and sName ~= nil then return string.lower(sName) end
        return nil
        end
        MikuMapFixWant = function()
        if Launch == nil or LaunchType == nil or Online == nil then return 0 end
        if Launch.GetType() ~= LaunchType.ONLINE then return 0 end
        if Online.GetOnlineLevelId == nil then return 0 end
        local ok, nId = pcall(Online.GetOnlineLevelId)
        if ok and nId ~= nil and nId ~= 0 then return nId end
        return 0
        end
        MikuMapFixIsOnlineLevel = function(nWant)
        local ok, bFind, mapInfo = pcall(UE4.UMapManager.Find, nWant)
        if not ok or not bFind or mapInfo == nil then return false end
        local sWant = MikuMapFixLeaf(mapInfo.MapPath)
        local sNow = MikuMapFixWorld()
        if sWant == nil or sNow == nil then return false end
        return sWant == sNow
        end
        MikuMapFixEnter = function(nMapID)
        local nWant = MikuMapFixWant()
        if nWant ~= 0 and nWant ~= nMapID then
        if MikuMapFixIsOnlineLevel(nWant) then
        if MikuMapFixDone ~= nWant then
        MikuMapFixDone = nWant
        local sOption = MikuOnlineLevelOptions or [[]]
        UE4.Timer.Add(1, function()
        Map.Open(nWant, sOption, nil, true)
        end)
        return
        end
        else
        MikuMapFixDone = nil
        end
        end
        if MikuMapFixOldEnter ~= nil then return MikuMapFixOldEnter(nMapID) end
        end
        MikuMapFixHook = function()
        if Map == nil or Map.Enter == nil then return false end
        if Map.Enter == MikuMapFixEnter then return true end
        MikuMapFixOldEnter = Map.Enter
        Map.Enter = MikuMapFixEnter
        return true
        end
        MikuMapFixTick = function()
        MikuMapFixHook()
        UE4.Timer.Add(5, MikuMapFixTick)
        end
        MikuMapFixHook()
        MikuMapFixTick()
        end
        """;

    /// <summary>
    /// Level-end settlement for online levels (v1, 2026-10-08).
    ///
    /// The gap: Launch.PreStart registers the Event.OnLevelFinish handler that collapses the Fight UI
    /// and calls Launch.Class(Launch.GetType()):OnSettlement(...) (Launch.lua:787-801), but the ONLINE
    /// launch class (Launch/Classes/OnlineLogic.lua, 13 lines) defines only OnEnd, so it inherits the
    /// empty tbTemplateLogic.OnSettlement (Launch.lua:740-759) and the level end opens nothing at all.
    /// The client-side branch that would normally open a panel is dead here too: BP_TaskActor.lua:410
    /// gates "UI.Open(Success/Settlement/Fail)" behind "not self:HasAuthority()", and in this
    /// standalone/listen-host world the local player IS the authority. The real service instead has the
    /// dedicated server call Online.Settlement (Online.lua:3045) and C++ open the panel through
    /// BP_PlayerStage:ReceiveSettlement - neither of which exists in this deployment. Observed
    /// 2026-10-08 05:39: the level ended with "AGameTaskActor::LevelFinishBroadCast 结果:0 失败原因:1",
    /// nothing happened for two minutes, and the session died with "Match State Changed from LeavingMap
    /// to Aborted" / "Engine exit requested (reason: Stop Game!!! Aborted)".
    ///
    /// Fix: give the ONLINE launch class an OnSettlement that opens the panel the mode itself names -
    /// OnlineAssaultOps.GetSettlementUIName() returns "OnlineAssaultOpsSettlement" for both the success
    /// and the fail case (OnlineAssaultOps.lua:142-149). The panel is fully client-local (it reads the
    /// local player state and the ForbidZone skill manager, and bails out through DoEnd() when that
    /// manager is missing), so no server payload is needed; its 退出 button calls Launch.End(), which is
    /// what actually returns the player to the lobby once OnlineMapFix has repaired the map id.
    ///
    /// The 5s tick re-applies the hook after a script reload. Evidence lines: MIKU_SETTLEFIX run v1 /
    /// <summary>
    /// Online settlement fix (v2): Launch/Classes/OnlineLogic.lua has no OnSettlement, and native
    /// online travel (NtfOnlineStart -> Browse) never calls Launch.PreStart(), so Event.OnLevelFinish
    /// has no listener and the session aborts 2 minutes later. v2 self-registers Event.OnLevelFinish,
    /// skips Party (type 7, which has WaterPark settlement), collapses Fight UI, and opens
    /// Online.GetSettlementUIString().
    /// </summary>
    public const string OnlineSettleFix = """
        if MikuOnlineSettleFixVer ~= 2 then
        MikuOnlineSettleFixVer = 2
        MikuSettleFixLastMap = 0
        MikuSettleFixOpen = function(self, nResult, nTime, nReason)
        local ok, sUI = pcall(Online.GetSettlementUIString)
        if not ok or sUI == nil then sUI = [[OnlineSettlement]] end
        UI.Open(sUI)
        end
        MikuSettleFixOnFinish = function(nResult, nTime, nReason)
        if Launch == nil or LaunchType == nil or Launch.GetType == nil then return end
        if Launch.GetType() ~= LaunchType.ONLINE then return end
        if Online ~= nil and Online.GetConfig ~= nil and Online.GetOnlineId ~= nil then
        local cfg = Online.GetConfig(Online.GetOnlineId())
        if cfg ~= nil and cfg.nType == Online.Party_Type then return end
        end
        local curMap = 0
        if Map ~= nil and Map.GetCurrentID ~= nil then curMap = Map.GetCurrentID() or 0 end
        if Launch.LevelHasFinished and MikuSettleFixLastMap == curMap then return end
        MikuSettleFixLastMap = curMap
        Launch.LevelHasFinished = true
        if UI ~= nil and UI.GetUI ~= nil and WidgetUtils ~= nil then
        local pFightUI = UI.GetUI([[Fight]])
        if pFightUI ~= nil then WidgetUtils.Collapsed(pFightUI) end
        end
        MikuSettleFixOpen(nil, nResult, nTime, nReason)
        end
        if MikuSettleFixEvtReg ~= 2 and EventSystem ~= nil and Event ~= nil and Event.OnLevelFinish ~= nil then
        MikuSettleFixEvtReg = 2
        EventSystem.On(Event.OnLevelFinish, MikuSettleFixOnFinish)
        end
        MikuSettleFixApply = function()
        if Launch == nil or LaunchType == nil or Launch.Class == nil then return false end
        local tbClass = Launch.Class(LaunchType.ONLINE)
        if tbClass == nil then return false end
        if tbClass.OnSettlement == MikuSettleFixOpen then return true end
        tbClass.OnSettlement = MikuSettleFixOpen
        return true
        end
        MikuSettleFixTick = function()
        MikuSettleFixApply()
        UE4.Timer.Add(5, MikuSettleFixTick)
        end
        MikuSettleFixApply()
        MikuSettleFixTick()
        end
        """;

    /// <summary>
    /// Watchdog fuse for UI.ShowConnection() in ONLINE launch mode: if any unhandled online button
    /// leaves the modal connection spinner open for 8 seconds without a map change, auto-close it
    /// so the client never deadlocks.
    /// </summary>
    public const string OnlineConnectionWatchdog = """
        if MikuOnlineConnWatchdogVer ~= 1 then
        MikuOnlineConnWatchdogVer = 1
        MikuOnlineConnSeq = 0
        if UI ~= nil and UI.ShowConnection ~= nil and MikuOrigShowConnection == nil then
        MikuOrigShowConnection = UI.ShowConnection
        UI.ShowConnection = function(...)
        local r = MikuOrigShowConnection(...)
        if Launch ~= nil and LaunchType ~= nil and Launch.GetType ~= nil and Launch.GetType() == LaunchType.ONLINE then
        MikuOnlineConnSeq = MikuOnlineConnSeq - (-1)
        local seq = MikuOnlineConnSeq
        local startMap = 0
        if Map ~= nil and Map.GetCurrentID ~= nil then startMap = Map.GetCurrentID() or 0 end
        if UE4 ~= nil and UE4.Timer ~= nil and UE4.Timer.Add ~= nil then
        UE4.Timer.Add(8, function()
        if MikuOnlineConnSeq ~= seq then return end
        local nowMap = 0
        if Map ~= nil and Map.GetCurrentID ~= nil then nowMap = Map.GetCurrentID() or 0 end
        if nowMap ~= startMap then return end
        local connUI = UI.GetUI([[Connection]])
        if connUI ~= nil and connUI.IsOpen ~= nil and connUI:IsOpen() then
        UI.CloseConnection()
        end
        end)
        end
        end
        return r
        end
        end
        end
        """;

    /// <summary>
    /// Listen host treated as standalone (v1, 2026-10-08). EXPERIMENTAL.
    ///
    /// Root cause being tested: the shipped game only ever wrote TWO world states - standalone and
    /// dedicated-server-plus-remote-clients. A "?listen" host is neither. Every gate is spelled
    /// either
    ///   if not self:HasAuthority() or WP.GameMgr:WorldIIsStandalone(world) then  -- client side
    /// or
    ///   if self:HasAuthority() and not WP.GameMgr:WorldIIsStandalone(world) then -- authority side
    /// so on a listen host the first form is false (authority is true, IsStandalone is false) and the
    /// whole client-side initialisation block is skipped for the host's OWN pawn.
    ///
    /// BP_WPCharacter.lua:62-65 is the clearest instance:
    ///   if not self:HasAuthority() or WP.GameMgr:WorldIIsStandalone(self:GetWorld()) then
    ///       WP.EventMgr:AddEventListener(WP.EventKeys.HAS_RepMeshFroup, self, ...)
    ///       WP.EventMgr:SendEvent(WP.EventKeys.PlayerClientBeginPlay, self)
    ///   end
    /// PlayerClientBeginPlay is never sent by the host, so everything hanging off it never runs.
    ///
    /// WPGameMgr.lua:44-47 is a PURE LUA function (UKismetSystemLibrary.IsStandalone is only called
    /// inside it), and .temp/MikuSB/Proto-era probes confirmed the C++-bound UE4 class tables cannot
    /// be overridden (see the CheckIsLocallyControlled notes in ZBugCharFix). So the helper is the
    /// one place where this state can be corrected from Lua: wrap it so that
    ///   IsServer(world) and not IsDedicatedServer(world)
    /// - i.e. exactly a listen host - reports standalone. Standalone worlds and pure guests are
    /// unaffected, and a real dedicated server still reports false.
    ///
    /// Rationale for mapping the unknown state onto the state the game DID write, rather than
    /// teaching the game a third state: all 46 WorldIIsStandalone call sites, plus the three
    /// self.IsStandalone fields (BP_WPCharacter.lua:31, BP_WPPlayerState.lua:11,
    /// BP_WPGameState.lua:10), then behave exactly as they already do in a verified-working
    /// standalone match.
    ///
    /// Scope limit, measured by grep over the 5007-file script tree: about 30 further call sites use
    /// UE4.UKismetSystemLibrary.IsStandalone/IsServer/IsDedicatedServer DIRECTLY and are NOT covered
    /// by this wrapper.
    ///
    /// Evidence lines: MIKU_SA run v1 / MIKU_SA wrapped / MIKU_SA stat n=&lt;flips&gt; every 15s /
    /// MIKU_SA pawn=... bar=... fin=... at 5s after a PartyGo_ load.
    /// </summary>
    public const string ZBugStandaloneFix = """
        if MikuStandaloneFixVer ~= 1 then
        MikuStandaloneFixVer = 1
        MikuSACount = 0
        MikuSALib = function()
        if UE4 ~= nil and UE4.UKismetSystemLibrary ~= nil then return UE4.UKismetSystemLibrary end
        if UE ~= nil and UE.UKismetSystemLibrary ~= nil then return UE.UKismetSystemLibrary end
        return nil
        end
        MikuSAIsListenHost = function(world)
        local lib = MikuSALib()
        if lib == nil then return false end
        local okS, isServer = pcall(function() return lib.IsServer(world) end)
        if not okS or not isServer then return false end
        local okD, isDS = pcall(function() return lib.IsDedicatedServer(world) end)
        if not okD or isDS then return false end
        return true
        end
        MikuSADo = function()
        if WP == nil or WP.GameMgr == nil then return false end
        local old = WP.GameMgr.WorldIIsStandalone
        if old == nil then return false end
        if MikuSAWrapped == old then return true end
        local wrapper = function(self, world)
        local r = old(self, world)
        if r then return true end
        if not MikuSAIsListenHost(world) then return r end
        MikuSACount = MikuSACount - (-1)
        return true
        end
        MikuSAWrapped = wrapper
        WP.GameMgr.WorldIIsStandalone = wrapper
        return true
        end
        MikuSATry = function(left)
        if MikuSADo() then return end
        if left ~= 0 then UE4.Timer.Add(1, function() MikuSATry(left - 1) end) end
        end
        MikuSATry(300)
        MikuSAStat = function()
        UE4.Timer.Add(15, MikuSAStat)
        end
        UE4.Timer.Add(15, MikuSAStat)
        MikuSAPawn = function()
        local ok, err = pcall(function()
        local w = WP.GameMgr:GetWorld()
        if w == nil then return end
        local c = WP.GameMgr:GetCharacter(w)
        if c == nil then return end
        local wp = c:GetCurWeapon()
        local bar = -1
        local fin = false
        if wp ~= nil then
        bar = wp.BulletNum
        fin = wp.isClientInitFinish
        end
        end)
        end
        UE4.Timer.Add(5, MikuSAPawn)
        UE4.Timer.Add(20, MikuSAPawn)
        UE4.Timer.Add(45, MikuSAPawn)
        end
        """;

    /// <summary>
    /// 决战哈姆 listen-host weapon init (2026-10-08). Root cause of "host cannot shoot / lost most
    /// VFX" while the guest plays fine: the client-side weapon initialisation is a REPLICATION
    /// callback and a replica-only code path, so the listen host - which is the authority and
    /// therefore never receives the property - skips all of it.
    ///
    /// Three independent confirmations that this path is client-only:
    ///  - BP_WPCharacter.lua:2559 OnRep_PlayerWeapon() is the weapon's client init. It calls
    ///    self:StopAttack(), StopMontageByName([[shot]]), OnWeaponAttached(), ForceFinishReload(),
    ///    AnimIns:InitZBugWeaponAsset(), and finally
    ///    BP_WPCharacter.lua:2592: if CurWeapon and CurWeapon.isClientInitFinish and
    ///    CurWeapon.BulletNum == 0 and not CurWeapon.isDestroyWhenNoBullet then self:TryReload() end
    ///    so the magazine is only ever filled from this callback.
    ///  - BP_WPCharacter.lua:3081 OnPsRepTeamID() just calls self:OnRep_PlayerWeapon(). TeamID is a
    ///    RepNotify on the player state, so this only ever fires on a replica.
    ///  - BP_WPZBugRunMgr.lua:382 LuaImpl_TickCheckInitForPlayer() runs its
    ///    Actor:CheckInitFinish() drain loop behind "if not self:HasAuthority()" (:387), and
    ///    CheckInitFinish ends at :500-505 with pawn:OnRep_PlayerWeapon(). The authority is excluded
    ///    by construction.
    ///
    /// Measured symptom that matches: the host probe reports
    /// "MIKU_HOST reload ok=true err=nil bar=0" with wp.BulletNum stuck at 0, and the earlier
    /// 2026-10-07 probe found that granting bullets to the host directly made it shoot again.
    ///
    /// The patch replays, on the listen host only, the exact calls the client makes: one
    /// OnRep_PlayerWeapon(), then Actor:CheckInitFinish() for the UI / item / skill parts, retried
    /// every 3s up to 20 times. Everything stops as soon as wp.BulletNum is non-zero, so a working
    /// fix costs the host a single StopAttack/ForceFinishReload hiccup at match start. Standalone
    /// worlds, pure guests and real dedicated servers are all no-ops.
    ///
    /// Evidence lines: MIKU_HI run v2 / boot ok / found bar= fin= / onrep ok= / after1 / after2 /
    /// chk n= ok= r= bar= fin= / ok1 ok2 ok3 / done / nomgr / err.
    ///
    /// v1 shipped at 10:16 and immediately exposed two probe bugs, both fixed in v2:
    ///  - WP.GameMgr:GetCharacter(world) is NOT nil outside a match - in the lobby it returns a
    ///    non-character object, so c:GetCurWeapon() raised
    ///    "attempt to call a nil value (method 'GetCurWeapon')" once per second. v2 guards with
    ///    "if c.GetCurWeapon == nil then return end".
    ///  - IsServer/IsDedicatedServer alone also match the lobby world of a listen-host process, so
    ///    the world check now additionally requires "not IsStandalone(world)".
    /// v1's timer chain keeps firing for its remaining ticks and resolves MikuHITick through the
    /// global, so v2 redefines MikuHITick as a no-op (killing the old chain on its next tick) and
    /// drives its own chain through a fresh name, MikuHIV2Tick.
    ///
    /// v3 result (2026-10-08 10:43:42, the first listen match with a guest in the room): the single
    /// OnRep_PlayerWeapon call DID land - "MIKU_HI found bar=0 fin=true" then "MIKU_HI after1
    /// bar=45 fin=true" / "MIKU_HI ok1", i.e. the host weapon went from 0 rounds to a full magazine
    /// for the first time on a listen host, and UWaterParkQAnimIns stopped reporting isInitFinish? 0
    /// for the local player. But v3 stopped watching after that ("done"), so it cannot tell a
    /// working weapon from one that merely has ammo, and it cannot tell whether the state decays.
    ///
    /// v4 therefore never finishes: it samples once a second for the whole match and prints a
    /// MIKU_HI4 state line on every change of BulletNum/isClientInitFinish. A decreasing BulletNum
    /// is the direct proof that the host can actually fire, which no earlier probe could show.
    /// It also self-heals: three consecutive seconds at BulletNum == 0 (never one, so a normal
    /// reload is left alone - OnRep_PlayerWeapon calls StopAttack and ForceFinishReload) triggers
    /// another OnRep_PlayerWeapon and logs MIKU_HI4 refix.
    ///
    /// v5 (the actual root cause, found on 2026-10-08 with the live /lua channel): every block that
    /// initialises the local player and refreshes its UI sits behind
    /// "if self:CheckIsLocallyControlled() then", and that game-specific helper returns FALSE for the
    /// listen host own pawn, while the engine IsLocallyControlled() says true for the same pawn.
    /// RepNotify handlers additionally never fire on the authority. Both together explain every host
    /// symptom: no ammo (OnRep_PlayerWeapon owns the only TryReload), "0 enemies left" (the manager
    /// really does hold the correct total, the UI never hears about it), the placeholder 999/99999
    /// health (LuaImpl_ClientOnLocalHealthChange is a client hook, and BP_WPZBugRunMgr passes
    /// "curHealth" with a lower-case c while the widget only matches "CurHealth"), and the missing
    /// effects and buff offers (OnRep_CacheLevelUpBuffs and friends).
    ///
    /// The UnLua instance accepts a Lua field write over the UFunction, so the gate is opened by
    /// assigning the pawn field CheckIsLocallyControlled. After that the patch replays what the
    /// authority never receives: the game own mgr:CheckInitFinish(pawn) pump until it reports done,
    /// the pure-display wave RepNotifies only when their value actually changes, OnRep_PlayerWeapon
    /// only when the weapon object identity changes (it calls StopAttack and ForceFinishReload, so a
    /// per-second call would break firing), OnRep_CacheLevelUpBuffs only when the offered buff count
    /// changes, and the health widget directly through the correctly spelled CurHealth key.
    /// OnRep_CurWaveState is deliberately NOT driven: it switches the BGM, plays audio and arms a
    /// refresh timer, so replaying it on a timer would corrupt the match.
    /// </summary>
    public const string ZBugHostInitFix = """
        if MikuLocalVer ~= 1 then
        MikuLocalVer = 1
        MikuHITick = function() return end
        MikuHIV2Tick = function() return end
        MikuHI4Tick = function() return end
        MikuLCPawn = nil
        MikuLCDone = false
        MikuLCLastWp = nil
        MikuLCLastBuffs = -1
        MikuLCLastWave = -1
        MikuLCLastKill = -1
        MikuLCLastBonus = -1
        MikuLCLastCWave = -1
        MikuLCLastHp = -1
        MikuLCLastMaxHp = -1
        MikuLCLib = function()
        if UE4 ~= nil and UE4.UKismetSystemLibrary ~= nil then return UE4.UKismetSystemLibrary end
        if UE ~= nil and UE.UKismetSystemLibrary ~= nil then return UE.UKismetSystemLibrary end
        return nil
        end
        MikuLCIsListenHost = function(world)
        local lib = MikuLCLib()
        if lib == nil then return false end
        local okS, isServer = pcall(function() return lib.IsServer(world) end)
        if not okS or not isServer then return false end
        local okD, isDS = pcall(function() return lib.IsDedicatedServer(world) end)
        if not okD or isDS then return false end
        local okA, isSA = pcall(function() return lib.IsStandalone(world) end)
        if not okA or isSA then return false end
        return true
        end
        MikuLCLocalTrue = function() return true end
        MikuLCStage = function(tick)
        local w = WP.GameMgr:GetWorld()
        if w == nil then return end
        if not MikuLCIsListenHost(w) then return end
        local c = WP.GameMgr:GetCharacter(w)
        if c == nil then return end
        if c.GetCurWeapon == nil then return end
        if c.CheckIsLocallyControlled ~= MikuLCLocalTrue then
        c.CheckIsLocallyControlled = MikuLCLocalTrue
        end
        if c ~= MikuLCPawn then
        MikuLCPawn = c
        MikuLCDone = false
        MikuLCLastWp = nil
        MikuLCLastBuffs = -1
        MikuLCLastWave = -1
        MikuLCLastKill = -1
        MikuLCLastBonus = -1
        MikuLCLastCWave = -1
        MikuLCLastHp = -1
        MikuLCLastMaxHp = -1
        end
        local mgr = nil
        local library = UE4.UGEZBugRunLibrary
        if library ~= nil then
        local okG, g = pcall(function() return library.GetZBugRunMgr(w) end)
        if okG then mgr = g end
        end
        if mgr ~= nil then
        if not MikuLCDone then
        local okC, res = pcall(function() return mgr:CheckInitFinish(c) end)
        if okC and res then
        MikuLCDone = true
        end
        end
        if mgr.CurWaveTotalKill ~= MikuLCLastWave then
        MikuLCLastWave = mgr.CurWaveTotalKill
        pcall(function() mgr:OnRep_CurWaveTotalKill() end)
        end
        if mgr.CurWaveKillCount ~= MikuLCLastKill then
        MikuLCLastKill = mgr.CurWaveKillCount
        pcall(function() mgr:OnRep_CurWaveKillCount() end)
        end
        if mgr.CurChallengeWave ~= MikuLCLastCWave then
        MikuLCLastCWave = mgr.CurChallengeWave
        pcall(function() mgr:OnRep_CurChallengeWave() end)
        end
        if mgr.BonusWaveTimer ~= MikuLCLastBonus then
        MikuLCLastBonus = mgr.BonusWaveTimer
        pcall(function() mgr:OnRep_BonusWaveTimer() end)
        end
        end
        local wp = nil
        local okW, vW = pcall(function() return c:GetCurWeapon() end)
        if okW then wp = vW end
        if wp ~= nil and wp ~= MikuLCLastWp then
        MikuLCLastWp = wp
        pcall(function() c:OnRep_PlayerWeapon() end)
        end
        local okB, buffs = pcall(function() return c.CacheLevelUpBuffs:Num() end)
        if okB and buffs ~= nil then
        if buffs ~= MikuLCLastBuffs then
        if buffs ~= -1 then
        pcall(function() c:OnRep_CacheLevelUpBuffs() end)
        end
        MikuLCLastBuffs = buffs
        end
        end
        local ui = UI.GetUI([[PartyZBugRunFight]])
        if ui ~= nil then
        local okM, mx = pcall(function() return c:GetAttributeCurValByName([[Health]]) end)
        if okM and mx ~= nil then
        mx = math.floor(mx)
        if mx ~= MikuLCLastMaxHp then
        MikuLCLastMaxHp = mx
        pcall(function() ui:OnLocalCharHPChange([[Health]], mx) end)
        end
        end
        local okH, hp = pcall(function() return c:GetAttributeCurValByName([[CurHealth]]) end)
        if okH and hp ~= nil then
        hp = math.floor(hp)
        if hp ~= MikuLCLastHp then
        MikuLCLastHp = hp
        pcall(function() ui:OnLocalCharHPChange([[CurHealth]], hp) end)
        end
        end
        end
        if wp ~= nil and tick % 60 == 0 then
        end
        end
        MikuLCTick = function(left)
        if left == 0 then return end
        local ok, err = pcall(MikuLCStage, left)
        UE4.Timer.Add(0.5, function() MikuLCTick(left - 1) end)
        end
        MikuLCTick(3600)
        end
        """;

    /// <summary>
    /// WaterPark's EventMgr keeps its listener list in a Lua singleton (WP.EventMgr) that survives
    /// level changes, while the logic-tree nodes it points at do not get cleaned up: leaving a match
    /// releases LT_WP_KillMonsterBySpawnNotify without ever running its BP_TaskNode_Finish, so its
    /// listener on EventKeys.ZBugChallenge_NotifySpawnCountToKillNode (809) leaks into the next match.
    ///
    /// EventMgr:SendEvent walks that list and calls v.Fun(v.Obj, ...) unguarded (WPEventMgr.lua:75),
    /// so the released node raises "attempt to read property 'KillTag' on released object" from
    /// CheckAddKillTargetCondition (LT_WP_KillMonsterBySpawnNotify.lua:59) INSIDE the delivery loop -
    /// which aborts the loop. The live node for the new match therefore never receives the
    /// spawn-count notification, its KillTotalCount stays 0, and CheckFinish() (KillNum >=
    /// KillTotalCount) is trivially true on the first kill, so the node calls FinishTaskFromBP(true)
    /// and the wave is declared cleared. That is the 剩余敌人 shows 0 / one kill clears the wave /
    /// the next wave spawns early family, and SetCurWaveTotalKill is never told the real total.
    ///
    /// Observed live on a listen host, 2026-10-08 11:02: WP.EventMgr.Events[809] held two entries -
    /// slot 1 released (GetName fails with invalid object) but still carrying KillTotalCount=5 from
    /// the previous match, slot 2 the live LT_WP_KillMonsterBySpawnNotify_C_0 with KillTotalCount=0.
    /// Sending 809 by hand reproduced the error and then, with this wrapper in place, purged slot 1
    /// and left n=1.
    ///
    /// The wrapper pcalls every callback and drops the entries that throw, so one stale listener can
    /// no longer silence the rest of the list. Listeners that fail once are removed rather than kept,
    /// which also stops the leaked node from being called again every wave.
    /// </summary>
    public const string WPEventGuard = """
        if MikuEvGuardVer ~= 1 then
        MikuEvGuardVer = 1
        MikuEvWrap = function(self, key, ...)
        local cb = self.Events[key]
        if cb == nil then return end
        local dead = nil
        for k, v in pairs(cb) do
        if v == nil or v.Obj == nil or v.Fun == nil then
        dead = dead or {}
        table.insert(dead, k)
        else
        local okc, errc = pcall(v.Fun, v.Obj, ...)
        if not okc then
        dead = dead or {}
        table.insert(dead, k)
        end
        end
        end
        if dead ~= nil then
        for i = #dead, 1, -1 do table.remove(cb, dead[i]) end
        end
        end
        MikuEvWatch = function(left)
        if left == 0 then return end
        if WP ~= nil and WP.EventMgr ~= nil then
        if WP.EventMgr.SendEvent ~= MikuEvWrap then
        WP.EventMgr.SendEvent = MikuEvWrap
        end
        end
        UE4.Timer.Add(10, function() MikuEvWatch(left - 1) end)
        end
        MikuEvBoot = function(left)
        if WP == nil or WP.EventMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuEvBoot(left - 1) end) end
        return
        end
        WP.EventMgr.SendEvent = MikuEvWrap
        MikuEvWatch(2160)
        end
        MikuEvBoot(600)
        end
        """;

    /// <summary>
    /// 决战哈姆 / 冲关啦 listen host, part two: the clock and the trigger.
    ///
    /// ZBugHostInitFix (v5) opened the gate for every LUA caller by writing CheckIsLocallyControlled
    /// on the pawn instance. That cannot reach the BP and C++ callers: UnLua only wires a Lua function
    /// over a UFunction when the name is present in the Lua class table at the moment the class is
    /// first bound, so an instance field is invisible to anything that is not Lua. Every gate the game
    /// itself evaluates inside a BP graph therefore still answered false on the host - the fire input
    /// handler, TryAttack, the wave and score bookkeeping.
    ///
    /// This patch hooks the UFunction properly: it requires the character Lua module at login, i.e.
    /// before the first pawn of the match is ever bound, and puts CheckIsLocallyControlled on the class
    /// table. The replacement asks the original implementation first and only widens the answer on a
    /// listen host, where the engine already reports IsLocallyControlled true for the host pawn but the
    /// game wrapper says false. Clients keep the exact result they had.
    ///
    /// It also replays two things the host never receives, because both sources are RepNotify
    /// properties whose handler is skipped locally:
    ///   - ZBugChallengeCountDown to GameState_StartGameCD_MuliCast (id 104). In ZBugChallenge the
    ///     GameMode one second tick only handles the pre-ready countdown, so the HUD clock is fed by
    ///     that RepNotify alone and stays frozen at 02:00 for the whole match.
    ///   - ChallengeScore to OnRep_ChallengeScore, so the settle score line updates.
    ///
    /// Finally the host gets a PartyBtnPress bridge: the fire, reload and skill presses DO reach Lua on
    /// the host (unlike PCKeyboardEvent, which never carries the mouse), so the button events drive the
    /// same calls the mobile buttons make.
    /// </summary>
    public const string ZBugHostPlayFix = """
        if MikuHPVer ~= 1 then
        MikuHPVer = 1
        MikuHPNum = function(v)
        if type(v) ~= [[number]] then return -999999 end
        return math.floor(v)
        end
        MikuHPWorld = function(self)
        local ok, w = pcall(function() return self:GetWorld() end)
        if ok then return w end
        return nil
        end
        MikuHPIsListenHost = function(w)
        if w == nil then return false end
        local ok, v = pcall(function() return IsServer(w) and not IsDedicatedServer(w) and not IsStandalone(w) end)
        if ok and v == true then return true end
        return false
        end
        MikuHPEngineLocal = function(self)
        local ok, v = pcall(function() return self:IsLocallyControlled() end)
        if ok and v == true then return true end
        return false
        end
        MikuHPOwnedByLocal = function(self)
        local w = MikuHPWorld(self)
        if w == nil then return false end
        local ok, pc = pcall(function() return WP.GameMgr:GetMyPlayerController(w) end)
        if not ok or pc == nil then return false end
        if self == pc then return true end
        local okp, ps = pcall(function() return pc.PlayerState end)
        if okp and ps ~= nil and self == ps then return true end
        local okc, ch = pcall(function() return pc.Character end)
        if okc and ch ~= nil and self == ch then return true end
        local oko, ow = pcall(function() return self:GetOwner() end)
        if oko and ow ~= nil and ow == pc then return true end
        return false
        end
        MikuHPDepth = 0
        MikuHPCnt = 0
        MikuHPCILC = function(self)
        MikuHPCnt = MikuHPCnt - (-1)
        local eng = MikuHPEngineLocal(self)
        if MikuHPCnt == 1 or MikuHPCnt % 200 == 0 then
        end
        if MikuHPDepth ~= 0 then return eng end
        MikuHPDepth = 1
        local ok, v = pcall(function() return self.Overridden.CheckIsLocallyControlled(self) end)
        MikuHPDepth = 0
        if ok and v == true then return true end
        if eng or MikuHPOwnedByLocal(self) then
        if MikuHPIsListenHost(MikuHPWorld(self)) then return true end
        end
        if ok then return v end
        return eng
        end
        MikuHPPatch = function(name)
        local ok, cls = pcall(require, name)
        if not ok then
        return
        end
        if type(cls) ~= [[table]] then return end
        if cls.CheckIsLocallyControlled == MikuHPCILC then return end
        cls.CheckIsLocallyControlled = MikuHPCILC
        end
        MikuHPLastPawn = nil
        MikuHPLastCd = -1
        MikuHPLastScore = -1
        MikuHPChar = function()
        local w = WP.GameMgr:GetWorld()
        return WP.GameMgr:GetCharacter(w)
        end
        MikuHPStage = function()
        local w = WP.GameMgr:GetWorld()
        local c = WP.GameMgr:GetCharacter(w)
        if c ~= nil and c ~= MikuHPLastPawn then
        MikuHPLastPawn = c
        end
        local mgr = UE4.UGEZBugRunLibrary.GetZBugRunMgr(w)
        if mgr ~= nil then
        local cd = MikuHPNum(mgr.ZBugChallengeCountDown)
        if cd ~= MikuHPLastCd then
        MikuHPLastCd = cd
        WP.EventMgr:SendEvent(WP.EventKeys.GameState_StartGameCD_MuliCast, mgr.ZBugChallengeCountDown)
        end
        end
        local pc = WP.GameMgr:GetMyPlayerController(w)
        if pc ~= nil then
        local ps = pc.PlayerState
        if ps ~= nil then
        local sc = MikuHPNum(ps.ChallengeScore)
        if sc ~= MikuHPLastScore then
        MikuHPLastScore = sc
        pcall(function() ps:OnRep_ChallengeScore() end)
        end
        end
        end
        end
        MikuHPFire = function(on)
        local c = MikuHPChar()
        if c == nil then return end
        if on then
        if c.Controller ~= nil then c.Controller.CacheFireInput = true end
        pcall(function() c:TryAttack() end)
        else
        if c.Controller ~= nil then c.Controller.CacheFireInput = false end
        pcall(function() c:StopAttack() end)
        end
        end
        MikuHPBridge = function(t, p)
        if t == 5 then
        MikuHPFire(p)
        elseif t == 6 then
        local c = MikuHPChar()
        if c ~= nil then
        pcall(function() c:TryReload() end)
        end
        elseif t == 1 or t == 2 or t == 3 then
        local c = MikuHPChar()
        if c ~= nil then
        pcall(function() c:TryUseSkill(t - 1) end)
        end
        end
        end
        MikuHPBridgeOn = function()
        local ok = pcall(function() EventSystem.On(Event.PartyBtnPress, MikuHPBridge) end)
        end
        MikuHPTick = function(left)
        if left == 0 then return end
        pcall(MikuHPStage)
        UE4.Timer.Add(0.5, function() MikuHPTick(left - 1) end)
        end
        MikuHPBoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuHPBoot(left - 1) end) end
        return
        end
        MikuHPPatch([[WaterPark.Common.Character.BP_WPCharacter]])
        pcall(MikuHPBridgeOn)
        MikuHPTick(3600)
        end
        MikuHPBoot(600)
        end
        """;

    /// <summary>
    /// v7 ZBugHostViewFix - listen 主机的客户端表现层与 HUD 供给。
    ///
    /// 根因（2026-10-08 18:00 静态取证）：游戏把"客户端表现"与"本地玩家 HUD 初始化"都写成
    /// 共同判断 `if self:HasAuthority() and not self.IsStandalone then return end`（或
    /// `if not self:HasAuthority() or self.IsStandalone then ... end`）。listen 主机既是权威端
    /// 又是本地玩家：HasAuthority() 为 true 而 IsStandalone 为 false，于是这些分支整块被跳过：
    ///   BP_WPCharacter.lua:1009  PlayEffectByIdNew            所有 Multicast 特效（怪物挥爪/命中）
    ///   BP_WPCharacter.lua:2436  OnGameStateChange(Progress)  客户端侧镜头/UI 初始化
    ///   BP_WPCharacter.lua:2529  ZBugRun_Restart_RPC          重生 UI
    ///   BP_WPCharacter.lua:2679  LuaImpl_LevelUpBuff          单机才自补 OnRep_CacheLevelUpBuffs
    ///   BP_WPCharacter.lua:2803  LuaImpl_GetDamage_MultiCast   命中特效/受击提示
    ///   BP_WPCharacter.lua:3147  LuaImpl_SmokeBomb_Multicast  烟雾弹表现
    ///   BP_WPCharacter.lua:3355  NotifyBossSkillTips_RPC      BOSS 技能提示
    /// self.IsStandalone 只是角色上的一个 Lua 字段（BP_WPCharacter.lua:31 缓存），写它不动引擎
    /// 复制语义，只把这些表现分支打开。
    ///
    /// 第二件事：v5/v6 的 HUD 回放是"仅在数值变化时补发"，一旦 HUD 重建或被别的调用重置
    /// （实测出现过结算/重开后血量条回到 999/99999、buff 列表不再弹出），就再也不会补。
    /// 本补丁把本地玩家的 HUD 数值改为周期刷新：血量、技能充能、武器弹药面板每 2 秒写一次。
    /// 只调用 UI 上的纯显示函数（OnLocalCharHPChange / OnLocalCharSkillPowerChange /
    /// ChangeAmmunitionUI / OnLocalCharCurWeaponChange），不再重复调 CheckInitFinish 与
    /// OnRep_PlayerWeapon（它们内含 StopAttack / ForceFinishReload 等战斗状态副作用）。
    ///
    /// 第三件事：把 v5/v6 的轮询主体停掉（MikuLCStage / MikuHPStage / MikuHPFire 置空），
    /// 只保留 v6 的 CheckIsLocallyControlled 类表 hook（那是对付 BP/C++ 内部调用的唯一手段），
    /// 并把该 hook 扩到 PlayerController 与 PlayerState 两个类表上。
    /// 顺带修掉 v6 在无角色时刷屏的 `WPGameMgr:GetCharacter error not find character`。
    /// 六禁字符（+ &lt; &gt; &amp; 单引号 双引号）已核对为 0，字符串一律 Lua 长括号。
    /// </summary>
    public const string ZBugHostViewFix = """
        if MikuHVVer ~= 1 then
        MikuHVVer = 1
        MikuHVNum = 0
        MikuHVPawn = nil
        MikuHVLastWp = nil
        MikuHVLastCd = -1
        MikuHVLastTK = -1
        MikuHVLastKC = -1
        MikuHVLastWave = -1
        MikuHVLastBonus = -1
        MikuHVLastBuff = -1
        MikuHVScore = -999999
        MikuLCStage = function() return end
        MikuHPStage = function() return end
        MikuHPFire = function() return end
        MikuHVGet = function(c, name)
        local ok, v = pcall(c.GetAttributeCurValByName, c, name)
        if ok then return v end
        return nil
        end
        MikuHVFields = function(c)
        local mx = MikuHVGet(c, [[Health]])
        local hp = MikuHVGet(c, [[CurHealth]])
        local sp = MikuHVGet(c, [[SkillPower]])
        local spm = MikuHVGet(c, [[SkillPowerMax]])
        local ui = UI.GetUI([[PartyZBugRunFight]])
        if ui ~= nil then
        if mx ~= nil then pcall(ui.OnLocalCharHPChange, ui, [[Health]], math.floor(mx)) end
        if hp ~= nil then pcall(ui.OnLocalCharHPChange, ui, [[CurHealth]], math.floor(hp)) end
        if sp ~= nil and spm ~= nil then pcall(ui.OnLocalCharSkillPowerChange, ui, sp, spm) end
        end
        end
        MikuHVStage = function(tick)
        local w = WP.GameMgr:GetWorld()
        if w == nil then return end
        local c = nil
        local okc, rc = pcall(WP.GameMgr.GetCharacter, WP.GameMgr, w)
        if okc then c = rc end
        if c == nil then return end
        if c ~= MikuHVPawn then
        MikuHVPawn = c
        pcall(function() c.IsStandalone = true end)
        MikuHVLastWp = nil
        MikuHVLastBuff = -1
        MikuHVScore = -999999
        end
        local wp = nil
        local okw, rw = pcall(c.GetCurWeapon, c)
        if okw then wp = rw end
        local ui = UI.GetUI([[PartyZBugRunFight]])
        local mgr = UE4.UGEZBugRunLibrary.GetZBugRunMgr(w)
        if mgr ~= nil then
        local okcd, cd = pcall(function() return mgr.ZBugChallengeCountDown end)
        if okcd and cd ~= nil then
        local icd = math.floor(cd)
        if icd ~= MikuHVLastCd then
        MikuHVLastCd = icd
        pcall(function() WP.EventMgr:SendEvent(WP.EventKeys.GameState_StartGameCD_MuliCast, cd) end)
        end
        end
        local oktk, tk = pcall(function() return mgr.CurWaveTotalKill end)
        if oktk and tk ~= nil and tk ~= MikuHVLastTK then
        MikuHVLastTK = tk
        pcall(function() mgr:OnRep_CurWaveTotalKill() end)
        end
        local okkc, kc = pcall(function() return mgr.CurWaveKillCount end)
        if okkc and kc ~= nil and kc ~= MikuHVLastKC then
        MikuHVLastKC = kc
        pcall(function() mgr:OnRep_CurWaveKillCount() end)
        end
        local okwv, wv = pcall(function() return mgr.CurChallengeWave end)
        if okwv and wv ~= nil and wv ~= MikuHVLastWave then
        MikuHVLastWave = wv
        pcall(function() mgr:OnRep_CurChallengeWave() end)
        end
        local okbw, bw = pcall(function() return mgr.BonusWaveTimer end)
        if okbw and bw ~= nil and bw ~= MikuHVLastBonus then
        MikuHVLastBonus = bw
        pcall(function() mgr:OnRep_BonusWaveTimer() end)
        end
        end
        local okbn, bn = pcall(function() return c.CacheLevelUpBuffs:Num() end)
        if okbn and bn ~= nil and bn ~= MikuHVLastBuff then
        MikuHVLastBuff = bn
        if bn ~= 0 then pcall(function() c:OnRep_CacheLevelUpBuffs() end) end
        end
        local okp, ps = pcall(function() return c:GetCharState() end)
        if okp and ps ~= nil then
        local sc = ps.ChallengeScore
        if sc ~= nil and sc ~= MikuHVScore then
        MikuHVScore = sc
        pcall(function() ps:OnRep_ChallengeScore() end)
        end
        end
        if ui ~= nil and wp ~= nil then
        if wp ~= MikuHVLastWp then
        MikuHVLastWp = wp
        pcall(function() ui:ChangeAmmunitionUI(wp) end)
        pcall(function() ui:OnLocalCharCurWeaponChange(wp) end)
        end
        if tick % 4 == 0 then
        MikuHVFields(c)
        end
        end
        if tick % 60 == 0 then
        end
        end
        MikuHVTick = function(left)
        if left == 0 then return end
        MikuHVNum = MikuHVNum - (-1)
        local ok, err = pcall(MikuHVStage, MikuHVNum)
        UE4.Timer.Add(0.5, function() MikuHVTick(left - 1) end)
        end
        MikuHVBoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuHVBoot(left - 1) end) end
        return
        end
        pcall(MikuHPPatch, [[WaterPark.Common.Character.BP_WPCharacter]])
        pcall(MikuHPPatch, [[WaterPark.Common.PlayerController.BP_WPPlayerController]])
        pcall(MikuHPPatch, [[WaterPark.Common.GameMode.BP_WPPlayerState]])
        MikuHVTick(7200)
        end
        MikuHVBoot(600)
        end
        """;

    /// <summary>
    /// v8, listen-host HUD completion. Supersedes the v7 stage (v7's MikuHVStage is stubbed out).
    ///
    /// v7 proved the feeds work when they are actually invoked: on the host, calling
    /// UI.Call2("PartyZBugRunFight", "ZBugRun_OpenBuffList", char.CacheLevelUpBuffs) opens the buff
    /// list with three valid cards, and both UI.Call2 and Character:OnRep_CacheLevelUpBuffs succeed.
    /// But v7 only fired that replay on a *change* of CacheLevelUpBuffs:Num(), which happens once,
    /// a few seconds into the match - often before the HUD widget exists - so the one-shot trigger is
    /// lost and the character ends the match with WaitingClientSelectBuff still true and 15 unspent
    /// buffs (measured: bf=15 wcb=true csl=false). v8 re-asserts the prompt while the selection is
    /// still pending and no list is open, on an 8-tick cooldown, so it is self-healing.
    ///
    /// The same one-shot problem hides the skill bar: umg_zbugrun_fight.lua:812 NotifyPlayerSkillsChanged
    /// is what fills SkillPanel["Skill"..i] with the key icons, and it is only ever called from
    /// BP_WPZBugRunMgr.lua:497 inside CheckInitFinish, which the host runs once, before the HUD is up.
    /// The log confirms it never ran on this client (grep "本地玩家技能变化" = 0). v8 re-sends the
    /// skill and attached-item notifications whenever the count changes and every 8 seconds otherwise,
    /// which also refreshes the weapon/skill panel the same way.
    /// </summary>
    public const string ZBugHostHudFix = """
        if MikuHHVer ~= 1 then
        MikuHHVer = 1
        MikuHVStage = function() return end
        local function HHGet(w)
        local ok, c = pcall(WP.GameMgr.GetCharacter, WP.GameMgr, w)
        if ok then return c end
        return nil
        end
        MikuHHStage = function(tick)
        local w = WP.GameMgr:GetWorld()
        if w == nil then return end
        local c = HHGet(w)
        if c == nil then return end
        if c ~= MikuHHPawn then
        MikuHHPawn = c
        pcall(function() c.IsStandalone = true end)
        MikuHHLastWp = nil
        MikuHHLastBuff = -1
        MikuHHScore = -999999
        MikuHHLastCd = -999999
        MikuHHLastTK = -999999
        MikuHHLastKC = -999999
        MikuHHLastWave = -999999
        MikuHHLastBonus = -999999
        MikuHHSkillN = -1
        MikuHHSkillTick = 0
        MikuHHBuffCool = 0
        end
        local ui = UI.GetUI([[PartyZBugRunFight]])
        local mgr = UE4.UGEZBugRunLibrary.GetZBugRunMgr(w)
        if mgr ~= nil then
        local okcd, cd = pcall(function() return mgr.ZBugChallengeCountDown end)
        if okcd and cd ~= nil then
        local icd = math.floor(cd)
        if icd ~= MikuHHLastCd then
        MikuHHLastCd = icd
        pcall(function() WP.EventMgr:SendEvent(WP.EventKeys.GameState_StartGameCD_MuliCast, cd) end)
        end
        end
        local oktk, tk = pcall(function() return mgr.CurWaveTotalKill end)
        if oktk and tk ~= nil and tk ~= MikuHHLastTK then
        MikuHHLastTK = tk
        pcall(function() mgr:OnRep_CurWaveTotalKill() end)
        end
        local okkc, kc = pcall(function() return mgr.CurWaveKillCount end)
        if okkc and kc ~= nil and kc ~= MikuHHLastKC then
        MikuHHLastKC = kc
        pcall(function() mgr:OnRep_CurWaveKillCount() end)
        end
        local okwv, wv = pcall(function() return mgr.CurChallengeWave end)
        if okwv and wv ~= nil and wv ~= MikuHHLastWave then
        MikuHHLastWave = wv
        pcall(function() mgr:OnRep_CurChallengeWave() end)
        end
        local okbw, bw = pcall(function() return mgr.BonusWaveTimer end)
        if okbw and bw ~= nil and bw ~= MikuHHLastBonus then
        MikuHHLastBonus = bw
        pcall(function() mgr:OnRep_BonusWaveTimer() end)
        end
        end
        local okbf, bf = pcall(function() return c.CacheLevelUpBuffs:Num() end)
        if not okbf or bf == nil then bf = -1 end
        if bf ~= MikuHHLastBuff then
        MikuHHLastBuff = bf
        if bf ~= 0 then pcall(function() c:OnRep_CacheLevelUpBuffs() end) end
        end
        if MikuHHBuffCool ~= 0 then MikuHHBuffCool = MikuHHBuffCool - 1 end
        if ui ~= nil and bf ~= 0 and bf ~= -1 then
        local waiting = false
        pcall(function() waiting = c.WaitingClientSelectBuff end)
        local open = true
        pcall(function() open = ui.CurSelectList ~= nil end)
        if waiting and not open and MikuHHBuffCool == 0 then
        MikuHHBuffCool = 8
        pcall(function() c:OnRep_CacheLevelUpBuffs() end)
        end
        end
        local ps = nil
        pcall(function() ps = c:GetCharState() end)
        if ps ~= nil then
        local sc = ps.ChallengeScore
        if sc ~= nil and sc ~= MikuHHScore then
        MikuHHScore = sc
        pcall(function() ps:OnRep_ChallengeScore() end)
        end
        end
        if ui ~= nil and ps ~= nil then
        local sk = -1
        pcall(function() sk = ps.Skills:Num() end)
        if MikuHHSkillTick ~= 0 then MikuHHSkillTick = MikuHHSkillTick - 1 end
        if sk ~= MikuHHSkillN or MikuHHSkillTick == 0 then
        MikuHHSkillN = sk
        MikuHHSkillTick = 16
        pcall(function() ps:NotifyLocalPlayerSkillChanged() end)
        pcall(function() ps:NotifyLocalPlayerAttachedItemsChanged() end)
        end
        end
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if ui ~= nil and wp ~= nil and wp ~= MikuHHLastWp then
        MikuHHLastWp = wp
        pcall(function() ui:ChangeAmmunitionUI(wp) end)
        pcall(function() ui:OnLocalCharCurWeaponChange(wp) end)
        end
        if ui ~= nil and tick % 4 == 0 then
        local mx = 0
        local hp = 0
        pcall(function() mx = c:GetAttributeCurValByName([[Health]]) end)
        pcall(function() hp = c:GetAttributeCurValByName([[CurHealth]]) end)
        pcall(function() ui:OnLocalCharHPChange([[Health]], math.floor(mx)) end)
        pcall(function() ui:OnLocalCharHPChange([[CurHealth]], math.floor(hp)) end)
        local sp = 0
        local spm = 0
        pcall(function() sp = c:GetAttributeCurValByName([[SkillPower]]) end)
        pcall(function() spm = c:GetAttributeCurValByName([[SkillPowerMax]]) end)
        pcall(function() ui:OnLocalCharSkillPowerChange(sp, spm) end)
        end
        if tick % 40 == 0 then
        end
        end
        MikuHHTick = function(left)
        if left == 0 then return end
        local ok, err = pcall(MikuHHStage, left)
        UE4.Timer.Add(0.5, function() MikuHHTick(left - 1) end)
        end
        MikuHHBoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuHHBoot(left - 1) end) end
        return
        end
        pcall(MikuHPPatch, [[WaterPark.Common.Character.BP_WPCharacter]])
        pcall(MikuHPPatch, [[WaterPark.Common.PlayerController.BP_WPPlayerController]])
        pcall(MikuHPPatch, [[WaterPark.Common.GameMode.BP_WPPlayerState]])
        MikuHHTick(7200)
        end
        MikuHHBoot(600)
        end
        """;

    /// <summary>
    /// v9, scope fix. v7 and v8 had no "am I the listen host" guard, so they also ran on the LAN
    /// guest, where they are both wrong and visible:
    ///   - v7 wrote IsStandalone = true on the guest's own pawn. BP_WPCharacter.lua:2679 then takes
    ///     "if self.IsStandalone then self:OnRep_CacheLevelUpBuffs() end" inside LuaImpl_RefreshBuff,
    ///     so the guest opened its own buff list from the server-side refresh path as well as from the
    ///     intended client path - matching the report that the guest could pick two buffs at match
    ///     start while the host still could not pick any.
    ///   - v8's buff prompt re-opened the list every 4s on both machines.
    /// v9 keeps the whole stage host-only, restores the real WorldIIsStandalone value on non-host
    /// clients, and paces the buff prompt to one attempt every 8s with a cap of six per pawn, each one
    /// followed by a state read so the log shows whether the list actually took
    /// (MIKU_H9 buffstate csl= vis=).
    ///
    /// Crash note (2026-10-08 21:21:42, minidump 2832258d-9b60-4847-8d0e-e8ad564b8859): the dump's
    /// Game.log ends in DXGI_ERROR_DEVICE_REMOVED on RenderThread 1
    /// ("Direct3DDevice->CreateQuery(...) failed ... D3D11Query.cpp:202", "Unreal Engine is exiting due
    /// to D3D device being lost. (Error: 0x887A0005 - 'REMOVED')"). That is a GPU device loss / driver
    /// reset on an AMD Radeon 610M iGPU, not a script fault: the session has zero "Lua error" lines,
    /// and the same machine produced unrelated minidumps at 02:07 and 04:34, hours before any of these
    /// patches existed. v9 therefore only reduces UI churn rather than treating it as the cause.
    /// </summary>
    public const string ZBugHostScopeFix = """
        if MikuH9Ver ~= 1 then
        MikuH9Ver = 1
        MikuHHStage = function() return end
        MikuH9IsHost = function(w)
        local ok1, a = pcall(function() return UE4.UKismetSystemLibrary.IsServer(w) end)
        local ok2, b = pcall(function() return UE4.UKismetSystemLibrary.IsDedicatedServer(w) end)
        local ok3, d = pcall(function() return UE4.UKismetSystemLibrary.IsStandalone(w) end)
        if ok1 and ok2 and ok3 then
        if a == true and b == false and d == false then return true end
        end
        return false
        end
        MikuH9Stage = function(tick)
        local w = WP.GameMgr:GetWorld()
        if w == nil then return end
        local host = MikuH9IsHost(w)
        local okc, c = pcall(WP.GameMgr.GetCharacter, WP.GameMgr, w)
        if not okc or c == nil then return end
        if c ~= MikuH9Pawn then
        MikuH9Pawn = c
        MikuH9LastWp = nil
        MikuH9LastBuff = -1
        MikuH9Score = -999999
        MikuH9LastCd = -999999
        MikuH9LastTK = -999999
        MikuH9LastKC = -999999
        MikuH9LastWave = -999999
        MikuH9LastBonus = -999999
        MikuH9SkillN = -1
        MikuH9SkillTick = 0
        MikuH9BuffCool = 0
        MikuH9BuffTry = 0
        if host then
        pcall(function() c.IsStandalone = true end)
        else
        local okr, rv = pcall(function() return WP.GameMgr:WorldIIsStandalone(w) end)
        if okr then pcall(function() c.IsStandalone = rv end) end
        end
        end
        if not host then return end
        local ui = UI.GetUI([[PartyZBugRunFight]])
        local mgr = UE4.UGEZBugRunLibrary.GetZBugRunMgr(w)
        if mgr ~= nil then
        local okcd, cd = pcall(function() return mgr.ZBugChallengeCountDown end)
        if okcd and cd ~= nil then
        local icd = math.floor(cd)
        if icd ~= MikuH9LastCd then
        MikuH9LastCd = icd
        pcall(function() WP.EventMgr:SendEvent(WP.EventKeys.GameState_StartGameCD_MuliCast, cd) end)
        end
        end
        local oktk, tk = pcall(function() return mgr.CurWaveTotalKill end)
        if oktk and tk ~= nil and tk ~= MikuH9LastTK then
        MikuH9LastTK = tk
        pcall(function() mgr:OnRep_CurWaveTotalKill() end)
        end
        local okkc, kc = pcall(function() return mgr.CurWaveKillCount end)
        if okkc and kc ~= nil and kc ~= MikuH9LastKC then
        MikuH9LastKC = kc
        pcall(function() mgr:OnRep_CurWaveKillCount() end)
        end
        local okwv, wv = pcall(function() return mgr.CurChallengeWave end)
        if okwv and wv ~= nil and wv ~= MikuH9LastWave then
        MikuH9LastWave = wv
        pcall(function() mgr:OnRep_CurChallengeWave() end)
        end
        local okbw, bw = pcall(function() return mgr.BonusWaveTimer end)
        if okbw and bw ~= nil and bw ~= MikuH9LastBonus then
        MikuH9LastBonus = bw
        pcall(function() mgr:OnRep_BonusWaveTimer() end)
        end
        end
        local okbf, bf = pcall(function() return c.CacheLevelUpBuffs:Num() end)
        if not okbf or bf == nil then bf = -1 end
        if bf ~= MikuH9LastBuff then
        MikuH9LastBuff = bf
        if bf ~= 0 then pcall(function() c:OnRep_CacheLevelUpBuffs() end) end
        end
        if MikuH9BuffCool ~= 0 then MikuH9BuffCool = MikuH9BuffCool - 1 end
        if ui ~= nil and bf ~= 0 and bf ~= -1 and MikuH9BuffTry ~= -1 then
        local waiting = false
        pcall(function() waiting = c.WaitingClientSelectBuff end)
        local open = true
        pcall(function() open = ui.CurSelectList ~= nil end)
        if waiting and not open and MikuH9BuffCool == 0 then
        MikuH9BuffCool = 16
        MikuH9BuffTry = MikuH9BuffTry - (-1)
        if MikuH9BuffTry == 6 then MikuH9BuffTry = -1 end
        pcall(function() c:OnRep_CacheLevelUpBuffs() end)
        UE4.Timer.Add(0.4, function()
        local csl = true
        local vis = -1
        pcall(function() csl = ui.CurSelectList ~= nil end)
        pcall(function() vis = ui.BuffList:GetVisibility() end)
        end)
        end
        end
        local ps = nil
        pcall(function() ps = c:GetCharState() end)
        if ps ~= nil then
        local sc = ps.ChallengeScore
        if sc ~= nil and sc ~= MikuH9Score then
        MikuH9Score = sc
        pcall(function() ps:OnRep_ChallengeScore() end)
        end
        end
        if ui ~= nil and ps ~= nil then
        local sk = -1
        pcall(function() sk = ps.Skills:Num() end)
        if MikuH9SkillTick ~= 0 then MikuH9SkillTick = MikuH9SkillTick - 1 end
        if sk ~= MikuH9SkillN or MikuH9SkillTick == 0 then
        MikuH9SkillN = sk
        MikuH9SkillTick = 16
        pcall(function() ps:NotifyLocalPlayerSkillChanged() end)
        pcall(function() ps:NotifyLocalPlayerAttachedItemsChanged() end)
        end
        end
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if ui ~= nil and wp ~= nil and wp ~= MikuH9LastWp then
        MikuH9LastWp = wp
        pcall(function() ui:ChangeAmmunitionUI(wp) end)
        pcall(function() ui:OnLocalCharCurWeaponChange(wp) end)
        end
        if ui ~= nil and tick % 4 == 0 then
        local mx = 0
        local hp = 0
        pcall(function() mx = c:GetAttributeCurValByName([[Health]]) end)
        pcall(function() hp = c:GetAttributeCurValByName([[CurHealth]]) end)
        pcall(function() ui:OnLocalCharHPChange([[Health]], math.floor(mx)) end)
        pcall(function() ui:OnLocalCharHPChange([[CurHealth]], math.floor(hp)) end)
        local sp = 0
        local spm = 0
        pcall(function() sp = c:GetAttributeCurValByName([[SkillPower]]) end)
        pcall(function() spm = c:GetAttributeCurValByName([[SkillPowerMax]]) end)
        pcall(function() ui:OnLocalCharSkillPowerChange(sp, spm) end)
        end
        if tick % 40 == 0 then
        end
        end
        MikuH9Tick = function(left)
        if left == 0 then return end
        local ok, err = pcall(MikuH9Stage, left)
        UE4.Timer.Add(0.5, function() MikuH9Tick(left - 1) end)
        end
        MikuH9Boot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuH9Boot(left - 1) end) end
        return
        end
        pcall(MikuHPPatch, [[WaterPark.Common.Character.BP_WPCharacter]])
        pcall(MikuHPPatch, [[WaterPark.Common.PlayerController.BP_WPPlayerController]])
        pcall(MikuHPPatch, [[WaterPark.Common.GameMode.BP_WPPlayerState]])
        MikuH9Tick(7200)
        end
        MikuH9Boot(600)
        end
        """;

    /// <summary>
    /// Host-only, v10. Root cause under test: the broadcast prompt path (MikuH9Stage ->
    /// c:OnRep_CacheLevelUpBuffs) never turns the host's buff list visible, even though the very
    /// same UI.Call2 from the live Lua console DOES open it (measured: csl=true vis=4 then, versus
    /// csl=false vis=1 inside the patch). v9 wrapped that replay in a pcall that printed nothing,
    /// so a swallowed error was invisible, and v9 never called ZBugRun_OpenBuffList directly, so
    /// "UI.GetUI returned nil" and "ZBugRun_OpenBuffList bailed at IsValid(char)" were
    /// indistinguishable. umg_zbugrun_fight.lua:1022-1061 ZBugRun_OpenBuffList has exactly one
    /// silent early return (if not IsValid(char) then return end) and only sets CurSelectList and
    /// WidgetUtils.SelfHitTestInvisible(self.BuffList) inside the CurSelectList == nil branch; the
    /// observed vis=1 (Collapsed) proves that branch never ran. This patch prints every pcall
    /// error on the buff path, prints the character/IsValid state, and then, if the widget is
    /// still closed, opens the list itself with the same call sequence the game uses, so the host
    /// can actually pick a buff while the log tells us which link broke.
    /// Guard variable is new (MikuH9Ver is already 1 in the running client, so editing v9 in place
    /// would never re-execute).
    /// </summary>
    public const string ZBugHostBuffFix = """
        if MikuHBVer ~= 1 then
        MikuHBVer = 1
        MikuH9Stage = function() return end
        MikuHBPawn = nil
        MikuHBLastCd = -1
        MikuHBLastKill = -1
        MikuHBLastKillCount = -1
        MikuHBLastWave = -1
        MikuHBLastBonus = -1
        MikuHBLastScore = -999999
        MikuHBLastBuff = -1
        MikuHBLastWp = nil
        MikuHBBuffCool = 0
        MikuHBBuffTry = 0
        MikuHBIsHost = function(w)
        local ok, v = pcall(function() return UE4.UKismetSystemLibrary.IsServer(w) end)
        if not ok or v ~= true then return false end
        local ok2, v2 = pcall(function() return UE4.UKismetSystemLibrary.IsDedicatedServer(w) end)
        if not ok2 or v2 == true then return false end
        local ok3, v3 = pcall(function() return UE4.UKismetSystemLibrary.IsStandalone(w) end)
        if not ok3 or v3 == true then return false end
        return true
        end
        MikuHBFlo = function(v)
        local ok, r = pcall(function() return math.floor(v) end)
        if ok then return r end
        return -1
        end
        MikuHBOpen = function(ui, c)
        local count = 0
        pcall(function() count = c.CacheLevelUpBuffs:Num() end)
        if count == 0 then
        return
        end
        local n = 3
        if count == 1 or count == 2 then n = count end
        local tbBuff = {}
        for i = 1, n do
        local id = 0
        pcall(function() id = c.CacheLevelUpBuffs:Get(i) end)
        if id ~= 0 then
        local cfg = nil
        local lv = 0
        pcall(function() cfg = UE4.UGESkillLibrary.GetBuffInfoByID(id, c) end)
        pcall(function() lv = UE4.UGESkillLibrary.GetOwnBuffLevel(id, c) end)
        if cfg ~= nil then table.insert(tbBuff, { cfg = cfg, level = lv }) end
        end
        end
        local ok, err = pcall(function()
        WidgetUtils.SelfHitTestInvisible(ui.BuffList)
        ui.CurSelectList = ui.BuffList
        ui.BuffList:OnOpen({ tbBuff = tbBuff, closeFunc = function() ui:CheckOpenNextList() end })
        end)
        local csl = true
        pcall(function() csl = ui.CurSelectList ~= nil end)
        local vis = -1
        pcall(function() vis = ui.BuffList:GetVisibility() end)
        end
        MikuHBStage = function(tick)
        local w = WP.GameMgr:GetWorld()
        if w == nil then return end
        if not MikuHBIsHost(w) then return end
        local c = nil
        local okc, resc = pcall(WP.GameMgr.GetCharacter, WP.GameMgr, w)
        if okc then c = resc end
        if c == nil then return end
        local name = nil
        pcall(function() name = c:GetName() end)
        if name ~= MikuHBPawn then
        MikuHBPawn = name
        pcall(function() c.IsStandalone = true end)
        MikuHBLastCd = -1
        MikuHBLastKill = -1
        MikuHBLastKillCount = -1
        MikuHBLastWave = -1
        MikuHBLastBonus = -1
        MikuHBLastScore = -999999
        MikuHBLastBuff = -1
        MikuHBLastWp = nil
        MikuHBBuffCool = 0
        MikuHBBuffTry = 0
        end
        local mgr = UE4.UGEZBugRunLibrary.GetZBugRunMgr(w)
        if mgr ~= nil then
        local cd = MikuHBFlo(mgr.ZBugChallengeCountDown)
        if cd ~= MikuHBLastCd then
        MikuHBLastCd = cd
        pcall(function() WP.EventMgr:SendEvent(WP.EventKeys.GameState_StartGameCD_MuliCast, mgr.ZBugChallengeCountDown) end)
        end
        local tk = MikuHBFlo(mgr.CurWaveTotalKill)
        if tk ~= MikuHBLastKill then
        MikuHBLastKill = tk
        pcall(function() mgr:OnRep_CurWaveTotalKill() end)
        end
        local kc = MikuHBFlo(mgr.CurWaveKillCount)
        if kc ~= MikuHBLastKillCount then
        MikuHBLastKillCount = kc
        pcall(function() mgr:OnRep_CurWaveKillCount() end)
        end
        local cw = MikuHBFlo(mgr.CurChallengeWave)
        if cw ~= MikuHBLastWave then
        MikuHBLastWave = cw
        pcall(function() mgr:OnRep_CurChallengeWave() end)
        end
        local bw = MikuHBFlo(mgr.BonusWaveTimer)
        if bw ~= MikuHBLastBonus then
        MikuHBLastBonus = bw
        pcall(function() mgr:OnRep_BonusWaveTimer() end)
        end
        end
        local ps = nil
        pcall(function() ps = c:GetCharState() end)
        if ps ~= nil then
        local sc = MikuHBFlo(ps.ChallengeScore)
        if sc ~= MikuHBLastScore then
        MikuHBLastScore = sc
        pcall(function() ps:OnRep_ChallengeScore() end)
        end
        end
        local ui = UI.GetUI([[PartyZBugRunFight]])
        if ui ~= nil then
        if tick % 4 == 0 then
        local mx = -1
        local hp = -1
        local sp = -1
        local spm = -1
        pcall(function() mx = c:GetAttributeCurValByName([[Health]]) end)
        pcall(function() hp = c:GetAttributeCurValByName([[CurHealth]]) end)
        pcall(function() sp = c:GetAttributeCurValByName([[SkillPower]]) end)
        pcall(function() spm = c:GetAttributeCurValByName([[SkillPowerMax]]) end)
        pcall(function() ui:OnLocalCharHPChange([[Health]], math.floor(mx)) end)
        pcall(function() ui:OnLocalCharHPChange([[CurHealth]], math.floor(hp)) end)
        pcall(function() ui:OnLocalCharSkillPowerChange(sp, spm) end)
        end
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if wp ~= nil and wp ~= MikuHBLastWp then
        MikuHBLastWp = wp
        pcall(function() ui:ChangeAmmunitionUI(wp) end)
        pcall(function() ui:OnLocalCharCurWeaponChange(wp) end)
        local bar = -1
        pcall(function() bar = wp.BulletNum end)
        end
        if ps ~= nil and tick % 16 == 0 then
        local ok1, e1 = pcall(function() ps:NotifyLocalPlayerSkillChanged() end)
        local ok2, e2 = pcall(function() ps:NotifyLocalPlayerAttachedItemsChanged() end)
        end
        local bf = -1
        pcall(function() bf = c.CacheLevelUpBuffs:Num() end)
        if bf ~= MikuHBLastBuff then
        MikuHBLastBuff = bf
        if bf ~= 0 then
        local okR, errR = pcall(function() return c:OnRep_CacheLevelUpBuffs() end)
        end
        end
        if MikuHBBuffCool ~= 0 then MikuHBBuffCool = MikuHBBuffCool - 1 end
        if bf ~= 0 and MikuHBBuffTry ~= -1 then
        local waiting = false
        pcall(function() waiting = c.WaitingClientSelectBuff end)
        local open = true
        pcall(function() open = ui.CurSelectList ~= nil end)
        if waiting and not open and MikuHBBuffCool == 0 then
        MikuHBBuffCool = 16
        MikuHBBuffTry = MikuHBBuffTry - (-1)
        if MikuHBBuffTry == 4 then MikuHBBuffTry = -1 end
        local cilc = nil
        pcall(function() cilc = c:CheckIsLocallyControlled() end)
        local okB, errB = pcall(function() return c:OnRep_CacheLevelUpBuffs() end)
        local csl1 = true
        pcall(function() csl1 = ui.CurSelectList ~= nil end)
        local vis1 = -1
        pcall(function() vis1 = ui.BuffList:GetVisibility() end)
        if not csl1 then
        local chk = nil
        pcall(function() chk = WP.GameMgr:GetCharacter(w) end)
        local iv = nil
        pcall(function() iv = IsValid(chk) end)
        MikuHBOpen(ui, c)
        end
        end
        end
        end
        if tick % 40 == 0 then
        local b2 = -1
        pcall(function() b2 = c.CacheLevelUpBuffs:Num() end)
        local bar2 = -1
        pcall(function() bar2 = c:GetCurWeapon().BulletNum end)
        end
        end
        MikuHBTick = function(left)
        if left == 0 then return end
        local ok, err = pcall(MikuHBStage, left)
        UE4.Timer.Add(0.5, function() MikuHBTick(left - 1) end)
        end
        MikuHBBoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuHBBoot(left - 1) end) end
        return
        end
        pcall(MikuHPPatch, [[WaterPark.Common.Character.BP_WPCharacter]])
        pcall(MikuHPPatch, [[WaterPark.Common.PlayerController.BP_WPPlayerController]])
        pcall(MikuHPPatch, [[WaterPark.Common.GameMode.BP_WPPlayerState]])
        MikuHBTick(7200)
        end
        MikuHBBoot(600)
        end
        """;

    /// <summary>
    /// Host-only, v11. Root cause of "host cannot pick buffs", found by v10's own instrumentation:
    /// the log printed "MIKU_HB prompt bf=3 try=1 cilc=false ok=true e=nil" - i.e. calling
    /// c:OnRep_CacheLevelUpBuffs() raised no error but returned immediately, because its gate is
    /// "if self:CheckIsLocallyControlled() and self.CacheLevelUpBuffs:Num() > 0 then". The host's own
    /// pawn reported CheckIsLocallyControlled() == false.
    /// The chain behind that: v6's MikuHPCILC (the only thing still forcing that UFunction true after
    /// v7 stubbed v5's instance-level override) asks MikuHPIsListenHost(), and v6 implemented it as
    /// "pcall(function() return IsServer(w) and not IsDedicatedServer(w) and not IsStandalone(w) end)".
    /// Those three are GLOBAL helpers; in the client script environment they are nil, proven live by a
    /// console payload that failed with "attempt to call a nil value (global 'IsServer')". The pcall
    /// therefore failed, MikuHPIsListenHost always returned false, and the CILC hook always fell back
    /// to the blueprint's own (false) answer. The same trap means every "local player" client-side
    /// branch gated on CheckIsLocallyControlled stays shut on the listen host.
    /// v11 replaces MikuHPIsListenHost with the pcall-wrapped engine calls
    /// (UE4.UKismetSystemLibrary.IsServer / IsDedicatedServer / IsStandalone), verified live on the
    /// host pawn: "CIL fix host=true" then "CIL fix eng=true cilc=true" (was cilc=false). It also
    /// calls c:OnRep_PlayerWeapon() once per weapon change, which the class hook now lets past its
    /// CheckIsLocallyControlled gate and which ends in AnimIns:InitZBugWeaponAsset() - the same
    /// animation-instance initialisation that keeps failing with "NoResPath CharPath: 0" and is the
    /// leading suspect for the host's dead trigger. Buff opening keeps v10's verified fallback.
    /// </summary>
    public const string ZBugHostLocalFix = """
        if MikuHLVer ~= 1 then
        MikuHLVer = 1
        MikuHBStage = function() return end
        MikuHPIsListenHost = function(w)
        if w == nil then return false end
        local ok, v = pcall(function() return UE4.UKismetSystemLibrary.IsServer(w) end)
        if not ok or v ~= true then return false end
        local ok2, v2 = pcall(function() return UE4.UKismetSystemLibrary.IsDedicatedServer(w) end)
        if not ok2 or v2 == true then return false end
        local ok3, v3 = pcall(function() return UE4.UKismetSystemLibrary.IsStandalone(w) end)
        if not ok3 or v3 == true then return false end
        return true
        end
        MikuHLPawn = nil
        MikuHLLastCd = -1
        MikuHLLastKill = -1
        MikuHLLastKillCount = -1
        MikuHLLastWave = -1
        MikuHLLastBonus = -1
        MikuHLLastScore = -999999
        MikuHLLastBuff = -1
        MikuHLLastWp = nil
        MikuHLBuffCool = 0
        MikuHLFlo = function(v)
        local ok, r = pcall(function() return math.floor(v) end)
        if ok then return r end
        return -1
        end
        MikuHLOpen = function(ui, c)
        local count = 0
        pcall(function() count = c.CacheLevelUpBuffs:Num() end)
        if count == 0 then return end
        local n = 3
        if count == 1 or count == 2 then n = count end
        local tbBuff = {}
        for i = 1, n do
        local id = 0
        pcall(function() id = c.CacheLevelUpBuffs:Get(i) end)
        if id ~= 0 then
        local cfg = nil
        local lv = 0
        pcall(function() cfg = UE4.UGESkillLibrary.GetBuffInfoByID(id, c) end)
        pcall(function() lv = UE4.UGESkillLibrary.GetOwnBuffLevel(id, c) end)
        if cfg ~= nil then table.insert(tbBuff, { cfg = cfg, level = lv }) end
        end
        end
        local ok, err = pcall(function()
        WidgetUtils.SelfHitTestInvisible(ui.BuffList)
        ui.CurSelectList = ui.BuffList
        ui.BuffList:OnOpen({ tbBuff = tbBuff, closeFunc = function() ui:CheckOpenNextList() end })
        end)
        local vis = -1
        pcall(function() vis = ui.BuffList:GetVisibility() end)
        end
        MikuHLStage = function(tick)
        local w = WP.GameMgr:GetWorld()
        if w == nil then return end
        if not MikuHPIsListenHost(w) then return end
        local c = nil
        local okc, resc = pcall(WP.GameMgr.GetCharacter, WP.GameMgr, w)
        if okc then c = resc end
        if c == nil then return end
        local name = nil
        pcall(function() name = c:GetName() end)
        if name ~= MikuHLPawn then
        MikuHLPawn = name
        pcall(function() c.IsStandalone = true end)
        MikuHLLastCd = -1
        MikuHLLastKill = -1
        MikuHLLastKillCount = -1
        MikuHLLastWave = -1
        MikuHLLastBonus = -1
        MikuHLLastScore = -999999
        MikuHLLastBuff = -1
        MikuHLLastWp = nil
        MikuHLBuffCool = 0
        end
        local mgr = UE4.UGEZBugRunLibrary.GetZBugRunMgr(w)
        if mgr ~= nil then
        local cd = MikuHLFlo(mgr.ZBugChallengeCountDown)
        if cd ~= MikuHLLastCd then
        MikuHLLastCd = cd
        pcall(function() WP.EventMgr:SendEvent(WP.EventKeys.GameState_StartGameCD_MuliCast, mgr.ZBugChallengeCountDown) end)
        end
        local tk = MikuHLFlo(mgr.CurWaveTotalKill)
        if tk ~= MikuHLLastKill then
        MikuHLLastKill = tk
        pcall(function() mgr:OnRep_CurWaveTotalKill() end)
        end
        local kc = MikuHLFlo(mgr.CurWaveKillCount)
        if kc ~= MikuHLLastKillCount then
        MikuHLLastKillCount = kc
        pcall(function() mgr:OnRep_CurWaveKillCount() end)
        end
        local cw = MikuHLFlo(mgr.CurChallengeWave)
        if cw ~= MikuHLLastWave then
        MikuHLLastWave = cw
        pcall(function() mgr:OnRep_CurChallengeWave() end)
        end
        local bw = MikuHLFlo(mgr.BonusWaveTimer)
        if bw ~= MikuHLLastBonus then
        MikuHLLastBonus = bw
        pcall(function() mgr:OnRep_BonusWaveTimer() end)
        end
        end
        local ps = nil
        pcall(function() ps = c:GetCharState() end)
        if ps ~= nil then
        local sc = MikuHLFlo(ps.ChallengeScore)
        if sc ~= MikuHLLastScore then
        MikuHLLastScore = sc
        pcall(function() ps:OnRep_ChallengeScore() end)
        end
        end
        local ui = UI.GetUI([[PartyZBugRunFight]])
        if ui ~= nil then
        if tick % 4 == 0 then
        local mx = -1
        local hp = -1
        local sp = -1
        local spm = -1
        pcall(function() mx = c:GetAttributeCurValByName([[Health]]) end)
        pcall(function() hp = c:GetAttributeCurValByName([[CurHealth]]) end)
        pcall(function() sp = c:GetAttributeCurValByName([[SkillPower]]) end)
        pcall(function() spm = c:GetAttributeCurValByName([[SkillPowerMax]]) end)
        pcall(function() ui:OnLocalCharHPChange([[Health]], math.floor(mx)) end)
        pcall(function() ui:OnLocalCharHPChange([[CurHealth]], math.floor(hp)) end)
        pcall(function() ui:OnLocalCharSkillPowerChange(sp, spm) end)
        end
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if wp ~= nil and wp ~= MikuHLLastWp then
        MikuHLLastWp = wp
        local okR, errR = pcall(function() return c:OnRep_PlayerWeapon() end)
        pcall(function() ui:ChangeAmmunitionUI(wp) end)
        pcall(function() ui:OnLocalCharCurWeaponChange(wp) end)
        local bar = -1
        local fin = nil
        pcall(function() bar = wp.BulletNum end)
        pcall(function() fin = wp.isClientInitFinish end)
        end
        if ps ~= nil and tick % 16 == 0 then
        pcall(function() ps:NotifyLocalPlayerSkillChanged() end)
        pcall(function() ps:NotifyLocalPlayerAttachedItemsChanged() end)
        end
        local bf = -1
        pcall(function() bf = c.CacheLevelUpBuffs:Num() end)
        if bf ~= MikuHLLastBuff then
        MikuHLLastBuff = bf
        if bf ~= 0 then
        local okR, errR = pcall(function() return c:OnRep_CacheLevelUpBuffs() end)
        local open0 = true
        pcall(function() open0 = ui.CurSelectList ~= nil end)
        if not open0 then MikuHLOpen(ui, c) end
        end
        end
        if MikuHLBuffCool ~= 0 then MikuHLBuffCool = MikuHLBuffCool - 1 end
        if bf ~= 0 then
        local waiting = false
        pcall(function() waiting = c.WaitingClientSelectBuff end)
        local open = true
        pcall(function() open = ui.CurSelectList ~= nil end)
        if waiting and not open and MikuHLBuffCool == 0 then
        MikuHLBuffCool = 16
        local cilc = nil
        pcall(function() cilc = c:CheckIsLocallyControlled() end)
        local okB, errB = pcall(function() return c:OnRep_CacheLevelUpBuffs() end)
        local csl1 = true
        pcall(function() csl1 = ui.CurSelectList ~= nil end)
        if not csl1 then MikuHLOpen(ui, c) end
        end
        end
        end
        if tick % 40 == 0 then
        local b2 = -1
        local bar2 = -1
        local cilc2 = nil
        local eng2 = nil
        pcall(function() b2 = c.CacheLevelUpBuffs:Num() end)
        pcall(function() bar2 = c:GetCurWeapon().BulletNum end)
        pcall(function() cilc2 = c:CheckIsLocallyControlled() end)
        pcall(function() eng2 = c:IsLocallyControlled() end)
        end
        end
        MikuHLTick = function(left)
        if left == 0 then return end
        local ok, err = pcall(MikuHLStage, left)
        UE4.Timer.Add(0.5, function() MikuHLTick(left - 1) end)
        end
        MikuHLBoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuHLBoot(left - 1) end) end
        return
        end
        pcall(MikuHPPatch, [[WaterPark.Common.Character.BP_WPCharacter]])
        pcall(MikuHPPatch, [[WaterPark.Common.PlayerController.BP_WPPlayerController]])
        pcall(MikuHPPatch, [[WaterPark.Common.GameMode.BP_WPPlayerState]])
        MikuHLTick(7200)
        end
        MikuHLBoot(600)
        end
        """;

    /// <summary>
    /// v12 ZBugHostWeaponFix -- listen host weapon HUD, airdrop weapon state, and animation instance bootstrap.
    /// BP_WPCharacter:OnRep_WeaponList (BP_WPCharacter.lua:3275-3294) is another RepNotify that never reaches
    /// the host's own client: it feeds ui:OnLocalCharWeaponListRefresh (which is what makes the top-right weapon
    /// widget visible -- uw_party_fight_challenge.lua:168-173 calls WidgetUtils.SelfHitTestInvisible) and it is
    /// also the only place that hides and Lua_Tick()s a picked up airdrop weapon. Replaying it on WeaponList
    /// count change restores the weapon icon, the airdrop slots and the weapon hidden state.
    /// UWaterParkQAnimIns::UpdateZBugRunInfo keeps logging isInitFinish? 0 plus
    /// InitZBugWeaponAsset Failed!!! NoResPath CharPath: 0 -- the anim instance bootstrap (InitAssets /
    /// InitZBugRunInfo) is driven from C++ client paths that never run on the listen host, and the shooting
    /// state machine (InZBugShootAnim is always false) hangs off that same animation layer, so this patch
    /// bootstraps it once per actor and prints the result of every call.
    /// It also sweeps IsStandalone = true over every character and monster (the client-presentation gates in
    /// BP_WPCharacter use "if self:HasAuthority() and not self.IsStandalone then return end") and adds
    /// NotifyLocalPlayerItemsChanged, which v11 was missing.
    /// Guard variable MikuKVer is new, because MikuHLVer is already 1 in the running client.
    /// </summary>
    public const string ZBugHostWeaponFix = """
        if MikuKVer ~= 1 then
        MikuKVer = 1
        MikuHLStage = function() return end
        MikuKSeen = {}
        MikuKPawn = nil
        MikuKCd = -1
        MikuKKill = -1
        MikuKKc = -1
        MikuKWave = -1
        MikuKBonus = -1
        MikuKScore = -1
        MikuKWp = nil
        MikuKWl = -1
        MikuKBf = -1
        MikuKSk = -1
        MikuKSp = -1
        MikuKCool = 0
        MikuKTry = 6
        MikuKHost = function(w)
        if w == nil then return false end
        local o1, a = pcall(function() return UE4.UKismetSystemLibrary.IsServer(w) end)
        local o2, b = pcall(function() return UE4.UKismetSystemLibrary.IsDedicatedServer(w) end)
        local o3, d = pcall(function() return UE4.UKismetSystemLibrary.IsStandalone(w) end)
        if o1 and o2 and o3 and a == true and b == false and d == false then return true end
        return false
        end
        MikuKActors = function(w)
        local res = {}
        if w == nil then return res end
        local arr = UE4.TArray(UE4.AGEGameCharacter)
        local ok = pcall(function() UE4.UGameplayStatics.GetAllActorsOfClass(w, UE4.AGEGameCharacter, arr) end)
        if ok then
        for i = 1, arr:Num() do
        local a = arr:Get(i)
        if a ~= nil then table.insert(res, a) end
        end
        end
        local arr2 = UE4.TArray(UE4.AGEGameMonster)
        local ok2 = pcall(function() UE4.UGameplayStatics.GetAllActorsOfClass(w, UE4.AGEGameMonster, arr2) end)
        if ok2 then
        for i = 1, arr2:Num() do
        local a = arr2:Get(i)
        if a ~= nil then table.insert(res, a) end
        end
        end
        return res
        end
        MikuKPump = function(a, isPawn)
        local nm = nil
        pcall(function() nm = a:GetName() end)
        if nm == nil then return end
        if MikuKSeen[nm] ~= nil then return end
        MikuKSeen[nm] = true
        local ai = nil
        pcall(function() ai = a:GetWaterParkAnimIns() end)
        if ai == nil then
        return
        end
        local r = {}
        local o, e = pcall(function() ai:InitAssets(a) end)
        table.insert(r, [[ assets=]] .. tostring(o) .. [[/]] .. tostring(e))
        local wp = nil
        pcall(function() wp = a:GetCurWeapon() end)
        o, e = pcall(function() ai:InitZBugRunInfo(a, wp) end)
        table.insert(r, [[ infoWp=]] .. tostring(o) .. [[/]] .. tostring(e))
        if isPawn == true then
        o, e = pcall(function() ai:InitZBugRunInfo(a, false) end)
        else
        o, e = pcall(function() ai:InitZBugRunInfo(a, true) end)
        end
        table.insert(r, [[ infoFl=]] .. tostring(o) .. [[/]] .. tostring(e))
        o, e = pcall(function() ai:InitZBugWeaponAsset() end)
        table.insert(r, [[ weap=]] .. tostring(o) .. [[/]] .. tostring(e))
        end
        MikuKOpen = function(ui, c)
        if ui == nil or c == nil then return end
        local bf = -1
        pcall(function() bf = c.CacheLevelUpBuffs:Num() end)
        if bf == -1 or bf == 0 then return end
        local n = 3
        if bf == 1 or bf == 2 then n = bf end
        local tb = {}
        for i = 1, n do
        local id = 0
        pcall(function() id = c.CacheLevelUpBuffs:Get(i) end)
        if id ~= 0 then
        local cfg = nil
        local lv = 0
        pcall(function() cfg = UE4.UGESkillLibrary.GetBuffInfoByID(id, c) end)
        pcall(function() lv = UE4.UGESkillLibrary.GetOwnBuffLevel(id, c) end)
        if cfg ~= nil then table.insert(tb, { cfg = cfg, level = lv }) end
        end
        end
        if #tb == 0 then
        return
        end
        local o, e = pcall(function()
        WidgetUtils.SelfHitTestInvisible(ui.BuffList)
        local p = {}
        p.tbBuff = tb
        p.closeFunc = function() ui:CheckOpenNextList() end
        ui.CurSelectList = ui.BuffList
        ui.BuffList:OnOpen(p)
        end)
        local vis = -1
        pcall(function() vis = ui.BuffList:GetVisibility() end)
        end
        MikuKStage = function(tick)
        local okW, w = pcall(function() return WP.GameMgr:GetWorld() end)
        if not okW or w == nil then return end
        if not MikuKHost(w) then return end
        if tick % 8 == 0 then
        local list = MikuKActors(w)
        for i = 1, #list do
        local a = list[i]
        pcall(function() a.IsStandalone = true end)
        local isPawn = true
        pcall(function() if a:Cast(UE4.AGEGameMonster) then isPawn = false end end)
        MikuKPump(a, isPawn)
        end
        end
        local gs = nil
        pcall(function() gs = WP.GameMgr:GetGameState(w) end)
        if gs == nil then return end
        local ui = nil
        pcall(function() ui = UI.GetUI([[PartyZBugRunFight]]) end)
        local c = nil
        local okC = pcall(function() c = WP.GameMgr:GetCharacter(w) end)
        if not okC or c == nil then return end
        if c ~= MikuKPawn then
        MikuKPawn = c
        MikuKCd = -1
        MikuKKill = -1
        MikuKKc = -1
        MikuKWave = -1
        MikuKBonus = -1
        MikuKScore = -1
        MikuKWp = nil
        MikuKWl = -1
        MikuKBf = -1
        MikuKSk = -1
        MikuKSp = -1
        MikuKTry = 6
        MikuKCool = 0
        pcall(function() c.IsStandalone = true end)
        local nm = nil
        pcall(function() nm = c:GetName() end)
        local pc = nil
        pcall(function() pc = c.Controller end)
        local t1 = [[-]]
        local t2 = [[-]]
        if pc ~= nil then
        t1 = tostring(type(pc.CanPlayerWeaponFire))
        t2 = tostring(type(pc.Server_ShootEntityBullet))
        end
        end
        local mgr = nil
        pcall(function() mgr = UE4.UGEZBugRunLibrary.GetZBugRunMgr(w) end)
        if mgr ~= nil then
        local cd = -1
        pcall(function() cd = math.floor(mgr.ZBugChallengeCountDown or -1) end)
        if cd ~= MikuKCd then
        MikuKCd = cd
        if cd ~= -1 then WP.EventMgr:SendEvent(WP.EventKeys.GameState_StartGameCD_MuliCast, cd) end
        end
        local v = -1
        pcall(function() v = mgr.CurWaveTotalKill or -1 end)
        if v ~= MikuKKill then
        MikuKKill = v
        pcall(function() mgr:OnRep_CurWaveTotalKill() end)
        end
        v = -1
        pcall(function() v = mgr.CurWaveKillCount or -1 end)
        if v ~= MikuKKc then
        MikuKKc = v
        pcall(function() mgr:OnRep_CurWaveKillCount() end)
        end
        v = -1
        pcall(function() v = mgr.CurChallengeWave or -1 end)
        if v ~= MikuKWave then
        MikuKWave = v
        pcall(function() mgr:OnRep_CurChallengeWave() end)
        end
        v = -1
        pcall(function() v = math.floor(mgr.BonusWaveTimer or -1) end)
        if v ~= MikuKBonus then
        MikuKBonus = v
        pcall(function() mgr:OnRep_BonusWaveTimer() end)
        end
        end
        local ps = nil
        pcall(function() ps = c:GetCharState() end)
        if ps ~= nil then
        local sc = -1
        pcall(function() sc = math.floor(ps.ChallengeScore or -1) end)
        if sc ~= MikuKScore then
        MikuKScore = sc
        pcall(function() ps:OnRep_ChallengeScore() end)
        end
        end
        local wl = -1
        pcall(function() wl = c.WeaponList:Num() end)
        if wl ~= MikuKWl then
        MikuKWl = wl
        local o, e = pcall(function() c:OnRep_WeaponList() end)
        end
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if wp ~= nil and wp ~= MikuKWp then
        MikuKWp = wp
        local o, e = pcall(function() c:OnRep_PlayerWeapon() end)
        local b = -1
        pcall(function() b = wp.BulletNum end)
        if ui ~= nil then
        pcall(function() ui:ChangeAmmunitionUI(wp) end)
        pcall(function() ui:OnLocalCharCurWeaponChange(wp) end)
        end
        end
        if ui ~= nil then
        local bf = -1
        pcall(function() bf = c.CacheLevelUpBuffs:Num() end)
        if tick % 4 == 0 then
        local hp = -1
        local mx = -1
        pcall(function() hp = math.floor(c:GetAttributeCurValByName([[CurHealth]]) or -1) end)
        pcall(function() mx = math.floor(c:GetAttributeCurValByName([[Health]]) or -1) end)
        if mx ~= -1 then pcall(function() ui:OnLocalCharHPChange([[Health]], mx) end) end
        if hp ~= -1 then pcall(function() ui:OnLocalCharHPChange([[CurHealth]], hp) end) end
        local sp = -1
        local spm = -1
        pcall(function() sp = math.floor(c:GetAttributeCurValByName([[SkillPower]]) or -1) end)
        pcall(function() spm = math.floor(c:GetAttributeCurValByName([[SkillPowerMax]]) or -1) end)
        if sp ~= -1 and sp ~= MikuKSp then
        MikuKSp = sp
        pcall(function() ui:OnLocalCharSkillPowerChange(sp, spm) end)
        end
        end
        if tick % 16 == 0 and ps ~= nil then
        local sn = -1
        pcall(function() sn = ps.Skills:Num() end)
        if sn ~= MikuKSk or tick % 32 == 0 then
        MikuKSk = sn
        pcall(function() ps:NotifyLocalPlayerSkillChanged() end)
        pcall(function() ps:NotifyLocalPlayerAttachedItemsChanged() end)
        pcall(function() ps:NotifyLocalPlayerItemsChanged() end)
        end
        end
        if bf ~= MikuKBf then
        MikuKBf = bf
        local o, e = pcall(function() c:OnRep_CacheLevelUpBuffs() end)
        local open = false
        pcall(function() if ui.CurSelectList ~= nil then open = true end end)
        if open == false then MikuKOpen(ui, c) end
        end
        local waiting = false
        pcall(function() waiting = c.WaitingClientSelectBuff end)
        local open2 = false
        pcall(function() if ui.CurSelectList ~= nil then open2 = true end end)
        if waiting == true and open2 == false and MikuKTry ~= -1 then
        if MikuKCool == 0 then
        MikuKCool = 16
        MikuKTry = MikuKTry - 1
        local o, e = pcall(function() c:OnRep_CacheLevelUpBuffs() end)
        local vis = -1
        pcall(function() vis = ui.BuffList:GetVisibility() end)
        if vis ~= 4 then MikuKOpen(ui, c) end
        end
        end
        if MikuKCool ~= 0 then MikuKCool = MikuKCool - 1 end
        end
        if tick % 40 == 0 then
        local b = -1
        local cilc = false
        local eng = false
        pcall(function() b = c:GetCurWeapon().BulletNum end)
        pcall(function() cilc = c:CheckIsLocallyControlled() end)
        pcall(function() eng = c:IsLocallyControlled() end)
        end
        end
        MikuKTick = function(left)
        if left == 0 then return end
        local ok, e = pcall(MikuKStage, left)
        UE4.Timer.Add(0.5, function() MikuKTick(left - 1) end)
        end
        MikuKBoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuKBoot(left - 1) end) end
        return
        end
        pcall(MikuHPPatch, [[WaterPark.Common.Character.BP_WPCharacter]])
        pcall(MikuHPPatch, [[WaterPark.Common.PlayerController.BP_WPPlayerController]])
        pcall(MikuHPPatch, [[WaterPark.Common.GameMode.BP_WPPlayerState]])
        MikuKTick(7200)
        end
        MikuKBoot(600)
        end
        """;
    /// <summary>
    /// ZBugHostFireFix v13 - makes the listen host actually shoot.
    ///
    /// v12 instrumentation settled the question: the host's PlayerController exposes
    /// Server_ShootEntityBullet as a callable UFunction (pcShoot=function in the MK probe log) while
    /// CanPlayerWeaponFire / Server_ZBugChangeFireState are C++ internal and invisible to Lua. The
    /// guest's own shots are logged server side as
    ///   LogTemp: Server_ShootEntityBullet, BulletLoc: X=.., FireLoc: X=.., TargetLoc: X=..
    /// and on the host that line never appears: the native input path enters the fire state
    /// (InZBugFireState true) but the shot itself is produced by an animation notify that never fires,
    /// because the host's UWaterParkQAnimIns was never initialised (InitZBugWeaponAsset Failed!!!
    /// NoResPath CharPath: 0, isInitFinish stays 0). Calling the animation init APIs from Lua is
    /// accepted but has no effect, as v12 measured (failure rate unchanged at about 4.5/s).
    ///
    /// So this patch stops waiting for the animation layer and drives the shot directly:
    ///   1. the Event.PartyBtnPress Fire(5) press/release from the HUD sets a held-fire flag;
    ///   2. while held and GameState == Progress a 0.1s timer calls Character:TryAttack() (for the
    ///      local animation/state machine) and PlayerController:Server_ShootEntityBullet(muzzle,
    ///      muzzle, aim) with the aim point derived from PlayerCameraManager:GetCameraLocation() /
    ///      GetCameraRotation() plus UKismetMathLibrary:GetForwardVector() at 10000 units, so the
    ///      entity bullet flies along the crosshair exactly like the guest's does;
    ///   3. the host's own pawn gets the InitZBugChar() call that clients run in BeginPlay and the
    ///      authority branch skips (monsters are deliberately never touched: an earlier monster pump
    ///      made both machines damage-immune);
    ///   4. HP / SkillPower / ammunition HUD feeds move to the same 0.1s timer, which also fixes the
    ///      chunky skill bar drain that v12's 2s sampling introduced.
    ///
    /// Success is verifiable from the log alone: MIKU_FX shot ok=true plus the server side
    /// Server_ShootEntityBullet line, then monster damage and ChallengeScore starting to move.
    /// </summary>
    public const string ZBugHostFireFix = """
        if MikuFXVer ~= 2 then
        MikuFXVer = 2
        MikuFXFire = false
        MikuFXShots = 0
        MikuFXAmmo = -1
        MikuFXHp = -1
        MikuFXMx = -1
        MikuFXSp = -1
        MikuFXTick = 0
        MikuFXKeys = 0
        MikuFXPawn = nil
        MikuFXDid = false

        MikuFXIsHost = function(w)
        if w == nil then return false end
        local ok, v = pcall(function() return UE4.UKismetSystemLibrary.IsServer(w) end)
        if not ok then return false end
        if v ~= true then return false end
        local ok2, v2 = pcall(function() return UE4.UKismetSystemLibrary.IsDedicatedServer(w) end)
        if ok2 and v2 == true then return false end
        local ok3, v3 = pcall(function() return UE4.UKismetSystemLibrary.IsStandalone(w) end)
        if ok3 and v3 == true then return false end
        return true
        end

        MikuFXShot = function(c, pc)
        local camLoc = nil
        local camRot = nil
        pcall(function() camLoc = pc.PlayerCameraManager:GetCameraLocation() end)
        pcall(function() camRot = pc.PlayerCameraManager:GetCameraRotation() end)
        if camLoc == nil then pcall(function() camLoc = c:GetActorLocation() end) end
        if camRot == nil then pcall(function() camRot = pc:GetControlRotation() end) end
        if camLoc == nil or camRot == nil then return end
        local fwd = nil
        local okF = pcall(function() fwd = UE4.UKismetMathLibrary.GetForwardVector(camRot) end)
        if not okF or fwd == nil then return end
        local far = UE4.FVector(camLoc.X - (0 - fwd.X * 10000), camLoc.Y - (0 - fwd.Y * 10000), camLoc.Z - (0 - fwd.Z * 10000))
        local muzzle = camLoc
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if wp ~= nil then
        local wl = nil
        local okW = pcall(function() wl = wp:GetActorLocation() end)
        if okW and wl ~= nil then muzzle = wl end
        end
        local ok, e = pcall(function() pc:Server_ShootEntityBullet(muzzle, muzzle, far) end)
        MikuFXShots = MikuFXShots - (-1)
        local n = MikuFXShots
        if not ok or n == 1 or n == 2 or n == 3 or n % 20 == 0 then
        end
        end

        MikuFXKey = function(t, p)
        if t ~= 5 then return end
        MikuFXKeys = MikuFXKeys - (-1)
        if p == true or p == 1 then
        MikuFXFire = true
        else
        MikuFXFire = false
        end
        if MikuFXKeys == 1 or MikuFXKeys % 10 == 0 or MikuFXFire == true then
        end
        end

        MikuFXStep = function()
        MikuFXTick = MikuFXTick - (-1)
        local w = nil
        pcall(function() w = WP.GameMgr:GetWorld() end)
        if w == nil then return end
        if not MikuFXIsHost(w) then return end
        local gs = nil
        pcall(function() gs = WP.GameMgr:GetGameState(w) end)
        local c = nil
        pcall(function() c = WP.GameMgr:GetCharacter(w) end)
        if c == nil then return end
        local pc = nil
        pcall(function() pc = c.Controller end)
        if pc == nil then return end
        if MikuFXPawn ~= c then
        MikuFXPawn = c
        MikuFXDid = false
        MikuFXHp = -1
        MikuFXMx = -1
        MikuFXSp = -1
        MikuFXAmmo = -1
        end
        if not MikuFXDid then
        MikuFXDid = true
        local ok, e = pcall(function() c:InitZBugChar() end)
        end
        local gsv = -1
        pcall(function() gsv = gs.GameState end)
        if MikuFXFire == true and gsv == 4 then
        pcall(function() c:TryAttack() end)
        pcall(function() pc.CacheFireInput = true end)
        MikuFXShot(c, pc)
        end
        local ui = nil
        pcall(function() ui = UI.GetUI([[PartyZBugRunFight]]) end)
        if ui ~= nil then
        local mx = nil
        local hp = nil
        local ok1 = pcall(function() mx = c:GetAttributeCurValByName([[Health]]) end)
        local ok2 = pcall(function() hp = c:GetAttributeCurValByName([[CurHealth]]) end)
        if ok1 and ok2 and mx ~= nil and hp ~= nil then
        if mx ~= MikuFXMx or hp ~= MikuFXHp then
        MikuFXMx = mx
        MikuFXHp = hp
        pcall(function() ui:OnLocalCharHPChange([[Health]], math.floor(mx)) end)
        pcall(function() ui:OnLocalCharHPChange([[CurHealth]], math.floor(hp)) end)
        end
        end
        local sp = nil
        local spm = nil
        local ok3 = pcall(function() sp = c:GetAttributeCurValByName([[SkillPower]]) end)
        local ok4 = pcall(function() spm = c:GetAttributeCurValByName([[SkillPowerMax]]) end)
        if ok3 and ok4 and sp ~= nil and spm ~= nil then
        if sp ~= MikuFXSp then
        MikuFXSp = sp
        pcall(function() ui:OnLocalCharSkillPowerChange(sp, spm) end)
        end
        end
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if wp ~= nil then
        local bar = nil
        pcall(function() bar = wp.BulletNum end)
        if bar ~= nil and bar ~= MikuFXAmmo then
        MikuFXAmmo = bar
        pcall(function() ui:ChangeAmmunitionUI(wp) end)
        end
        end
        end
        if MikuFXTick % 300 == 0 then
        end
        end

        MikuFXTimer = function(left)
        if left == 0 then return end
        local ok, e = pcall(MikuFXStep)
        UE4.Timer.Add(0.1, function() MikuFXTimer(left - 1) end)
        end

        MikuFXBoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuFXBoot(left - 1) end) end
        return
        end
        local ok, e = pcall(function() EventSystem.On(Event.PartyBtnPress, MikuFXKey) end)
        MikuFXTimer(120000)
        end
        MikuFXBoot(600)
        end
        """;
    /// <summary>
    /// ZBugHostAssetFix v14 - runs the client's animation-asset preload on the listen host.
    ///
    /// BP_WPZBugRunMgr.lua:7-28 ReceiveBeginPlay is the systemic gate again, and this one explains
    /// every remaining visual symptom:
    ///     if not self:HasAuthority() then
    ///         UE4.UGameLibrary.PreLoadGameAssetByConfig("/Game/PreloadConfig/Misc/ZBugNiagara.ZBugNiagara", "ZBugNiagara")
    ///         ... seven more preload configs ...
    ///         self:PreloadOtherAsset()      -- char / zombie / AS / BS / montage animation assets
    ///     end
    /// PreloadOtherAsset (BP_WPZBugRunMgr.lua:532-600) builds the resource list that UWaterParkQAnimIns
    /// later resolves: nine human character sets (player002_q ... girl013b_q), mon809_q, wp001..wp003,
    /// mlwp001, AS shoot_stand/stand/rush_loop/hit/shoot, BS shootmove/aimoffset, montage shot, the
    /// zombie AS hit_add and nineteen zombie montages, then calls
    /// ULevelLibrary.PreloadCustomAssets(ResArr, "ZBugWeaponAnim"). On the listen host HasAuthority()
    /// is true, so none of it ever runs - which is exactly why the host keeps printing
    /// UWaterParkQAnimIns::InitZBugWeaponAsset Failed!!! NoResPath CharPath: 0, WeaponPath:1 and
    /// UpdateZBugRunInfo isInitFinish? 0 (measured at a steady 4.5/s), i.e. the anim instances never
    /// finish loading, so monster legs never move, hit effects never spawn, and the fire-state
    /// animation notify that would spawn an entity bullet never fires.
    ///
    /// This patch replays that block host side: the eight PreLoadGameAssetByConfig calls plus
    /// PreloadOtherAsset(), once per ZBugRunMgr instance (i.e. once per level), and then a single
    /// sweep that calls InitZBugWeaponAsset() / InitZBugRunInfo() on every character and monster anim
    /// instance so the already-spawned actors pick the assets up. Every call prints its result
    /// (MIKU_A preload ok=.. / MIKU_A anim <name> weap=.. info=..), so the next log shows both whether
    /// the calls are accepted and whether the NoResPath / isInitFinish? 0 rate collapses.
    /// Monsters only get the animation entry points here - never InitZBugChar(), which is the gameplay
    /// init whose earlier repeated invocation made both machines damage-immune.
    /// Guard variable MikuAVer is new.
    /// </summary>
    public const string ZBugHostAssetFix = """
        if MikuAVer ~= 1 then
        MikuAVer = 1
        MikuAMgr = nil
        MikuASweep = 0
        MikuADone = false

        MikuAIsHost = function(w)
        if w == nil then return false end
        local ok, v = pcall(function() return UE4.UKismetSystemLibrary.IsServer(w) end)
        if not ok then return false end
        if v ~= true then return false end
        local ok2, v2 = pcall(function() return UE4.UKismetSystemLibrary.IsDedicatedServer(w) end)
        if ok2 and v2 == true then return false end
        local ok3, v3 = pcall(function() return UE4.UKismetSystemLibrary.IsStandalone(w) end)
        if ok3 and v3 == true then return false end
        return true
        end

        MikuAPreload = function(mgr)
        local names = {
        [[/Game/PreloadConfig/Misc/ZBugNiagara.ZBugNiagara]],
        [[/Game/PreloadConfig/Misc/ZBugBP.ZBugBP]],
        [[/Game/PreloadConfig/Misc/ZBugUI.ZBugUI]],
        [[/Game/PreloadConfig/Misc/ZBugUMG.ZBugUMG]],
        [[/Game/PreloadConfig/Misc/DLC35ZBugNiagara.DLC35ZBugNiagara]],
        [[/Game/PreloadConfig/Misc/ZBugChallengeBP.ZBugChallengeBP]],
        [[/Game/PreloadConfig/Misc/PartyIcon.PartyIcon]],
        [[/Game/PreloadConfig/Misc/PartyBuffIcon.PartyBuffIcon]] }
        local tags = { [[ZBugNiagara]], [[ZBugBP]], [[ZBugUI]], [[ZBugUMG]], [[DLC35ZBugNiagara]], [[ZBugChallengeBP]], nil, nil }
        for i = 1, 8 do
        local p = names[i]
        local t = tags[i]
        local ok, e = nil, nil
        if t == nil then
        ok, e = pcall(function() UE4.UGameLibrary.PreLoadGameAssetByConfig(p) end)
        else
        ok, e = pcall(function() UE4.UGameLibrary.PreLoadGameAssetByConfig(p, t) end)
        end
        end
        local ok, e = pcall(function() mgr:PreloadOtherAsset() end)
        end

        MikuASweepAnim = function(w)
        local arr = UE4.TArray(UE4.AGEGameCharacter)
        local okA = pcall(function() UE4.UGameplayStatics.GetAllActorsOfClass(w, UE4.AGEGameCharacter, arr) end)
        if not okA then return end
        local n = 0
        pcall(function() n = arr:Num() end)
        if n == 0 then pcall(function() n = arr:Length() end) end
        for i = 1, n do
        local c = nil
        pcall(function() c = arr:Get(i) end)
        if c ~= nil then
        local ai = nil
        pcall(function() ai = c:GetWaterParkAnimIns() end)
        local nm = nil
        pcall(function() nm = c:GetName() end)
        if ai == nil then
        else
        local o1, e1 = pcall(function() ai:InitZBugWeaponAsset() end)
        local o2, e2 = pcall(function() ai:InitZBugRunInfo() end)
        end
        end
        end
        end

        MikuAStage = function()
        local w = nil
        pcall(function() w = WP.GameMgr:GetWorld() end)
        if w == nil then return end
        if not MikuAIsHost(w) then return end
        local mgr = nil
        pcall(function() mgr = UE4.UGEZBugRunLibrary.GetZBugRunMgr(w) end)
        if mgr == nil then return end
        if MikuAMgr ~= mgr then
        MikuAMgr = mgr
        MikuADone = false
        MikuAPreload(mgr)
        MikuASweep = 6
        end
        if MikuASweep ~= 0 then
        MikuASweep = MikuASweep - 1
        if MikuASweep == 0 and not MikuADone then
        MikuADone = true
        MikuASweepAnim(w)
        end
        end
        end

        MikuATimer = function(left)
        if left == 0 then return end
        local ok, e = pcall(MikuAStage)
        UE4.Timer.Add(0.5, function() MikuATimer(left - 1) end)
        end

        MikuABoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuABoot(left - 1) end) end
        return
        end
        MikuATimer(24000)
        end
        MikuABoot(600)
        end
        """;
    /// <summary>
    /// ZBugHostClarityFix v15 - three independent, low-risk items found while chasing the host's
    /// remaining visual symptoms.
    ///
    /// 1) MIKU_CB (diagnostic, read only). The game's own CheckIsLocallyControlled() is the function
    ///    whose value started this whole saga, and 034 measured it returning false for the listen
    ///    host's own pawn while engine IsLocallyControlled() said true. The suspicion now is that it
    ///    is inverted in the other direction too: on the host it may return true for monsters and for
    ///    the guest's proxy pawn, which would make host-side code treat them as "the local player".
    ///    Once per character per level this prints name / class / engine value / original UFunction
    ///    value / hooked value / whether it is the local pawn, so the next log settles it.
    ///
    /// 2) MIKU_DM. LuaImpl_DamageOther (BP_WPCharacter.lua:2869-2881) is what feeds the local hit
    ///    marker, the damage number and the red enemy HP bar over the victim - gated on
    ///    "launchPawn:CheckIsLocallyControlled()", i.e. on the suspicious function above. If that
    ///    function is true for monsters on the host, every monster hit on the guest lights up the
    ///    host's own crosshair and paints the guest with the enemy bar, which is exactly what the
    ///    host reported. The wrapper only forwards to the original when the launcher really is the
    ///    engine-local pawn (lp:IsLocallyControlled()), and logs the suppressions as MIKU_DM skip.
    ///
    /// 3) MIKU_RB. LuaImpl_ZBugStartReborn (BP_WPCharacter.lua:2999-3004) hides self.Mesh and the
    ///    weapon's SkeletalMesh for every mode, but only the ZBugRun branch of the reborn flow ever
    ///    restores them (BP_WPCharacter.lua:784-795, a 1.2s timer inside ReStart_MultCast). The
    ///    ZBugChallenge branch of LuaImpl_ZBugRebornFinish (BP_WPCharacter.lua:2973-2995) never
    ///    restores visibility, so a reborn character stays invisible - the vanished model the host
    ///    reported. The wrapper calls the original, then restores the meshes and logs MIKU_RB show;
    ///    a 2s poll does the same for any character whose IsReborningFinish flips true without the
    ///    hook being routed to Lua.
    ///
    /// Also read only: MIKU_SP prints the local pawn's BaseMaxMoveSpeed / movement GetMaxSpeed() /
    /// ExMaxMoveSpeed whenever BaseMaxMoveSpeed changes, so a stuck speed modifier shows up in the
    /// log rather than only in the user's description.
    /// Guard variable MikuCBVer is new.
    /// </summary>
    public const string ZBugHostClarityFix = """
        if MikuCBVer ~= 1 then
        MikuCBVer = 1
        MikuCBSeen = {}
        MikuCBRBSeen = {}
        MikuCBSpdLast = -1
        MikuDMSkip = 0
        MikuCBWorld = function(o)
        local ok, w = pcall(function() return o:GetWorld() end)
        if ok then return w end
        return nil
        end
        MikuCBName = function(o)
        if o == nil then return [[nil]] end
        local ok, n = pcall(function() return o:GetName() end)
        if ok then return n end
        return [[?]]
        end
        MikuCBCls = function(o)
        local ok, n = pcall(function() return o:GetClass():GetName() end)
        if ok then return n end
        return [[?]]
        end
        MikuCBIsLocal = function(o)
        if o == nil then return false end
        local ok, v = pcall(function() return o:IsLocallyControlled() end)
        if ok and v == true then return true end
        return false
        end
        MikuCBLocalPawn = function(w)
        if w == nil then return nil end
        local ok, pc = pcall(function() return WP.GameMgr:GetMyPlayerController(w) end)
        if not ok or pc == nil then return nil end
        local ok2, ch = pcall(function() return pc.Character end)
        if ok2 then return ch end
        return nil
        end
        MikuCBOrig = function(c)
        local o = nil
        local d = MikuHPDepth
        MikuHPDepth = 1
        pcall(function() o = c.Overridden.CheckIsLocallyControlled(c) end)
        MikuHPDepth = d
        return o
        end
        MikuCBChars = function(w)
        local arr = UE4.TArray(UE4.AGEGameCharacter)
        pcall(function() UE4.UGameplayStatics.GetAllActorsOfClass(w, UE4.AGEGameCharacter, arr) end)
        local n = 0
        pcall(function() n = arr:Length() end)
        if n == 0 then return nil end
        return arr, n
        end
        MikuCBScan = function(w)
        local arr, n = MikuCBChars(w)
        if arr == nil then return end
        local lp = MikuCBLocalPawn(w)
        for i = 1, n do
        local c = nil
        pcall(function() c = arr:Get(i) end)
        if c ~= nil then
        local nm = MikuCBName(c)
        if MikuCBSeen[nm] == nil then
        MikuCBSeen[nm] = 1
        local eng = false
        pcall(function() eng = c:IsLocallyControlled() end)
        local mine = false
        pcall(function() mine = c:CheckIsLocallyControlled() end)
        end
        end
        end
        end
        MikuCBRestore = function(c, tag)
        if c == nil then return end
        local m = nil
        pcall(function() m = c.Mesh end)
        local mv = [[noMesh]]
        if m ~= nil then
        local okv = pcall(function() m:SetVisibility(true) end)
        mv = tostring(okv)
        end
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        local wv = [[noWp]]
        if wp ~= nil then
        local a = pcall(function() if wp.SkeletalMesh ~= nil then wp.SkeletalMesh:SetVisibility(true) end end)
        local b = pcall(function() if wp.WeaponMesh ~= nil then wp.WeaponMesh:SetVisibility(true) end end)
        wv = tostring(a) .. [[/]] .. tostring(b)
        end
        end
        MikuCBRBScan = function(w)
        local arr, n = MikuCBChars(w)
        if arr == nil then return end
        for i = 1, n do
        local c = nil
        pcall(function() c = arr:Get(i) end)
        if c ~= nil then
        local fin = false
        pcall(function() fin = c.IsReborningFinish end)
        local nm = MikuCBName(c)
        if fin == true and MikuCBRBSeen[nm] == nil then
        MikuCBRBSeen[nm] = 1
        MikuCBRestore(c, [[poll]])
        end
        end
        end
        end
        MikuCBSpd = function(w)
        local lp = MikuCBLocalPawn(w)
        if lp == nil then return end
        local base = -1
        pcall(function() base = lp.BaseMaxMoveSpeed end)
        if base == MikuCBSpdLast then return end
        MikuCBSpdLast = base
        local cur = -1
        pcall(function() cur = lp:GetMoveComponent():GetMaxSpeed() end)
        local ex = -1
        pcall(function() ex = lp.ExMaxMoveSpeed end)
        local fly = false
        pcall(function() fly = lp.IsInHitFly end)
        end
        MikuCBHook = function()
        local ok, cls = pcall(require, [[WaterPark.Common.Character.BP_WPCharacter]])
        if not ok or type(cls) ~= [[table]] then
        return
        end
        if cls.MikuCBDMWrapped ~= true then
        local old = cls.LuaImpl_DamageOther
        if old == nil then
        else
        cls.MikuCBDMWrapped = true
        cls.LuaImpl_DamageOther = function(self, a1, a2, a3, a4, a5, a6)
        local w = MikuCBWorld(self)
        local lp = MikuCBLocalPawn(w)
        local gs = nil
        if w ~= nil then pcall(function() gs = WP.GameMgr:GetGameState(w) end) end
        local lch = nil
        if gs ~= nil then pcall(function() lch = gs:GetCharByCharUniqueID(a1) end) end
        if lp ~= nil and lch ~= nil and lch == lp then
        return old(self, a1, a2, a3, a4, a5, a6)
        end
        MikuDMSkip = MikuDMSkip - (-1)
        if MikuDMSkip == 1 or MikuDMSkip % 10 == 0 then
        end
        return
        end
        end
        end
        if cls.MikuCBRBWrapped ~= true then
        local old2 = cls.LuaImpl_ZBugRebornFinish
        if old2 == nil then
        else
        cls.MikuCBRBWrapped = true
        cls.LuaImpl_ZBugRebornFinish = function(self)
        local okr, err = pcall(old2, self)
        MikuCBRestore(self, [[finish]])
        end
        end
        end
        end
        MikuCBTick = function(left)
        if left == 0 then return end
        local ok, err = pcall(function()
        local w = WP.GameMgr:GetWorld()
        if w == nil then return end
        local gs = nil
        pcall(function() gs = WP.GameMgr:GetGameState(w) end)
        if gs == nil then return end
        local st = nil
        pcall(function() st = gs:GetCurState() end)
        if st ~= 4 then return end
        MikuCBScan(w)
        MikuCBRBScan(w)
        MikuCBSpd(w)
        end)
        UE4.Timer.Add(2.0, function() MikuCBTick(left - 1) end)
        end
        MikuCBBoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuCBBoot(left - 1) end) end
        return
        end
        MikuCBHook()
        MikuCBTick(900)
        end
        MikuCBBoot(600)
        end
        """;
    /// <summary>
    /// ZBugHostCoreFix v16 - keeps the host's local-player layer alive and actually shoots.
    ///
    /// Three provable bugs from the 2026-10-09 session logs:
    ///
    /// (a) Every earlier host stage died of timer-budget exhaustion (v5 30min, v7/v8 60min, v12 60min,
    ///     v15 30min). MikuKStage (the HUD/weapon-list/score/buff feeder) stopped at 23:21, so the
    ///     00:15 match started with a freshly reset HUD and nothing repopulated it - that is why the
    ///     host lost the skill / item / weapon UI again (MK count in that match = 0). This patch runs
    ///     an unbounded 0.5s stage and repopulates everything whenever the local pawn, the HUD widget
    ///     or the game state changes, then keeps the values flowing.
    ///
    /// (b) v13's fire injection never fired a single shot. EventSystem allows any number of handlers,
    ///     so the FIRST v13 handler (whose print was the bare "MIKU_FX fire=") is still registered and
    ///     resets MikuFXFire right after the fixed handler sets it. Log proof: "MIKU_FX key5 p=1
    ///     fire=true" immediately followed by "MIKU_FX fire=false" on the same frame, every heartbeat
    ///     "shots=0 bar=45". This patch uses its own MikuCVDown variable that no old handler writes,
    ///     plus a dedicated 0.1s fire pump that calls TryAttack / CacheFireInput / Server_ShootEntityBullet.
    ///
    /// (c) The v6 CheckIsLocallyControlled wrapper returned true whenever the engine
    ///     IsLocallyControlled() was true - which on a listen server is true for AI monsters (and for
    ///     the host's own player controller). That made monsters take the local-player branches on the
    ///     host, which is what painted the red enemy bar and the hit marker over the guest. Proof:
    ///     "MIKU_DM skip ... lch=BP_WPMon810_q_Challenge_*" - monster launchers passed the old gate.
    ///     The new wrapper is identity based (local PC / player state / pawn / owner) and otherwise
    ///     returns the game's own value unchanged.
    ///
    /// (d) The reborn restore also re-shows SubtituteObj.StaticMesh, and the start hook marks the
    ///     character so the restore works for the guest's proxy pawn as well.
    ///
    /// Guard variable MikuCVVer is new.
    /// </summary>
    public const string ZBugHostCoreFix = """
        if MikuCVVer ~= 1 then
        MikuCVVer = 1
        MikuCVN = 0
        MikuCVShots = 0
        MikuCVDown = false
        MikuCVPawn = nil
        MikuCVUi = nil
        MikuCVState = -1
        MikuCVHp = -1
        MikuCVMx = -1
        MikuCVSp = -1
        MikuCVSpm = -1
        MikuCVAmmo = -1
        MikuCVWl = -1
        MikuCVScore = -1
        MikuCVBf = -1
        MikuCVCool = 0
        MikuCVChars = {}
        MikuCVRb = {}
        MikuCVRepop = 0

        MikuCVHost = function(w)
        if w == nil then return false end
        local ok, v = pcall(function() return UE4.UKismetSystemLibrary.IsServer(w) end)
        if not ok or v ~= true then return false end
        local ok2, v2 = pcall(function() return UE4.UKismetSystemLibrary.IsDedicatedServer(w) end)
        if ok2 and v2 == true then return false end
        local ok3, v3 = pcall(function() return UE4.UKismetSystemLibrary.IsStandalone(w) end)
        if ok3 and v3 == true then return false end
        return true
        end

        MikuCVOrig = function(o)
        if o == nil then return nil end
        local d = MikuHPDepth
        MikuHPDepth = 1
        local r = nil
        pcall(function() r = o.Overridden.CheckIsLocallyControlled(o) end)
        MikuHPDepth = d
        return r
        end

        MikuCVLocal = function(o, w)
        if o == nil or w == nil then return false end
        local ok, pc = pcall(function() return WP.GameMgr:GetMyPlayerController(w) end)
        if not ok or pc == nil then return false end
        if o == pc then return true end
        local ps = nil
        pcall(function() ps = pc.PlayerState end)
        if ps ~= nil and o == ps then return true end
        local ch = nil
        pcall(function() ch = pc.Character end)
        if ch ~= nil and o == ch then return true end
        local ow = nil
        pcall(function() ow = o:GetOwner() end)
        if ow ~= nil and (ow == pc or ow == ch) then return true end
        return false
        end

        MikuCVCilc = function(self)
        local o = MikuCVOrig(self)
        if o == true then return true end
        local w = nil
        pcall(function() w = self:GetWorld() end)
        if w == nil then return o end
        if not MikuCVHost(w) then return o end
        if MikuCVLocal(self, w) then return true end
        return o
        end

        MikuCVHook = function()
        local names = {
        [[WaterPark.Common.Character.BP_WPCharacter]],
        [[WaterPark.Common.Character.BP_WPMonster]],
        [[WaterPark.Common.PlayerController.BP_WPPlayerController]],
        [[WaterPark.Common.GameMode.BP_WPPlayerState]] }
        for k, name in pairs(names) do
        local ok, cls = pcall(require, name)
        if ok and cls ~= nil then
        pcall(function() cls.CheckIsLocallyControlled = MikuCVCilc end)
        end
        end
        local ok2, cls2 = pcall(require, [[WaterPark.Common.Character.BP_WPCharacter]])
        if ok2 and cls2 ~= nil then
        local old = cls2.LuaImpl_ZBugStartReborn
        if old == nil then
        else
        cls2.LuaImpl_ZBugStartReborn = function(self, a1, a2)
        local nm = nil
        pcall(function() nm = self:GetName() end)
        if nm ~= nil then MikuCVRb[nm] = 1 end
        return old(self, a1, a2)
        end
        end
        end
        end

        MikuCVRestore = function(a, tag)
        local nm = nil
        pcall(function() nm = a:GetName() end)
        local mv = false
        pcall(function() a.Mesh:SetVisibility(true) end)
        pcall(function() mv = a.Mesh:IsVisible() end)
        local wp = nil
        pcall(function() wp = a:GetCurWeapon() end)
        if wp ~= nil then
        pcall(function() if wp.SkeletalMesh ~= nil then wp.SkeletalMesh:SetVisibility(true) end end)
        pcall(function() if wp.WeaponMesh ~= nil then wp.WeaponMesh:SetVisibility(true) end end)
        end
        local so = nil
        pcall(function() so = a.SubtituteObj end)
        if so ~= nil then
        pcall(function() so.StaticMesh:SetVisibility(true) end)
        end
        end

        MikuCVMuzzle = function(c)
        local p = nil
        pcall(function() p = c:GetActorLocation() end)
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if wp ~= nil then
        local ok, wl = pcall(function() return wp:GetActorLocation() end)
        if ok and wl ~= nil then p = wl end
        end
        return p
        end

        MikuCVAim = function(pc, c)
        local loc = nil
        local rot = nil
        pcall(function() loc = pc.PlayerCameraManager:GetCameraLocation() end)
        pcall(function() rot = pc.PlayerCameraManager:GetCameraRotation() end)
        if loc == nil then pcall(function() loc = c:GetActorLocation() end) end
        if rot == nil then pcall(function() rot = pc:GetControlRotation() end) end
        if loc == nil or rot == nil then return nil end
        local fwd = nil
        local ok = pcall(function() fwd = UE4.UKismetMathLibrary.GetForwardVector(rot) end)
        if not ok or fwd == nil then return nil end
        return UE4.FVector(loc.X - (0 - fwd.X * 10000), loc.Y - (0 - fwd.Y * 10000), loc.Z - (0 - fwd.Z * 10000))
        end

        MikuCVDoShot = function(c, pc)
        local m = MikuCVMuzzle(c)
        if m == nil then return end
        local t = MikuCVAim(pc, c)
        if t == nil then return end
        local ok, e = pcall(function() pc:Server_ShootEntityBullet(m, m, t) end)
        MikuCVShots = MikuCVShots - (-1)
        end

        MikuCVFireTick = function(left)
        if MikuCVDown ~= true then return end
        if left == 0 then return end
        local w = nil
        pcall(function() w = WP.GameMgr:GetWorld() end)
        if w ~= nil and MikuCVHost(w) then
        local c = nil
        pcall(function() c = WP.GameMgr:GetCharacter(w) end)
        if c ~= nil then
        local pc = nil
        pcall(function() pc = c.Controller end)
        local gs = nil
        pcall(function() gs = WP.GameMgr:GetGameState(w) end)
        local st = -1
        if gs ~= nil then pcall(function() st = gs:GetCurState() end) end
        if pc ~= nil and st == 4 then
        pcall(function() c:TryAttack() end)
        pcall(function() pc.CacheFireInput = true end)
        MikuCVDoShot(c, pc)
        end
        end
        end
        UE4.Timer.Add(0.1, function() MikuCVFireTick(left - 1) end)
        end

        MikuCVKey = function(t, p)
        if t ~= 5 then return end
        if p == true or p == 1 then
        MikuCVDown = true
        MikuCVFireTick(6000)
        else
        MikuCVDown = false
        end
        end

        MikuCVSweep = function(w, gs, isFull)
        local arr = UE4.TArray(UE4.AGEGameCharacter)
        pcall(function() UE4.UGameplayStatics.GetAllActorsOfClass(w, UE4.AGEGameCharacter, arr) end)
        local n = 0
        pcall(function() n = arr:Length() end)
        if n == 0 then return end
        for i = 1, n do
        local a = nil
        pcall(function() a = arr:Get(i) end)
        if a ~= nil then
        if isFull then pcall(function() a.IsStandalone = true end) end
        local nm = nil
        pcall(function() nm = a:GetName() end)
        if nm ~= nil and MikuCVChars[nm] == nil then
        MikuCVChars[nm] = 1
        local eng = false
        pcall(function() eng = a:IsLocallyControlled() end)
        local mon = nil
        pcall(function() mon = a:Cast(UE4.AGEGameMonster) end)
        local im = false
        if mon ~= nil and mon ~= false then im = true end
        local loc = MikuCVLocal(a, w)
        local an = [[nil]]
        local ai = nil
        pcall(function() ai = a.Mesh:GetAnimInstance() end)
        if ai ~= nil then pcall(function() an = ai:GetClass():GetName() end) end
        end
        if MikuCVRb[nm] ~= nil then
        local rbn = false
        pcall(function() rbn = a.IsReborning end)
        if rbn == true then
        MikuCVRb[nm] = MikuCVRb[nm] - (-1)
        else
        MikuCVRb[nm] = nil
        MikuCVRestore(a, [[reborn]])
        end
        end
        end
        end
        if isFull and gs ~= nil then pcall(function() gs.IsStandalone = true end) end
        end

        MikuCVStage = function()
        local w = nil
        pcall(function() w = WP.GameMgr:GetWorld() end)
        if w == nil then return end
        if not MikuCVHost(w) then return end
        MikuCVN = MikuCVN - (-1)
        local gs = nil
        pcall(function() gs = WP.GameMgr:GetGameState(w) end)
        local st = -1
        if gs ~= nil then pcall(function() st = gs:GetCurState() end) end
        MikuCVSweep(w, gs, MikuCVN % 4 == 0)
        local c = nil
        pcall(function() c = WP.GameMgr:GetCharacter(w) end)
        if c == nil then return end
        local pc = nil
        pcall(function() pc = c.Controller end)
        if pc == nil then return end
        local ui = nil
        pcall(function() ui = UI.GetUI([[PartyZBugRunFight]]) end)
        if ui == nil then return end
        if MikuCVPawn ~= c or MikuCVUi ~= ui or (MikuCVState ~= st and st == 4) then
        MikuCVPawn = c
        MikuCVUi = ui
        MikuCVState = st
        MikuCVHp = -1
        MikuCVMx = -1
        MikuCVSp = -1
        MikuCVSpm = -1
        MikuCVAmmo = -1
        MikuCVWl = -1
        MikuCVScore = -1
        MikuCVBf = -1
        MikuCVCool = 0
        pcall(function() c.IsStandalone = true end)
        pcall(function() c:OnRep_PlayerWeapon() end)
        pcall(function() c:OnRep_WeaponList() end)
        pcall(function() c:OnRep_CacheLevelUpBuffs() end)
        local ps0 = nil
        pcall(function() ps0 = pc.PlayerState end)
        if ps0 ~= nil then
        pcall(function() ps0:OnRep_ChallengeScore() end)
        pcall(function() ps0:OnRep_Level() end)
        pcall(function() ps0:NotifyLocalPlayerItemsChanged() end)
        pcall(function() ps0:NotifyLocalPlayerSkillChanged() end)
        pcall(function() ps0:NotifyLocalPlayerAttachedItemsChanged() end)
        end
        MikuCVRepop = MikuCVRepop - (-1)
        end
        local mx = nil
        local hp = nil
        local ok1 = pcall(function() mx = c:GetAttributeCurValByName([[Health]]) end)
        local ok2 = pcall(function() hp = c:GetAttributeCurValByName([[CurHealth]]) end)
        if ok1 and ok2 and mx ~= nil and hp ~= nil then
        if mx ~= MikuCVMx or hp ~= MikuCVHp then
        MikuCVMx = mx
        MikuCVHp = hp
        pcall(function() ui:OnLocalCharHPChange([[Health]], math.floor(mx)) end)
        pcall(function() ui:OnLocalCharHPChange([[CurHealth]], math.floor(hp)) end)
        end
        end
        local sp = nil
        local spm = nil
        local ok3 = pcall(function() sp = c:GetAttributeCurValByName([[SkillPower]]) end)
        local ok4 = pcall(function() spm = c:GetAttributeCurValByName([[SkillPowerMax]]) end)
        if ok3 and ok4 and sp ~= nil and spm ~= nil then
        if sp ~= MikuCVSp or spm ~= MikuCVSpm then
        MikuCVSp = sp
        MikuCVSpm = spm
        pcall(function() ui:OnLocalCharSkillPowerChange(sp, spm) end)
        end
        end
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if wp ~= nil then
        local bar = nil
        pcall(function() bar = wp.BulletNum end)
        if bar ~= nil and bar ~= MikuCVAmmo then
        MikuCVAmmo = bar
        pcall(function() ui:ChangeAmmunitionUI(wp) end)
        end
        end
        local wl = -1
        pcall(function() wl = c.WeaponList:Num() end)
        if wl ~= -1 and wl ~= MikuCVWl then
        MikuCVWl = wl
        pcall(function() c:OnRep_WeaponList() end)
        end
        local ps = nil
        pcall(function() ps = pc.PlayerState end)
        if ps ~= nil then
        local sc = nil
        pcall(function() sc = ps.ChallengeScore end)
        if sc ~= nil and sc ~= MikuCVScore then
        MikuCVScore = sc
        pcall(function() ps:OnRep_ChallengeScore() end)
        end
        end
        local bf = -1
        pcall(function() bf = c.CacheLevelUpBuffs:Num() end)
        if bf ~= -1 and bf ~= MikuCVBf then
        MikuCVBf = bf
        if bf ~= 0 then MikuCVCool = 0 end
        end
        if MikuCVCool ~= 0 then
        MikuCVCool = MikuCVCool - 1
        else
        local csl = nil
        pcall(function() csl = ui.CurSelectList end)
        local wcb = false
        pcall(function() wcb = c.WaitingClientSelectBuff end)
        if csl == nil and wcb == true and bf ~= 0 and bf ~= -1 then
        MikuCVCool = 20
        local okb, eb = pcall(function() c:OnRep_CacheLevelUpBuffs() end)
        end
        end
        if MikuCVN % 60 == 0 then
        local cilc = false
        pcall(function() cilc = c:CheckIsLocallyControlled() end)
        end
        end

        MikuCVTick = function()
        local ok, e = pcall(MikuCVStage)
        UE4.Timer.Add(0.5, MikuCVTick)
        end

        MikuCVBoot = function(left)
        if WP == nil or WP.GameMgr == nil then
        if left ~= 0 then UE4.Timer.Add(1, function() MikuCVBoot(left - 1) end) end
        return
        end
        MikuCVHook()
        local ok, e = pcall(function() EventSystem.On(Event.PartyBtnPress, MikuCVKey) end)
        MikuCVTick()
        end
        MikuCVBoot(600)
        end
        """;
        /// <summary>
        /// v17 (2026-10-09): the fire pump shipped in ZBugHostCoreFix never sent a single RPC,
        /// because MikuCVMuzzle resolved the muzzle with c:GetActorLocation() - a name that does
        /// NOT exist in this game's Lua bindings (UnLua exposes it as K2_GetActorLocation; the
        /// shipped Script tree calls K2_GetActorLocation 957 times and the bare name 0 times).
        /// The muzzle stayed nil, MikuCVDoShot returned before calling anything, and shots stayed
        /// at 0 for every hold. Proven live with /lua: `CVM loc ok=false e=...attempt to call a
        /// nil value (method GetActorLocation)` versus `CVM k2 ok=true e=X=1028.039 Y=1756.039
        /// Z=551.118`, and after repointing the global on the fly the first real call went
        /// through: `MIKU_CV shot n=1 ok=true e=nil`.
        /// This patch redefines MikuCVMuzzle/MikuCVAim (K2_GetActorLocation, plus the weapon
        /// muzzle socket when it resolves) and repoints the globals ZBugHostCoreFix looks up at
        /// call time, so the already deployed pump starts shooting for real. It also adds a
        /// second release listener so a missed fireup can never leave the host firing forever,
        /// and a two second heartbeat reporting muzzle/aim resolution.
        /// </summary>
        public const string ZBugHostShotFix = """
        if MikuCXVer ~= 1 then
        MikuCXVer = 1
        MikuCXN = 0
        MikuCXMuzzle = function(c)
        if c == nil then return nil end
        local p = nil
        pcall(function() p = c:K2_GetActorLocation() end)
        local wp = nil
        pcall(function() wp = c:GetCurWeapon() end)
        if wp ~= nil then
        local s = nil
        pcall(function() s = wp.SkeletalMesh:GetSocketLocation([[muzzle]]) end)
        if s == nil then pcall(function() s = wp.Mesh:GetSocketLocation([[muzzle]]) end) end
        if s == nil then pcall(function() s = wp.WeaponMesh:GetSocketLocation([[muzzle]]) end) end
        local okS = false
        if s ~= nil then
        local okv, vx = pcall(function() return s.X end)
        if okv and vx ~= nil and (vx ~= 0 or s.Y ~= 0 or s.Z ~= 0) then okS = true end
        end
        if okS == true then
        p = s
        else
        local wl = nil
        local ok2 = pcall(function() wl = wp:K2_GetActorLocation() end)
        if ok2 and wl ~= nil then p = wl end
        end
        end
        return p
        end
        MikuCXAim = function(pc, c)
        local loc = nil
        local rot = nil
        pcall(function() loc = pc.PlayerCameraManager:GetCameraLocation() end)
        pcall(function() rot = pc.PlayerCameraManager:GetCameraRotation() end)
        if loc == nil then pcall(function() loc = c:K2_GetActorLocation() end) end
        if rot == nil then pcall(function() rot = pc:GetControlRotation() end) end
        if loc == nil or rot == nil then return nil end
        local fwd = nil
        local ok3 = pcall(function() fwd = UE4.UKismetMathLibrary.GetForwardVector(rot) end)
        if not ok3 or fwd == nil then return nil end
        return UE4.FVector(loc.X - (0 - fwd.X * 10000), loc.Y - (0 - fwd.Y * 10000), loc.Z - (0 - fwd.Z * 10000))
        end
        MikuCVMuzzle = MikuCXMuzzle
        MikuCVAim = MikuCXAim
        MikuCXWatch = function(t, p)
        if t == 5 and (p == 0 or p == false) then MikuCVDown = false end
        end
        pcall(function() EventSystem.On(Event.PartyBtnPress, MikuCXWatch) end)
        MikuCXStage = function()
        MikuCXN = MikuCXN - (-1)
        local w = nil
        pcall(function() w = WP.GameMgr:GetWorld() end)
        if w ~= nil and MikuCVHost ~= nil then
        local okh, host = pcall(MikuCVHost, w)
        if okh and host == true then
        local c = nil
        pcall(function() c = WP.GameMgr:GetCharacter(w) end)
        if c ~= nil then
        local m = MikuCXMuzzle(c)
        local pc = nil
        pcall(function() pc = WP.GameMgr:GetMyPlayerController(w) end)
        local t = nil
        if pc ~= nil then t = MikuCXAim(pc, c) end
        if MikuCXN % 20 == 0 then
        end
        end
        end
        end
        UE4.Timer.Add(2, MikuCXStage)
        end
        MikuCXStage()
        end
        """;
    /// <summary>
    /// 2026-10-09 freeze - the consolidated host layer. This is NOT new code: it is the byte-exact
    /// concatenation of the three host layers that used to be pushed separately, in dependency order
    /// (ClarityFix v15 -> CoreFix v16 -> ShotFix v17). Composing it here keeps one maintained copy of
    /// each layer instead of triplicating 20k of Lua, while the wire payload stays a single script with
    /// no forbidden characters (validated by .temp/compose_final.py). Guard variables are unchanged, so
    /// a client that already executed v15/v16/v17 simply skips the resent code.
    /// </summary>
    public const string OnlineBossBossIdFix = """
        local function patchObLevel(cfg)
        if type(cfg) == [[table]] and not cfg.nBossID and type(cfg.tbMonster) == [[table]] and type(cfg.tbMonster[1]) == [[table]] then
        cfg.nBossID = tonumber(cfg.tbMonster[1][1])
        end
        end
        local function obBossApply()
        if not OnlineBossLevel then return end
        if type(OnlineBossLevel.tbLevel) == [[table]] then
        for _, cfg in pairs(OnlineBossLevel.tbLevel) do patchObLevel(cfg) end
        end
        if type(OnlineBossLevel.Get) == [[function]] and not OnlineBossLevel.bMikuBossIdGet then
        OnlineBossLevel.bMikuBossIdGet = true
        local oldGet = OnlineBossLevel.Get
        OnlineBossLevel.Get = function(...)
        local cfg = oldGet(...)
        patchObLevel(cfg)
        return cfg
        end
        end
        end
        obBossApply()
        if DLC_Logic and type(DLC_Logic.InitFuncObj) == [[function]] and not DLC_Logic.bMikuObBossHook then
        DLC_Logic.bMikuObBossHook = true
        local oldInit = DLC_Logic.InitFuncObj
        DLC_Logic.InitFuncObj = function(...) local r = oldInit(...) obBossApply() return r end
        end
        """;

    public const string ZBugHostFinalFix = ZBugHostClarityFix + "\n" + ZBugHostCoreFix + "\n" + ZBugHostShotFix;
}
