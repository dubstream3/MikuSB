using MikuSB.Util;

namespace MikuSB.Data;

/// <summary>
/// DLC eras the server refuses to serve.
///
/// Eras 1-4 shipped with the caps/UI assets of the 1.x client, and those assets are not in the
/// resource packs the server is built against any more (no key art, no gallery entries, no trial
/// activities: <c>activities.json</c> has no rows for them and <c>UI/Picture/Localization</c> only
/// keeps 324-byte placeholders). Serving one of them seeds the era attributes and pushes an era
/// window while the client has nothing to draw, so the DLC page comes up empty and every entry in
/// it errors out. They are therefore withdrawn: the command rejects them, the admin panel keeps the
/// cards as a record of what used to exist but cannot switch to them.
/// </summary>
public static class DlcEraPolicy
{
    private static readonly uint[] retired = [1u, 2u, 3u, 4u];

    /// <summary>Ids that are no longer served, in ascending order.</summary>
    public static IReadOnlyList<uint> Retired => retired;

    /// <summary>
    /// Optional runtime probe wired by the mod manager: returns true when the DLC 1-4 extension pak
    /// is present and enabled in the game's <c>Game\Content\Paks\mods</c> folder. Kept as a delegate
    /// so <c>Common</c> stays free of any dependency on <c>SdkServer</c>.
    /// </summary>
    public static Func<bool>? IsRetiredErasModEnabled { get; set; }

    /// <summary>
    /// True when <paramref name="id"/> must not be served (0, the "no era" id, is never retired).
    /// <see cref="Configuration.ServerOption.ServeRetiredDlcEras"/> or an enabled DLC 1-4 mod pak
    /// lifts the refusal; the list itself stays, so the admin panel and the "/dlc" reply still report
    /// which eras are stock-withdrawn.
    /// </summary>
    public static bool IsRetired(uint id)
    {
        foreach (var retiredId in retired)
        {
            if (retiredId == id)
                return !(ConfigManager.Config.ServerOption.ServeRetiredDlcEras
                         || (IsRetiredErasModEnabled?.Invoke() ?? false));
        }

        return false;
    }

    /// <summary>"1, 2, 3, 4" - for command replies and log lines.</summary>
    public static string RetiredList => string.Join(", ", retired);
}
