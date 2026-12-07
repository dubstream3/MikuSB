using System.Text.Json;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Account;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Database.Lineup;
using MikuSB.Database.Player;
using MikuSB.GameServer.Game.Character;
using MikuSB.GameServer.Game.Inventory;
using MikuSB.GameServer.Game.Lineup;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Quest;
using MikuSB.GameServer.Game.Riki;
using MikuSB.GameServer.Server;
using MikuSB.Proto;
using MikuSB.Util;
using Newtonsoft.Json;

namespace MikuSB.GameServer.Game.Admin;

public static partial class AccountAdminService
{
    private static readonly Logger Log = new("AccountAdmin");
    private const int SnapshotLimit = 20;

    private sealed record Snapshot(PlayerGameData Player, CharacterData Characters, InventoryData Inventory, LineupData Lineup);
    private sealed record BackupInfo(string Id, DateTime CreatedAt, long Size);

    public static object SearchCatalog(string? category, string? query, int limit, string? lang = null) =>
        new { items = ItemNameCatalog.Search(category, query, limit, lang).ToArray() };

    public static async Task<AccountAdminResult> ExecuteAsync(AccountAdminRequest request)
    {
        if (!DatabaseHelper.LoadAllData || !ResourceManager.IsLoaded)
            return Error(503, "db_not_ready", "Account data and resource tables are loading.");

        var gate = Connection.AccountGate(request.Uid);
        await gate.WaitAsync();
        try
        {
            var account = AccountData.GetAccountByUid(request.Uid);
            if (account == null) return Error(404, "not_found", "Account not found.");

            var online = Listener.GetActiveConnection(request.Uid);
            var body = request.Body;
            var isRead = request.Operation.StartsWith("get_", StringComparison.Ordinal);
            // Manual snapshots can capture an active account between authenticated packets.
            if (request.Operation == "disconnect")
            {
                if (online != null) await Disconnect(online, request);
                return Ok(new { online = false });
            }
            if (!isRead && request.Operation != "backup" && online != null && !Bool(body, "force_disconnect"))
                return Error(409, "account_online", "The account is logged in.");
            if (request.Operation == "get_backups") return Ok(new { items = ListBackups(request.Uid) });

            var existing = LoadSnapshot(request.Uid);
            if (isRead)
                return Ok(Read(request, account, existing, online != null));

            if (request.Operation == "backup")
            {
                if (existing == null) return Error(404, "not_found", "The account has no game data yet.");
                return Ok(WriteBackup(existing, "manual"));
            }

            var snapshot = request.Operation == "restore" ? ReadBackup(request.Uid, request.Id) :
                existing == null ? EmptySnapshot(account) : Clone(existing);
            var player = WorkingPlayer(snapshot);
            Snapshot? baseline = null;
            if (request.Operation != "restore" && existing == null)
            {
                await SeedNewAccount(player);
                baseline = Clone(snapshot);
            }

            object? item = null;
            switch (request.Operation)
            {
                case "preset": await ApplyModules(player, Preset(body), body); break;
                case "modules": await ApplyModules(player, ModuleSelection(body), body); break;
                case "restore": break;
                default: item = await Edit(request, player); break;
            }

            if (request.Operation != "restore")
            {
                player.Data.InitialBootstrapSeeded = true;
                if (request.Operation is "add_character" or "edit_character" or "delete_character" or "delete_inventory" ||
                    existing == null && request.Operation is not ("preset" or "modules"))
                    await RepairReferences(player);
            }

            if (online != null) await Disconnect(online, request);

            var backup = request.Operation is "preset" or "modules" or "restore"
                ? WriteBackup(existing ?? baseline ?? EmptySnapshot(account), request.Operation) : null;
            DatabaseHelper.CommitAccountState(snapshot.Player, snapshot.Characters, snapshot.Inventory, snapshot.Lineup);
            Log.Info($"Applied {request.Operation} to uid={request.Uid}, backup={backup?.Id ?? "none"}.");
            return Ok(new { updated = request.Uid, backup, item });
        }
        catch (ArgumentException ex) { return Error(400, "invalid_arguments", ex.Message); }
        catch (KeyNotFoundException ex) { return Error(404, "not_found", ex.Message); }
        catch (OverflowException) { return Error(400, "invalid_arguments", "The number is out of range."); }
        catch (Exception ex)
        {
            Log.Error($"Failed {request.Operation} for uid={request.Uid}.", ex);
            return Error(500, "account_operation_failed", "The account operation failed. See the server log.");
        }
        finally { gate.Release(); }
    }

    private static async Task Disconnect(Connection online, AccountAdminRequest request)
    {
        try { await online.SendPacket(CmdIds.NtfLogout); }
        finally { online.Stop(); }
        Log.Info($"Disconnected uid={request.Uid} for {request.Operation}.");
    }

    private static Snapshot? LoadSnapshot(int uid)
    {
        var data = DatabaseHelper.GetInstance<PlayerGameData>(uid, throwOnError: true);
        if (data == null) return null;
        data.CompleteAllQuestLevels = DatabaseHelper.LoadCompleteAllQuestLevels(uid);
        return new Snapshot(data, DatabaseHelper.GetInstance<CharacterData>(uid, throwOnError: true) ?? new() { Uid = uid },
            DatabaseHelper.GetInstance<InventoryData>(uid, throwOnError: true) ?? new() { Uid = uid },
            DatabaseHelper.GetInstance<LineupData>(uid, throwOnError: true) ?? new() { Uid = uid });
    }

    private static Snapshot EmptySnapshot(AccountData account) => new(
        new PlayerGameData { Uid = account.Uid, Name = PlayerGameData.NormalizeDisplayName(account.Username) },
        new CharacterData { Uid = account.Uid }, new InventoryData { Uid = account.Uid }, new LineupData { Uid = account.Uid });

    private static Snapshot Clone(Snapshot source) => Deserialize(JsonConvert.SerializeObject(source));
    private static Snapshot Deserialize(string json) => JsonConvert.DeserializeObject<Snapshot>(json)
        ?? throw new InvalidDataException("Missing account snapshot data.");

    private static PlayerInstance WorkingPlayer(Snapshot snapshot)
    {
        var player = new PlayerInstance(snapshot.Player) { Uid = snapshot.Player.Uid, Initialized = true };
        player.InventoryManager = new InventoryManager(player, snapshot.Inventory);
        player.CharacterManager = new CharacterManager(player, snapshot.Characters);
        player.LineupManager = new LineupManager(player, snapshot.Lineup);
        player.QuestManager = new QuestManager(player);
        player.RikiManager = new RikiManager(player);
        return player;
    }

    private static string BackupDirectory(int uid) => Path.Combine(ConfigManager.Config.Path.DatabasePath, "Backups", uid.ToString());
    private static BackupInfo[] ListBackups(int uid)
    {
        var directory = BackupDirectory(uid);
        if (!Directory.Exists(directory)) return [];
        return new DirectoryInfo(directory).EnumerateFiles("*.json")
            .Where(file => ValidBackupName(file.Name))
            .OrderByDescending(file => file.Name, StringComparer.Ordinal)
            .Select(file => new BackupInfo(file.Name, file.LastWriteTimeUtc, file.Length)).ToArray();
    }

    private static bool ValidBackupName(string? id) => id is { Length: > 5 and < 100 } &&
        id.EndsWith(".json", StringComparison.Ordinal) && id[..^5].All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static BackupInfo WriteBackup(Snapshot snapshot, string reason)
    {
        var uid = snapshot.Player.Uid;
        var directory = BackupDirectory(uid);
        Directory.CreateDirectory(directory);
        var id = $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{reason}.json";
        var path = Path.Combine(directory, id);
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonConvert.SerializeObject(snapshot));
            File.Move(temporary, path);
        }
        finally { File.Delete(temporary); }

        var backups = ListBackups(uid);
        foreach (var stale in backups.Skip(SnapshotLimit))
        {
            try { File.Delete(Path.Combine(directory, stale.Id)); }
            catch (IOException ex) { Log.Error($"Failed to rotate backup for uid={uid}.", ex); }
            catch (UnauthorizedAccessException ex) { Log.Error($"Failed to rotate backup for uid={uid}.", ex); }
        }
        Log.Info($"Created account backup {id} for uid={uid}.");
        return backups.First(backup => backup.Id == id);
    }

    private static Snapshot ReadBackup(int uid, string? id)
    {
        if (!ValidBackupName(id)) throw new ArgumentException("Invalid backup ID.");
        var path = Path.Combine(BackupDirectory(uid), id!);
        if (!File.Exists(path)) throw new KeyNotFoundException("Backup not found.");
        var snapshot = Deserialize(File.ReadAllText(path));
        if (snapshot.Player.Uid != uid || snapshot.Characters.Uid != uid || snapshot.Inventory.Uid != uid ||
            snapshot.Lineup.Uid != uid) throw new ArgumentException("The backup belongs to another account.");
        return snapshot;
    }

    private static AccountAdminResult Ok(object data) => new(200, data);
    private static AccountAdminResult Error(int status, string code, string message) => new(status, new { code, message });

    private static JsonElement Field(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var value) ? value : default;
    private static string? String(JsonElement body, string name)
    {
        var value = Field(body, name);
        if (value.ValueKind == JsonValueKind.Undefined) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        throw new ArgumentException($"{name} must be a string.");
    }
    private static bool Bool(JsonElement body, string name)
    {
        var value = Field(body, name);
        if (value.ValueKind == JsonValueKind.Undefined) return false;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
        throw new ArgumentException($"{name} must be a boolean.");
    }
    private static uint? UInt(JsonElement body, string name)
    {
        var value = Field(body, name);
        return value.ValueKind == JsonValueKind.Undefined ? null : Id(value.ToString(), name);
    }
    private static uint Id(string? text, string name) => uint.TryParse(text, out var id) ? id :
        throw new ArgumentException($"{name} must be an unsigned integer.");
}
