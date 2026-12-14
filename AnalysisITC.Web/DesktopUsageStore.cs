using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace AnalysisITC.Web;

public sealed record DesktopUsageTotal(string Key, long Launches);
public sealed record DesktopUsageBucket(string Dimension, string Key, long Launches, long UniqueInstallations);
public sealed record DesktopUsagePeriod(string Kind, DateOnly Start, DateOnly End, long Launches,
    long UniqueInstallations, IReadOnlyList<DesktopUsageBucket> Buckets);
public sealed record DesktopUsageSnapshot(DateTimeOffset CollectionStartedUtc, DateOnly AsOfDate, long AllTimeLaunches,
    IReadOnlyList<DesktopUsageTotal> PlatformTotals, IReadOnlyList<DesktopUsageTotal> EditionTotals,
    IReadOnlyList<DesktopUsageTotal> VersionTotals, IReadOnlyList<DesktopUsagePeriod> Periods);

/// <summary>Period ends are exclusive. Dates follow the MIST reporting calendar.</summary>
public sealed class DesktopUsageStore(string databasePath, TimeProvider clock)
{
    internal static readonly TimeZoneInfo Copenhagen = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");
    readonly string path = Path.GetFullPath(databasePath);
    readonly object initializationLock = new();
    bool initialized;

    public void RecordLaunch(Guid installationId, string platform, string version)
    {
        if (installationId == Guid.Empty) throw new ArgumentException("Expected an installation ID.", nameof(installationId));
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var state = Advance(db, tx);
        var digest = HMACSHA256.HashData(state.Key, installationId.ToByteArray());
        var date = Format(state.Today);
        using var write = Command(db, tx, """
            INSERT INTO daily_counts(day,platform,version,launches) VALUES($day,$platform,$version,1)
                ON CONFLICT(day,platform,version) DO UPDATE SET launches=launches+1;
            INSERT INTO recent(day,digest,platform,version) VALUES($day,$digest,$platform,$version)
                ON CONFLICT(day,digest) DO UPDATE SET platform=excluded.platform,version=excluded.version;
            INSERT INTO month_members(digest,platform,version) VALUES($digest,$platform,$version)
                ON CONFLICT(digest) DO UPDATE SET platform=excluded.platform,version=excluded.version;
            """, ("$day", date), ("$digest", digest), ("$platform", platform), ("$version", version));
        write.ExecuteNonQuery();
        tx.Commit();
    }

    public void FinalizePeriods()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        Advance(db, tx);
        tx.Commit();
    }

    // The checkpoint advances in the same write transaction as ingestion, archival and pruning.
    // A restart or overlapping CLI query can never archive a half-written day.
    (DateOnly Today, DateTimeOffset Started, byte[] Key) Advance(SqliteConnection db, SqliteTransaction tx)
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Copenhagen).DateTime);
        using var state = Command(db, tx, "SELECT started_utc,open_day,digest_key FROM collection WHERE id=1");
        DateTimeOffset started;
        DateOnly openDay;
        byte[] key;
        using (var row = state.ExecuteReader())
        {
            row.Read();
            started = DateTimeOffset.Parse(row.GetString(0), CultureInfo.InvariantCulture);
            openDay = Parse(row.GetString(1));
            key = (byte[])row.GetValue(2);
        }
        if (today < openDay) throw new InvalidOperationException("The reporting clock precedes the last closed day.");
        if (today == openDay) return (today, started, key);

        for (var day = openDay; day < today; day = day.AddDays(1))
        {
            foreach (var kind in PeriodKinds(day, closing: true))
            {
                var period = Calculate(db, tx, kind, day);
                Archive(db, tx, period);
                if (kind == "month")
                {
                    using var clear = Command(db, tx, "DELETE FROM month_members");
                    clear.ExecuteNonQuery();
                }
            }
        }
        using var finish = Command(db, tx, """
            DELETE FROM recent WHERE day < $oldest;
            UPDATE collection SET open_day=$today WHERE id=1;
            """, ("$oldest", Format(today.AddDays(-29))), ("$today", Format(today)));
        finish.ExecuteNonQuery();
        return (today, started, key);
    }

    static IEnumerable<string> PeriodKinds(DateOnly day, bool closing)
    {
        yield return "daily";
        yield return "7d";
        yield return "30d";
        if (!closing || day.DayOfWeek == DayOfWeek.Sunday) yield return "week";
        if (!closing || day.AddDays(1).Day == 1) yield return "month";
    }

    internal static (DateOnly Start, DateOnly End) PeriodBounds(string kind, DateOnly day)
    {
        var start = kind switch
        {
            "7d" => day.AddDays(-6),
            "30d" => day.AddDays(-29),
            "week" => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
            "month" => new DateOnly(day.Year, day.Month, 1),
            "daily" => day,
            _ => throw new ArgumentException("Unknown usage period.")
        };
        var end = kind switch { "week" => start.AddDays(7), "month" => start.AddMonths(1), _ => day.AddDays(1) };
        return (start, end);
    }

    internal static string OperatingSystemName(string platform) => platform switch
    {
        "macos-native" or "macos-avalonia" => "macOS",
        "windows-avalonia" => "Windows",
        "linux-avalonia" => "Linux",
        _ => throw new InvalidDataException("Unknown desktop platform.")
    };

    static DesktopUsagePeriod Calculate(SqliteConnection db, SqliteTransaction tx, string kind, DateOnly day)
    {
        var (start, end) = PeriodBounds(kind, day);
        var buckets = new Dictionary<(string Dimension, string Key), (long Launches, long Unique)>();
        long totalLaunches = 0, totalUnique = 0;

        void Add(string platform, string version, long launches, long unique)
        {
            totalLaunches += launches;
            totalUnique += unique;
            var os = OperatingSystemName(platform);
            var edition = platform == "macos-native" ? "native" : "avalonia";
            foreach (var bucket in new[] { ("os", os), ("platform_token", platform), ("edition", edition), ("version", version) })
            {
                var previous = buckets.GetValueOrDefault(bucket);
                buckets[bucket] = (previous.Launches + launches, previous.Unique + unique);
            }
        }

        using (var launches = Command(db, tx, """
            SELECT platform,version,SUM(launches) FROM daily_counts
            WHERE day >= $start AND day <= $day GROUP BY platform,version
            """, ("$start", Format(start)), ("$day", Format(day))))
        using (var rows = launches.ExecuteReader())
            while (rows.Read()) Add(rows.GetString(0), rows.GetString(1), rows.GetInt64(2), 0);

        // A 31-day month can outlive the oldest daily digest. Its current membership
        // is maintained on receipt and discarded as soon as the calendar month closes.
        using var members = kind == "month"
            ? Command(db, tx, "SELECT platform,version,COUNT(*) FROM month_members GROUP BY platform,version")
            : Command(db, tx, """
                WITH ranked AS (
                    SELECT platform,version,ROW_NUMBER() OVER (PARTITION BY digest ORDER BY day DESC) AS position
                    FROM recent WHERE day >= $start AND day <= $day)
                SELECT platform,version,COUNT(*) FROM ranked WHERE position=1 GROUP BY platform,version
                """, ("$start", Format(start)), ("$day", Format(day)));
        using (var rows = members.ExecuteReader())
            while (rows.Read()) Add(rows.GetString(0), rows.GetString(1), 0, rows.GetInt64(2));

        return new(kind, start, end, totalLaunches, totalUnique, buckets.Select(p =>
            new DesktopUsageBucket(p.Key.Dimension, p.Key.Key, p.Value.Launches, p.Value.Unique)).ToArray());
    }

    static void Archive(SqliteConnection db, SqliteTransaction tx, DesktopUsagePeriod period)
    {
        using var insert = Command(db, tx, """
            INSERT INTO archive(kind,start,end,dimension,label,launches,unique_count)
            VALUES($kind,$start,$end,$dim,$label,$launches,$unique)
            """, ("$kind", period.Kind), ("$start", Format(period.Start)), ("$end", Format(period.End)));
        var dimension = insert.Parameters.Add("$dim", SqliteType.Text);
        var label = insert.Parameters.Add("$label", SqliteType.Text);
        var launches = insert.Parameters.Add("$launches", SqliteType.Integer);
        var unique = insert.Parameters.Add("$unique", SqliteType.Integer);
        foreach (var bucket in period.Buckets.Prepend(new("all", "all", period.Launches, period.UniqueInstallations)))
        {
            dimension.Value = bucket.Dimension;
            label.Value = bucket.Key;
            launches.Value = bucket.Launches;
            unique.Value = bucket.UniqueInstallations;
            insert.ExecuteNonQuery();
        }
    }

    public DesktopUsageSnapshot ReadReportSnapshot()
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var state = Advance(db, tx);
        var periods = new List<DesktopUsagePeriod>();
        using (var read = Command(db, tx, """
            SELECT kind,start,end,dimension,label,launches,unique_count FROM archive
            ORDER BY kind,start,dimension,label
            """))
        using (var rows = read.ExecuteReader())
        {
            List<DesktopUsageBucket>? buckets = null;
            while (rows.Read())
            {
                var dimension = rows.GetString(3);
                // Each archived period begins with its 'all' row in this ordering.
                if (dimension == "all")
                {
                    buckets = new();
                    periods.Add(new(rows.GetString(0), Parse(rows.GetString(1)), Parse(rows.GetString(2)),
                        rows.GetInt64(5), rows.GetInt64(6), buckets));
                }
                else buckets!.Add(new(dimension, rows.GetString(4), rows.GetInt64(5), rows.GetInt64(6)));
            }
        }
        foreach (var kind in PeriodKinds(state.Today, closing: false))
            periods.Add(Calculate(db, tx, kind, state.Today));
        tx.Commit();

        var days = periods.Where(p => p.Kind == "daily").ToArray();
        IReadOnlyList<DesktopUsageTotal> Totals(string dimension) => days.SelectMany(p => p.Buckets)
            .Where(b => b.Dimension == dimension).GroupBy(b => b.Key)
            .Select(g => new DesktopUsageTotal(g.Key, g.Sum(b => b.Launches))).ToArray();
        return new(state.Started, state.Today, days.Sum(p => p.Launches),
            Totals("platform_token"), Totals("edition"), Totals("version"), periods);
    }

    SqliteConnection Open()
    {
        lock (initializationLock)
        {
            if (!initialized)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // Set private permissions at creation, before SQLite opens a journal or writes the key.
                var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write,
                    Share = FileShare.ReadWrite };
                if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                if (!File.Exists(path))
                {
                    try { using var created = new FileStream(path, fileOptions); }
                    catch (IOException) when (File.Exists(path)) { /* Another process created the database first. */ }
                }
                using var db = Connect();
                using var tx = db.BeginTransaction(deferred: false);
                var now = clock.GetUtcNow();
                using var schema = Command(db, tx, """
                    CREATE TABLE IF NOT EXISTS collection(id INTEGER PRIMARY KEY CHECK(id=1),started_utc TEXT NOT NULL,
                        open_day TEXT NOT NULL,digest_key BLOB NOT NULL);
                    CREATE TABLE IF NOT EXISTS daily_counts(day TEXT NOT NULL,platform TEXT NOT NULL,version TEXT NOT NULL,
                        launches INTEGER NOT NULL,PRIMARY KEY(day,platform,version)) WITHOUT ROWID;
                    CREATE TABLE IF NOT EXISTS recent(day TEXT NOT NULL,digest BLOB NOT NULL,platform TEXT NOT NULL,
                        version TEXT NOT NULL,PRIMARY KEY(day,digest)) WITHOUT ROWID;
                    CREATE TABLE IF NOT EXISTS month_members(digest BLOB PRIMARY KEY,platform TEXT NOT NULL,version TEXT NOT NULL)
                        WITHOUT ROWID;
                    CREATE TABLE IF NOT EXISTS archive(kind TEXT NOT NULL,start TEXT NOT NULL,end TEXT NOT NULL,
                        dimension TEXT NOT NULL,label TEXT NOT NULL,launches INTEGER NOT NULL,unique_count INTEGER NOT NULL,
                        PRIMARY KEY(kind,start,dimension,label)) WITHOUT ROWID;
                    INSERT OR IGNORE INTO collection VALUES(1,$now,$day,$key);
                    """, ("$now", now.ToString("O", CultureInfo.InvariantCulture)),
                    ("$day", Format(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Copenhagen).DateTime))),
                    ("$key", RandomNumberGenerator.GetBytes(32)));
                schema.ExecuteNonQuery();
                tx.Commit();
                initialized = true;
            }
        }
        return Connect();
    }

    SqliteConnection Connect()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            db.Open();
            using var privacy = db.CreateCommand();
            privacy.CommandText = "PRAGMA secure_delete=ON";
            privacy.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql,
        params (string Name, object Value)[] parameters)
    {
        var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }

    static string Format(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    static DateOnly Parse(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
