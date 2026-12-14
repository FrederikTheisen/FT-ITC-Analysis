using System.Text;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AnalysisITC.Web.Tests;

public sealed class DesktopUsageStoreTests : IDisposable
{
    readonly string directory = Path.Combine(Path.GetTempPath(), "desktop-usage-" + Guid.NewGuid().ToString("N"));
    readonly ManualClock clock = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    string Database => Path.Combine(directory, "desktop.db");

    [Fact]
    public async Task ConcurrentRepeatedLaunchesAreCountedExactlyAndDoNotPersistRawIdentifier()
    {
        var id = Guid.NewGuid();
        var stores = Enumerable.Range(0, 8).Select(_ => new DesktopUsageStore(Database, clock)).ToArray();
        await Task.WhenAll(Enumerable.Range(0, 64).Select(i => Task.Run(() =>
            stores[i % stores.Length].RecordLaunch(id, i % 2 == 0 ? "macos-native" : "macos-avalonia", $"1.{i % 3}"))));

        var snapshot = stores[0].ReadReportSnapshot();
        Assert.Equal(64, snapshot.AllTimeLaunches);
        var daily = Daily(snapshot, new DateOnly(2026, 12, 12));
        Assert.Equal(64, daily.Launches);
        Assert.Equal(1, daily.UniqueInstallations);
        Assert.Equal(64, snapshot.PlatformTotals.Sum(x => x.Launches));
        Assert.Equal(64, snapshot.EditionTotals.Sum(x => x.Launches));
        Assert.Equal(64, snapshot.VersionTotals.Sum(x => x.Launches));
        AssertDatabaseDoesNotContainRawIdentifier(id);

        var restarted = new DesktopUsageStore(Database, clock).ReadReportSnapshot();
        Assert.Equal(64, restarted.AllTimeLaunches);
        Assert.Equal(1, Daily(restarted, new DateOnly(2026, 12, 12)).UniqueInstallations);
    }

    [Fact]
    public void FinalizationIsIdempotentAndArchivesObservedAndZeroLaunchDays()
    {
        var store = new DesktopUsageStore(Database, clock);
        store.RecordLaunch(Guid.NewGuid(), "windows-avalonia", "1.0");
        clock.Set(new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero));
        store.FinalizePeriods();
        store.FinalizePeriods();

        var snapshot = store.ReadReportSnapshot();
        Assert.Equal(1, snapshot.AllTimeLaunches);
        Assert.Equal(1, Daily(snapshot, new DateOnly(2026, 12, 12)).Launches);
        Assert.Equal(0, Daily(snapshot, new DateOnly(2026, 12, 13)).Launches);
        Assert.Equal(0, Daily(snapshot, new DateOnly(2026, 12, 14)).Launches);
        Assert.Equal(0, Daily(snapshot, new DateOnly(2026, 12, 15)).Launches);
        Assert.Equal(0, Daily(snapshot, new DateOnly(2026, 12, 13)).UniqueInstallations);
        Assert.Contains(snapshot.Periods, x => x.Kind == "week" && x.Start == new DateOnly(2026, 12, 7)
            && x.End == new DateOnly(2026, 12, 14));
    }

    [Fact]
    public void LaunchDatesAndClosedPeriodsFollowCopenhagenAcrossDst()
    {
        // 22:30 UTC is already the next calendar date in Copenhagen in winter.
        clock.Set(new DateTimeOffset(2026, 12, 11, 23, 30, 0, TimeSpan.Zero));
        var store = new DesktopUsageStore(Database, clock);
        store.RecordLaunch(Guid.NewGuid(), "linux-avalonia", "x");
        Assert.Equal(1, Daily(store.ReadReportSnapshot(), new DateOnly(2026, 12, 12)).Launches);

        // Copenhagen moves from UTC+1 to UTC+2 on 2027-03-28; both instants map
        // to the same local date while crossing the skipped local hour.
        clock.Set(new DateTimeOffset(2027, 3, 28, 0, 30, 0, TimeSpan.Zero));
        store.RecordLaunch(Guid.NewGuid(), "linux-avalonia", "x");
        clock.Set(new DateTimeOffset(2027, 3, 28, 1, 30, 0, TimeSpan.Zero));
        store.RecordLaunch(Guid.NewGuid(), "linux-avalonia", "x");
        Assert.Equal(2, Daily(store.ReadReportSnapshot(), new DateOnly(2027, 3, 28)).Launches);
    }

    [Fact]
    public void RetentionRemovesOldIdentityDetailButKeepsDailyAndPeriodAggregates()
    {
        var id = Guid.NewGuid();
        var store = new DesktopUsageStore(Database, clock);
        store.RecordLaunch(id, "macos-native", "1.0");
        clock.Set(new DateTimeOffset(2027, 1, 20, 12, 0, 0, TimeSpan.Zero));
        store.FinalizePeriods();
        var snapshot = store.ReadReportSnapshot();
        Assert.Equal(1, snapshot.AllTimeLaunches);
        Assert.Equal(1, Daily(snapshot, new DateOnly(2026, 12, 12)).Launches);
        AssertDatabaseDoesNotContainRawIdentifier(id);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Mode = SqliteOpenMode.ReadOnly }.ToString());
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT COUNT(*) FROM recent";
        Assert.Equal(0L, Convert.ToInt64(query.ExecuteScalar()));
        Assert.Contains(snapshot.Periods, x => x.Kind == "month" && x.Start == new DateOnly(2026, 12, 1));
    }

    [Fact]
    public void LatestRepeatedLaunchVersionAndPlatformAreUsedForDailyAttribution()
    {
        var id = Guid.NewGuid();
        var store = new DesktopUsageStore(Database, clock);
        store.RecordLaunch(id, "macos-native", "1.0");
        clock.Set(clock.GetUtcNow().AddMinutes(1));
        store.RecordLaunch(id, "macos-avalonia", "1.2");
        var snapshot = store.ReadReportSnapshot();
        var day = Daily(snapshot, new DateOnly(2026, 12, 12));
        Assert.Equal(2, day.Launches);
        Assert.Contains(day.Buckets, x => x.Dimension == "platform_token" && x.Key == "macos-avalonia"
            && x.UniqueInstallations == 1);
    }

    [Theory]
    [InlineData(2027,28)]
    [InlineData(2028,29)]
    public void MonthAttributionSurvivesFirstAndLastDayAndUsesLatestClientVersion(int year,int lastDay)
    {
        clock.Set(new DateTimeOffset(year, 2, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new DesktopUsageStore(Database, clock);
        var id = Guid.NewGuid();
        store.RecordLaunch(id, "macos-native", "1.0");
        clock.Set(new DateTimeOffset(year, 2, lastDay, 10, 0, 0, TimeSpan.Zero));
        store.RecordLaunch(id, "macos-avalonia", "2.0");
        clock.Set(new DateTimeOffset(year, 3, 1, 10, 0, 0, TimeSpan.Zero));
        store.FinalizePeriods();

        var month = Assert.Single(store.ReadReportSnapshot().Periods,
            x => x.Kind == "month" && x.Start == new DateOnly(year, 2, 1));
        Assert.Equal(new DateOnly(year, 3, 1), month.End);
        Assert.Equal(2, month.Launches);
        Assert.Equal(1, month.UniqueInstallations);
        Assert.Contains(month.Buckets, x => x.Dimension == "platform_token" && x.Key == "macos-avalonia"
            && x.UniqueInstallations == 1);
        Assert.Contains(month.Buckets, x => x.Dimension == "version" && x.Key == "2.0"
            && x.UniqueInstallations == 1);
    }

    [Fact]
    public void ThirtyOneDayMonthKeepsMonthAndRollingSummariesAfterDailyIdentitiesExpire()
    {
        var store = new DesktopUsageStore(Database, clock);
        var returningId = Guid.NewGuid();
        var januaryOnlyId = Guid.NewGuid();

        clock.Set(new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero));
        store.RecordLaunch(returningId, "macos-native", "1.0");
        store.RecordLaunch(januaryOnlyId, "macos-native", "1.0");

        clock.Set(new DateTimeOffset(2027, 1, 31, 10, 0, 0, TimeSpan.Zero));
        store.RecordLaunch(returningId, "macos-avalonia", "2.0");

        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database }.ToString()))
        {
            db.Open();
            using var query = db.CreateCommand();
            query.CommandText = "SELECT COUNT(*) FROM recent WHERE day='2027-01-01'";
            Assert.Equal(0L, Convert.ToInt64(query.ExecuteScalar()));
            query.CommandText = "SELECT COUNT(*) FROM month_members";
            Assert.Equal(2L, Convert.ToInt64(query.ExecuteScalar()));
        }

        clock.Set(new DateTimeOffset(2027, 2, 1, 10, 0, 0, TimeSpan.Zero));
        store.FinalizePeriods();
        clock.Set(new DateTimeOffset(2027, 3, 5, 10, 0, 0, TimeSpan.Zero));
        store.FinalizePeriods();

        var snapshot = store.ReadReportSnapshot();
        var january = Assert.Single(snapshot.Periods,
            x => x.Kind == "month" && x.Start == new DateOnly(2027, 1, 1));
        Assert.Equal(new DateOnly(2027, 2, 1), january.End);
        Assert.Equal(3, january.Launches);
        Assert.Equal(2, january.UniqueInstallations);
        Assert.Contains(january.Buckets, x => x.Dimension == "version" && x.Key == "2.0"
            && x.Launches == 1 && x.UniqueInstallations == 1);
        Assert.Contains(january.Buckets, x => x.Dimension == "version" && x.Key == "1.0"
            && x.Launches == 2 && x.UniqueInstallations == 1);

        var rolling7 = Assert.Single(snapshot.Periods,
            x => x.Kind == "7d" && x.Start == new DateOnly(2027, 1, 25));
        Assert.Equal(new DateOnly(2027, 2, 1), rolling7.End);
        Assert.Equal(1, rolling7.Launches);
        Assert.Equal(1, rolling7.UniqueInstallations);
        var rolling30 = Assert.Single(snapshot.Periods,
            x => x.Kind == "30d" && x.Start == new DateOnly(2027, 1, 2));
        Assert.Equal(new DateOnly(2027, 2, 1), rolling30.End);
        Assert.Equal(1, rolling30.Launches);
        Assert.Equal(1, rolling30.UniqueInstallations);

        using var archiveDb = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = Database, Mode = SqliteOpenMode.ReadOnly }.ToString());
        archiveDb.Open();
        using var count = archiveDb.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM month_members";
        Assert.Equal(0L, Convert.ToInt64(count.ExecuteScalar()));
        count.CommandText = "SELECT COUNT(*) FROM recent WHERE day='2027-01-01'";
        Assert.Equal(0L, Convert.ToInt64(count.ExecuteScalar()));
    }

    static DesktopUsagePeriod Daily(DesktopUsageSnapshot snapshot, DateOnly date) =>
        Assert.Single(snapshot.Periods, x => x.Kind == "daily" && x.Start == date);

    void AssertDatabaseDoesNotContainRawIdentifier(Guid id)
    {
        foreach (var file in Directory.GetFiles(directory, "desktop.db*"))
        {
            var bytes = File.ReadAllBytes(file);
            var contents = Encoding.UTF8.GetString(bytes);
            Assert.DoesNotContain(id.ToString("D"), contents, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(id.ToString("N"), contents, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(-1, bytes.AsSpan().IndexOf(id.ToByteArray()));
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(directory, true); }
        catch { }
    }

    sealed class ManualClock(DateTimeOffset now):TimeProvider
    {
        DateTimeOffset value = now;
        public override DateTimeOffset GetUtcNow() => value;
        public void Set(DateTimeOffset next) => value = next;
    }
}
