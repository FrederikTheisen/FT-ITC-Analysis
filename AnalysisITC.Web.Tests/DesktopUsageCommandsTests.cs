using AnalysisITC.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AnalysisITC.Web.Tests;

public sealed class DesktopUsageCommandsTests : IDisposable
{
    readonly string directory = Path.Combine(Path.GetTempPath(), "desktop-usage-report-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AdminAndCliUseTheSameSummaryAndCsvRenderer()
    {
        Directory.CreateDirectory(directory);
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
        var store = new DesktopUsageStore(Path.Combine(directory, "usage.db"), clock);
        store.RecordLaunch(Guid.NewGuid(), "macos-native", "1.5.0");
        store.RecordLaunch(Guid.NewGuid(), "windows-avalonia", "1.5.0");
        var summary = new StringWriter();
        Assert.Equal(0, await DesktopUsageCommands.RunAsync(["summary", "--period", "7d"], store, summary, new StringWriter()));
        var adminServices = CreateAdminServices(store);
        var adminSummary = new StringWriter();
        var summaryInput = new StringReader("3\n5\n1\n\n7\n6\n6\n");
        var summaryTool = InteractiveAdminTool.CreateForTests(adminServices, summaryInput, adminSummary,
            _ => Task.FromResult((true, "active")), _ => Task.FromResult((true, "HTTP 200")));
        Assert.Equal(0, await summaryTool.RunAsync());
        Assert.Contains(summary.ToString(), adminSummary.ToString(), StringComparison.Ordinal);

        var expectedCsv = new StringWriter();
        Assert.Equal(0, await DesktopUsageCommands.RunAsync(["csv", "--from", "2026-03-10", "--to", "2026-03-10"], store, expectedCsv, new StringWriter()));
        var exportPath = Path.Combine(directory, "admin.csv");
        var csvInput = new StringReader($"3\n5\n6\n2026-03-10\n2026-03-10\n{exportPath}\n\n7\n6\n6\n");
        var adminCsvOutput = new StringWriter();
        var csvTool = InteractiveAdminTool.CreateForTests(adminServices, csvInput, adminCsvOutput,
            _ => Task.FromResult((true, "active")), _ => Task.FromResult((true, "HTTP 200")));
        Assert.Equal(0, await csvTool.RunAsync());
        Assert.Equal(expectedCsv.ToString(), File.ReadAllText(exportPath));

        var csv = new StringWriter();
        Assert.Equal(0, await DesktopUsageCommands.RunAsync(["csv", "--from", "2026-03-10", "--to", "2026-03-10"], store, csv, new StringWriter()));
        Assert.Equal(expectedCsv.ToString(), csv.ToString());
        Assert.Contains("platform,macos-native", csv.ToString(), StringComparison.Ordinal);
        Assert.Contains("os,macOS", csv.ToString(), StringComparison.Ordinal);
        Assert.Contains("edition,native", csv.ToString(), StringComparison.Ordinal);
        Assert.Contains("version,1.5.0", csv.ToString(), StringComparison.Ordinal);
    }

    IServiceProvider CreateAdminServices(DesktopUsageStore desktopStore)
    {
        var options = new InterpretationOptions
        {
            OperatorAccess = new InterpretationOperatorOptions
            {
                Enabled = true,
                RegistryPath = Path.Combine(directory, "operators.json"),
                PresetRegistryPath = Path.Combine(directory, "presets.json"),
                DefaultLifetimeDays = 30
            },
            UsageLog = new InterpretationUsageOptions { Enabled = true, DatabasePath = Path.Combine(directory, "interpretation.db") },
            AvailabilityPolicyPath = Path.Combine(directory, "availability.json"),
            AllowedModels = new Dictionary<string, InterpretationModelOptions>(StringComparer.Ordinal)
            {
                ["gpt-5.6-luna"] = new() { ReasoningEfforts = ["low", "medium", "high"] },
                ["gpt-5.6-terra"] = new() { ReasoningEfforts = ["low", "medium", "high"] },
                ["gpt-5.6-sol"] = new() { ReasoningEfforts = ["low", "medium", "high"] },
            }
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Options.Create(options));
        services.AddSingleton<OperatorCodeRegistry>();
        services.AddSingleton<GenerationPresetRegistry>();
        services.AddSingleton<InterpretationUsageStore>();
        services.AddSingleton<InterpretationQuotaService>();
        services.AddSingleton<InterpretationServiceAvailability>();
        services.AddSingleton(desktopStore);
        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<GenerationPresetRegistry>().EnsureFile();
        return provider;
    }

    [Fact]
    public void LongFormCsvIncludesZeroAndPreCollectionDaysAndDoesNotRepeatCalendarBuckets()
    {
        var snapshot = Snapshot();
        var csv = DesktopUsageCommands.RenderCsv(snapshot, new DateOnly(2026, 3, 3), new DateOnly(2026, 3, 6));
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("period_start,period_end,period_type,grouping,group_value,launches,unique_installations,status", lines[0]);

        string[] Rows(string kind) => lines.Skip(1).Where(x => x.Split(',')[2] == kind && x.Split(',')[3] == "overall").ToArray();
        Assert.Equal(4, Rows("daily").Length);
        Assert.Equal(4, Rows("7d").Length);
        Assert.Equal(4, Rows("30d").Length);
        Assert.Single(Rows("week"));
        Assert.Single(Rows("month"));
        Assert.Contains(",daily,overall,all,,,pre_collection", lines[1], StringComparison.Ordinal);
        Assert.Contains(",daily,overall,all,0,0,partial", string.Join('\n', lines), StringComparison.Ordinal);
        Assert.Contains("2026-03-02,2026-03-09,week,overall,all,5,2,partial", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CsvRejectsFutureDatesAndOutputNeverOverwrites()
    {
        var snapshot = Snapshot();
        Assert.Throws<ArgumentException>(() => DesktopUsageCommands.RenderCsv(snapshot, snapshot.AsOfDate, snapshot.AsOfDate.AddDays(1)));

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "existing.csv");
        File.WriteAllText(path, "keep");
        var store = new DesktopUsageStore(Path.Combine(directory, "usage.db"), new FixedTimeProvider(snapshot.AsOfDate.ToDateTime(TimeOnly.MinValue)));
        var dateText = snapshot.AsOfDate.ToString("yyyy-MM-dd");
        var code = await DesktopUsageCommands.RunAsync(["csv", "--from", dateText, "--to", dateText, "--output", path], store, new StringWriter(), new StringWriter());
        Assert.Equal(2, code);
        Assert.Equal("keep", File.ReadAllText(path));
    }

    static DesktopUsageSnapshot Snapshot()
    {
        var start = new DateOnly(2026, 3, 3);
        var today = new DateOnly(2026, 3, 6);
        var periods = new List<DesktopUsagePeriod>();
        for (var date = start; date <= today; date = date.AddDays(1))
        {
            var launch = date == new DateOnly(2026, 3, 5) ? 5 : 0;
            var unique = launch == 0 ? 0 : 2;
            periods.Add(new("daily", date, date.AddDays(1), launch, unique, launch == 0 ? [] : Buckets(launch, unique)));
            periods.Add(new("7d", date.AddDays(-6), date.AddDays(1), launch, unique, launch == 0 ? [] : Buckets(launch, unique)));
            periods.Add(new("30d", date.AddDays(-29), date.AddDays(1), launch, unique, launch == 0 ? [] : Buckets(launch, unique)));
        }
        periods.Add(new("week", new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 9), 5, 2, Buckets(5, 2)));
        periods.Add(new("month", new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1), 5, 2, Buckets(5, 2)));
        return new(new DateTimeOffset(2026, 3, 5, 12, 0, 0, TimeSpan.FromHours(1)), today, 5,
            [new("macos-native", 5)], [new("native", 5)], [new("1.5.0", 5)], periods);
    }

    static IReadOnlyList<DesktopUsageBucket> Buckets(long launches, long unique) =>
    [
        new("os", "macOS", launches, unique), new("edition", "native", launches, unique),
        new("platform_token", "macos-native", launches, unique), new("version", "1.5.0", launches, unique)
    ];

    sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
