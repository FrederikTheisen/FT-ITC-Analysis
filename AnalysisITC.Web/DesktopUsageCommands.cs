using System.Globalization;
using System.Text;

namespace AnalysisITC.Web;

/// <summary>Shared text and CSV reports for desktop launch usage.</summary>
public static class DesktopUsageCommands
{
    static readonly TimeZoneInfo Copenhagen = DesktopUsageStore.Copenhagen;

    public static async Task<int> RunAsync(string[] args, DesktopUsageStore store, TextWriter output, TextWriter error)
    {
        if (args.Length == 0 || args[0] is not ("summary" or "csv"))
        {
            await error.WriteLineAsync("Usage: desktop-usage summary [--period 7d|30d|week|month|all] [--date YYYY-MM-DD] | csv --from YYYY-MM-DD --to YYYY-MM-DD [--series daily,7d,30d,week,month] [--output PATH]");
            return 2;
        }

        try
        {
            var snapshot = store.ReadReportSnapshot();
            if (args[0] == "summary")
            {
                var options = ParseOptions(args.Skip(1), "period", "date");
                var period = options.GetValueOrDefault("period", "all");
                var today = snapshot.AsOfDate;
                var date = options.TryGetValue("date", out var dateText) ? ParseDate(dateText) : today;
                await output.WriteAsync(RenderSummary(snapshot, period, date, today));
                return 0;
            }

            var csvOptions = ParseOptions(args.Skip(1), "from", "to", "series", "output");
            if (!csvOptions.TryGetValue("from", out var fromText) || !csvOptions.TryGetValue("to", out var toText))
                throw new ArgumentException("CSV requires --from and --to dates.");
            var csv = RenderCsv(snapshot, ParseDate(fromText), ParseDate(toText), csvOptions.GetValueOrDefault("series"));
            if (csvOptions.TryGetValue("output", out var path))
            {
                if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("--output must be an absolute path.");
                await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                    await writer.WriteAsync(csv);
                await output.WriteLineAsync($"Wrote {path}");
            }
            else await output.WriteAsync(csv);
            return 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            await error.WriteLineAsync("Desktop usage storage is unavailable. Check the database path and permissions.");
            return 1;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or IOException or InvalidOperationException)
        {
            await error.WriteLineAsync(ex.Message);
            return 2;
        }
    }

    public static string RenderSummary(DesktopUsageSnapshot snapshot, string period, DateOnly selectedDate, DateOnly today)
    {
        if (period != "all" && selectedDate > today) throw new ArgumentException($"Date cannot be after {today:yyyy-MM-dd} (Europe/Copenhagen).");
        var (start, end) = period == "all" ? (DateOnly.MinValue, DateOnly.MaxValue) : DesktopUsageStore.PeriodBounds(period, selectedDate);
        var periodData = period == "all" ? null : snapshot.Periods.FirstOrDefault(x => x.Kind == period && x.Start == start && x.End == end);
        var total = period == "all" ? snapshot.AllTimeLaunches : periodData?.Launches ?? 0;
        var label = period switch
        {
            "7d" => "Last 7 days", "30d" => "Last 30 days", "week" => $"Week of {start:yyyy-MM-dd}",
            "month" => $"Month of {start:yyyy-MM}", "all" => "All time",
            _ => throw new ArgumentException("Period must be 7d, 30d, week, month or all.")
        };

        var sb = new StringBuilder();
        sb.AppendLine($"Desktop usage — {label}");
        sb.AppendLine($"Collection began: {TimeZoneInfo.ConvertTime(snapshot.CollectionStartedUtc, Copenhagen):yyyy-MM-dd HH:mm zzz}");
        sb.AppendLine($"Coverage through: {snapshot.AsOfDate:yyyy-MM-dd} (Europe/Copenhagen)");
        if (period != "all")
        {
            sb.AppendLine($"Period: {start:yyyy-MM-dd} through {end.AddDays(-1):yyyy-MM-dd}");
            var coverage = Coverage(snapshot, start, end, periodData);
            sb.AppendLine($"Period coverage: {coverage}");
            if (coverage == "pre_collection") return sb.ToString();
        }
        sb.AppendLine($"Launches: {total.ToString("N0", CultureInfo.InvariantCulture)}");
        if (periodData is not null) sb.AppendLine($"Unique installations: {periodData.UniqueInstallations.ToString("N0", CultureInfo.InvariantCulture)}");
        if (period == "all")
        {
            AppendTotals(sb, "Desktop platform", snapshot.PlatformTotals.ToDictionary(x => x.Key, x => x.Launches));
            AppendTotals(sb, "Operating system", MapTotals(snapshot.PlatformTotals, DesktopUsageStore.OperatingSystemName));
            AppendTotals(sb, "Desktop platform", snapshot.PlatformTotals.ToDictionary(x => x.Key, x => x.Launches));
            AppendTotals(sb, "Desktop edition", snapshot.EditionTotals.ToDictionary(x => x.Key, x => x.Launches));
            AppendTotals(sb, "Application version", snapshot.VersionTotals.ToDictionary(x => x.Key, x => x.Launches));
        }
        else if (periodData is not null)
        {
            AppendBuckets(sb, "Operating system", periodData.Buckets.Where(x => x.Dimension == "os"));
            AppendBuckets(sb, "Desktop edition", periodData.Buckets.Where(x => x.Dimension == "edition"));
            AppendBuckets(sb, "Application version", periodData.Buckets.Where(x => x.Dimension == "version"));
            AppendBuckets(sb, "Desktop platform", periodData.Buckets.Where(x => x.Dimension == "platform_token"));
        }
        return sb.ToString();
    }

    public static string RenderCsv(DesktopUsageSnapshot snapshot, DateOnly from, DateOnly to, string? series = null)
    {
        if (to < from) throw new ArgumentException("The end date must be on or after the start date.");
        if (to > snapshot.AsOfDate) throw new ArgumentException($"End date cannot be after {snapshot.AsOfDate:yyyy-MM-dd} (Europe/Copenhagen).");
        string[] allSeries = ["daily", "7d", "30d", "week", "month"];
        var selectedSeries = series is null ? allSeries : series.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (selectedSeries.Length == 0 || selectedSeries.Any(x => !allSeries.Contains(x, StringComparer.Ordinal)))
            throw new ArgumentException("Series must be daily, 7d, 30d, week or month.");
        var sb = new StringBuilder("period_start,period_end,period_type,grouping,group_value,launches,unique_installations,status\r\n");
        var categories = Categories(snapshot);
        var periods = snapshot.Periods.ToDictionary(p => (p.Kind, p.Start, p.End));
        var emitted = new HashSet<(string Kind, DateOnly Start, DateOnly End)>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            foreach (var kind in selectedSeries)
            {
                var (start, end) = DesktopUsageStore.PeriodBounds(kind, date);
                if (!emitted.Add((kind, start, end))) continue;
                var period = periods.GetValueOrDefault((kind, start, end));
                var status = Coverage(snapshot, start, end, period);
                var values = new List<(string Group, string Value, long Launches, long Unique)> { ("overall", "all", period?.Launches ?? 0, period?.UniqueInstallations ?? 0) };
                if (period is not null)
                    values.AddRange(period.Buckets.Select(x => (x.Dimension == "platform_token" ? "platform" : x.Dimension, x.Key, x.Launches, x.UniqueInstallations)));
                foreach (var category in categories)
                    if (!values.Any(v => v.Group == category.Group && v.Value == category.Value))
                        values.Add((category.Group, category.Value, 0, 0));
                foreach (var value in values)
                    sb.Append(start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
                        .Append(end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',').Append(kind).Append(',')
                        .Append(value.Group).Append(',').Append(Csv(value.Value)).Append(',')
                        .Append(status == "pre_collection" ? "" : value.Launches.ToString(CultureInfo.InvariantCulture)).Append(',')
                        .Append(status == "pre_collection" ? "" : value.Unique.ToString(CultureInfo.InvariantCulture)).Append(',')
                        .Append(status).Append("\r\n");
            }
        }
        return sb.ToString();
    }

    static string Coverage(DesktopUsageSnapshot snapshot, DateOnly start, DateOnly end, DesktopUsagePeriod? period)
    {
        var collectionStart = TimeZoneInfo.ConvertTime(snapshot.CollectionStartedUtc, Copenhagen);
        var firstDate = DateOnly.FromDateTime(collectionStart.DateTime);
        if (end <= firstDate) return "pre_collection";
        if (end > snapshot.AsOfDate || start < firstDate ||
            (start == firstDate && collectionStart.TimeOfDay != TimeSpan.Zero))
            return "partial";
        return period?.Launches > 0 ? "observed" : "no_launches";
    }

    static IReadOnlyList<(string Group, string Value)> Categories(DesktopUsageSnapshot snapshot) =>
        snapshot.PlatformTotals.Select(x => ("platform", x.Key))
            .Concat(snapshot.PlatformTotals.Select(x => ("os", DesktopUsageStore.OperatingSystemName(x.Key))).Distinct())
            .Concat(snapshot.EditionTotals.Select(x => ("edition", x.Key)))
            .Concat(snapshot.VersionTotals.Select(x => ("version", x.Key)))
            .Distinct().ToArray();

    static string Csv(string value) => value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n')
        ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;

    static Dictionary<string, long> MapTotals(IEnumerable<DesktopUsageTotal> totals, Func<string, string> key) => totals
        .GroupBy(x => key(x.Key), StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Sum(y => y.Launches), StringComparer.Ordinal);

    static void AppendBuckets(StringBuilder sb, string heading, IEnumerable<DesktopUsageBucket> buckets)
    {
        sb.AppendLine(heading + ":");
        var rows = buckets.OrderByDescending(x => x.Launches).ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();
        if (rows.Length == 0) sb.AppendLine("  (none)");
        foreach (var row in rows)
        {
            var launchLabel = row.Launches == 1 ? "launch" : "launches";
            var installationLabel = row.UniqueInstallations == 1 ? "installation" : "installations";
            sb.AppendLine(FormattableString.Invariant($"  {row.Key}: {row.Launches:N0} {launchLabel} · {row.UniqueInstallations:N0} {installationLabel}"));
        }
    }

    static void AppendTotals(StringBuilder sb, string heading, IReadOnlyDictionary<string, long> totals)
    {
        sb.AppendLine(heading + ":");
        if (totals.Count == 0) { sb.AppendLine("  (none)"); return; }
        foreach (var item in totals.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal))
            sb.Append("  ").Append(item.Key).Append(": ").AppendLine(item.Value.ToString("N0", CultureInfo.InvariantCulture));
    }

    static DateOnly ParseDate(string value) => DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    static Dictionary<string, string> ParseOptions(IEnumerable<string> args, params string[] supported)
    {
        var values = args.ToArray(); var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < values.Length; i++)
        {
            if (!values[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= values.Length)
                throw new ArgumentException($"Invalid option: {values[i]}");
            var key = values[i][2..];
            if (!supported.Contains(key, StringComparer.Ordinal) || !result.TryAdd(key, values[++i]))
                throw new ArgumentException($"Unknown or repeated option: --{key}");
        }
        return result;
    }
}
