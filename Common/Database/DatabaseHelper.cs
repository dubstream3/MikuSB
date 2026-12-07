using MikuSB.Database.Account;
using MikuSB.Internationalization;
using MikuSB.Database.Player;
using MikuSB.Util;
using SqlSugar;
using System.Collections.Concurrent;
using System.Globalization;

namespace MikuSB.Database;

public class DatabaseHelper
{
    public static Logger logger = new("Database");
    public static SqlSugarScope? sqlSugarScope;
    public static readonly ConcurrentDictionary<int, List<BaseDatabaseDataHelper>> UidInstanceMap = [];
    private static readonly ConcurrentDictionary<int, byte> PendingSaveUids = [];

    public static void QueueSave(int uid) => PendingSaveUids.TryAdd(uid, 0);
    public static long LastSaveTick = DateTime.UtcNow.Ticks;

    private static int _saving = 0;
    private static readonly object SaveSync = new();

    /// <summary>Commits detached account rows before exposing them to login and autosave.</summary>
    public static void CommitAccountState(PlayerGameData player, Character.CharacterData characters,
        Inventory.InventoryData inventory, Lineup.LineupData lineup)
    {
        lock (SaveSync)
        {
            var db = sqlSugarScope ?? throw new InvalidOperationException("Database is unavailable.");
            db.Ado.BeginTran();
            try
            {
                db.Storageable(player).ExecuteCommand();
                db.Storageable(characters).ExecuteCommand();
                db.Storageable(inventory).ExecuteCommand();
                db.Storageable(lineup).ExecuteCommand();
                SaveCompleteAllQuestLevels(player);
                db.Ado.CommitTran();
            }
            catch
            {
                db.Ado.RollbackTran();
                completeAllQuestColumnExists = null;
                throw;
            }

            UidInstanceMap.AddOrUpdate(player.Uid, [player, characters, inventory, lineup], (_, rows) =>
            [.. rows.Where(row => row is not (PlayerGameData or Character.CharacterData or Inventory.InventoryData or Lineup.LineupData)),
                player, characters, inventory, lineup]);
        }
    }
    private static Task? _saveTask;
    private static CancellationTokenSource? _cts;
    private const string CompleteAllQuestColumn = nameof(PlayerGameData.CompleteAllQuestLevels);
    private static bool? completeAllQuestColumnExists;
    public static bool LoadAccount;
    public static bool LoadAllData;

    public void Initialize()
    {
        logger.Info(I18NManager.Translate("Server.ServerInfo.LoadingItem", I18NManager.Translate("Word.Database")));
        var f = new FileInfo(ConfigManager.Config.Path.DatabasePath + "/" + ConfigManager.Config.GameServer.DatabaseName);
        if (!f.Exists && f.Directory != null) f.Directory.Create();

        sqlSugarScope = new SqlSugarScope(new ConnectionConfig
        {
            ConnectionString = $"Data Source={f.FullName};",
            DbType = DbType.Sqlite,
            IsAutoCloseConnection = true,
            ConfigureExternalServices = new ConfigureExternalServices
            {
                SerializeService = new CustomSerializeService()
            }
        });

        PrepareInitialBootstrapColumn(sqlSugarScope);
        InitializeSqlite();
        RepairInitialBootstrapValues(sqlSugarScope);

        var baseType = typeof(BaseDatabaseDataHelper);
        var assembly = typeof(BaseDatabaseDataHelper).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));

        var list = sqlSugarScope.Queryable<AccountData>().ToList();
        foreach (var inst in list)
        {
            if (!UidInstanceMap.TryGetValue(inst.Uid, out var value))
            {
                value = [];
                UidInstanceMap[inst.Uid] = value;
            }

            value.Add(inst); // add to the map
        }

        // start dispatch server
        LoadAccount = true;

        var res = Parallel.ForEach(list, account =>
        {
            Parallel.ForEach(types, t =>
            {
                if (t == typeof(AccountData)) return; // skip the account data

                try
                {
                    typeof(DatabaseHelper).GetMethod(nameof(InitializeTable))?.MakeGenericMethod(t)
                        .Invoke(null, [account.Uid]);
                }
                catch (Exception e)
                {
                    logger.Error("Database initialization error: ", e);
                }
                
            }); // cache the data
        });

        while (!res.IsCompleted)
        {
            Thread.Sleep(100);
        }

        _cts = new CancellationTokenSource();
        _saveTask = RunAutoSave(_cts.Token);

        LoadAllData = true;
    }

    private static void PrepareInitialBootstrapColumn(SqlSugarScope db)
    {
        var columns = db.Ado.SqlQuery<string>("SELECT name FROM pragma_table_info('Player')");
        if (columns.Count == 0 || columns.Contains(nameof(PlayerGameData.InitialBootstrapSeeded), StringComparer.OrdinalIgnoreCase))
            return;

        db.Ado.ExecuteCommand("""
            ALTER TABLE "Player" ADD COLUMN "InitialBootstrapSeeded" bit NOT NULL DEFAULT 0
            """);
    }

    private static void RepairInitialBootstrapValues(SqlSugarScope db)
    {
        // SQLite CodeFirst filled this new bit column with empty strings for existing rows.
        // Repair those values before SqlSugar materializes any PlayerGameData.
        var repaired = db.Ado.ExecuteCommand("""
            UPDATE "Player" SET "InitialBootstrapSeeded" = 0
            WHERE "InitialBootstrapSeeded" IS NULL
               OR (typeof("InitialBootstrapSeeded") = 'text' AND trim("InitialBootstrapSeeded") = '')
            """);
        if (repaired > 0) logger.Info($"Repaired the initial bootstrap flag for {repaired} player row(s).");
    }

    public static void InitializeTable<T>(int uid) where T : BaseDatabaseDataHelper, new()
    {
        var list = sqlSugarScope?.Queryable<T>()
            .Select(x => x)
            .Select<T>()
            .Where(x => x.Uid == uid)
            .ToList();

        foreach (var inst in list!.Select(instance => (instance as BaseDatabaseDataHelper)!))
        {
            if (!UidInstanceMap.TryGetValue(inst.Uid, out var value))
            {
                value = [];
                UidInstanceMap[inst.Uid] = value;
            }

            value.Add(inst); // add to the map
        }
    }

    public static void InitializeSqlite()
    {
        var baseType = typeof(BaseDatabaseDataHelper);
        var assembly = typeof(BaseDatabaseDataHelper).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));
        foreach (var type in types)
            typeof(DatabaseHelper).GetMethod("InitializeSqliteTable")?.MakeGenericMethod(type).Invoke(null, null);
    }

    // DO NOT DEL ReSharper disable once UnusedMember.Global
    public static void InitializeSqliteTable<T>() where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            sqlSugarScope?.CodeFirst.InitTables<T>();
        }
        catch
        {
            // ignored
        }
    }

    public static T? GetInstance<T>(int uid, bool forceReload = false, bool throwOnError = false) where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            if (!forceReload && UidInstanceMap.TryGetValue(uid, out var value))
            {
                var instance = value.OfType<T>().FirstOrDefault();
                if (instance != null) return instance;
            }
            var t = sqlSugarScope?.Queryable<T>()
                .Where(x => x.Uid == uid)
                .ToList();

            if (t is { Count: > 0 })
            {
                var instance = t[0];

                if (!UidInstanceMap.TryGetValue(uid, out var list))
                {
                    list = new List<BaseDatabaseDataHelper>();
                    UidInstanceMap[uid] = list;
                }
                else
                {
                    list.RemoveAll(i => i is T);
                }

                list.Add(instance);
                return instance;
            }

            return null;
        }
        catch (Exception e) when (!throwOnError)
        {
            logger.Error("Unsupported type", e);
            return null;
        }
    }

    public static T GetInstanceOrCreateNew<T>(int uid) where T : BaseDatabaseDataHelper, new()
    {
        var instance = GetInstance<T>(uid);
        if (instance != null) return instance;

        instance = new T
        {
            Uid = uid
        };
        CreateInstance(instance);

        return instance;
    }

    public static List<T>? GetAllInstance<T>() where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            return sqlSugarScope?.Queryable<T>()
                .Select(x => x)
                .ToList();
        }
        catch (Exception e)
        {
            logger.Error("Unsupported type", e);
            return null;
        }
    }

    public static void UpdateInstance<T>(T instance) where T : BaseDatabaseDataHelper, new()
    {
        sqlSugarScope?.Updateable(instance).ExecuteCommand();
    }

    public static void CreateInstance<T>(T instance) where T : BaseDatabaseDataHelper, new()
    {
        sqlSugarScope?.Insertable(instance).ExecuteCommand();
        if (!UidInstanceMap.TryGetValue(instance.Uid, out var value))
        {
            value = [];
            UidInstanceMap[instance.Uid] = value;
        }
        value.Add(instance);
    }

    public static void DeleteInstance<T>(int key) where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            sqlSugarScope?.Deleteable<T>().Where(x => x.Uid == key).ExecuteCommand();
        }
        catch (Exception e)
        {
            logger.Error("An error occurred while delete the database", e);
        }
    }

    public static void DeleteAllInstance(int key)
    {

        var value = UidInstanceMap[key];
        var baseType = typeof(BaseDatabaseDataHelper);
        var assembly = typeof(BaseDatabaseDataHelper).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));
        foreach (var type in types)
        {
            var instance = value.Find(x => x.GetType() == type);
            if (instance != null)
                typeof(DatabaseHelper).GetMethod("DeleteInstance")?.MakeGenericMethod(type)
                    .Invoke(null, [key]);
        }

        if (UidInstanceMap.TryRemove(key, out var instances))
            PendingSaveUids.TryRemove(key, out _);
    }

    public static void Stop()
    {
        _cts?.Cancel();
    }

    public static async Task WaitAsync()
    {
        if (_saveTask != null)
            await _saveTask;
    }

    private static async Task RunAutoSave(CancellationToken token)
    {
        LastSaveTick = DateTime.UtcNow.Ticks;
        try
        {
            while (!token.IsCancellationRequested)
            {
                CalcSaveDatabase();
                await Task.Delay(100, token);
            }
        }
        catch (OperationCanceledException)
        {
            // exit normally
            // Console.WriteLine($"RunAutoSave exit! - OperationCanceledException");
        }
    }

    // Auto save per 5 min
    public static void CalcSaveDatabase()
    {
        if (LastSaveTick + TimeSpan.TicksPerMinute * 5 > DateTime.UtcNow.Ticks) return;
        SaveDatabase();
    }

    public static void SaveDatabase()
    {
        // ensure only one SaveDatabase() runnig
        if (Interlocked.Exchange(ref _saving, 1) == 1)
            return;

        try
        {
            lock (SaveSync)
            {
                var prev = DateTime.Now;
                foreach (var uid in PendingSaveUids.Keys)
                {
                    if (!PendingSaveUids.TryRemove(uid, out _) || !UidInstanceMap.TryGetValue(uid, out var value))
                        continue;
                    var baseType = typeof(BaseDatabaseDataHelper);
                    var assembly = typeof(BaseDatabaseDataHelper).Assembly;
                    var types = assembly.GetTypes().Where(t => t.IsSubclassOf(baseType));
                    foreach (var type in types)
                    {
                        var instance = value.Find(x => x.GetType() == type);
                        if (instance != null)
                            typeof(DatabaseHelper).GetMethod("SaveDatabaseType")?.MakeGenericMethod(type)
                                .Invoke(null, [instance]);
                    }
                }

                var t = (DateTime.Now - prev).TotalSeconds;
                logger.Info(I18NManager.Translate("Server.ServerInfo.SaveDatabase",
                    Math.Round(t, 2).ToString(CultureInfo.InvariantCulture)));
            }
        }
        catch (Exception e)
        {
            logger.Error("An error occurred while saving the database", e);
        }
        finally
        {
            // release lock
            Volatile.Write(ref _saving, 0);
        }

        LastSaveTick = DateTime.UtcNow.Ticks;
    }

    // DO NOT DEL ReSharper save database from cache
    public static void SaveDatabaseType<T>(T instance) where T : BaseDatabaseDataHelper, new()
    {
        try
        {
            sqlSugarScope?.Updateable(instance).ExecuteCommand();
        }
        catch (Exception e)
        {
            logger.Error("An error occurred while saving the database", e);
        }
    }

    public static bool LoadCompleteAllQuestLevels(int uid)
    {
        if (sqlSugarScope == null || !HasCompleteAllQuestColumn())
            return false;

        return sqlSugarScope.Ado
            .SqlQuery<int>($"SELECT COALESCE(\"{CompleteAllQuestColumn}\", 0) FROM \"Player\" WHERE \"Uid\" = @Uid",
                new SugarParameter("@Uid", uid))
            .FirstOrDefault() != 0;
    }

    public static void SaveCompleteAllQuestLevels(PlayerGameData player)
    {
        if (sqlSugarScope == null)
            return;

        var hasColumn = HasCompleteAllQuestColumn();
        if (!hasColumn && !player.CompleteAllQuestLevels)
            return;

        if (!hasColumn)
        {
            sqlSugarScope.Ado.ExecuteCommand(
                $"ALTER TABLE \"Player\" ADD COLUMN \"{CompleteAllQuestColumn}\" INTEGER NOT NULL DEFAULT 0");
            completeAllQuestColumnExists = true;
        }

        sqlSugarScope.Ado.ExecuteCommand(
            $"UPDATE \"Player\" SET \"{CompleteAllQuestColumn}\" = @Value WHERE \"Uid\" = @Uid",
            new SugarParameter("@Value", player.CompleteAllQuestLevels ? 1 : 0),
            new SugarParameter("@Uid", player.Uid));
    }

    private static bool HasCompleteAllQuestColumn()
    {
        if (completeAllQuestColumnExists.HasValue)
            return completeAllQuestColumnExists.Value;

        completeAllQuestColumnExists = sqlSugarScope!.DbMaintenance.IsAnyColumn("Player", CompleteAllQuestColumn);
        return completeAllQuestColumnExists.Value;
    }
}
