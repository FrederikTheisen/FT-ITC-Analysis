# Desktop usage collection

Release builds, including local builds, report one launch when the online-check preference is enabled.
Debug builds skip reporting. The payload contains the installation UUID, platform and FT-ITC version.
Each profile of each desktop edition has its own UUID. Offline launches do not contribute to the count.

## Enable collection on MIST

1. Deploy the Web service and admin commands. Set `DesktopUsage__DatabasePath` to a persistent
   SQLite file accessible to both processes. The default is `/var/lib/ftitc-web/desktop-usage.db`.
   Use the service account and a private parent directory for collection and administration.
2. Install the updated Caddy snippet, then the website Worker. Verify the public route
   `POST https://ft-itc.org/api/usage/launch` and review the effective Cloudflare logging,
   Caddy logging, and request tracing for this path. The Worker omits visitor headers and cookies.
   Caddy skips access logs for this route and strips address headers before forwarding to MIST.
3. Set `DesktopUsage__Enabled=true` for the Web service and admin commands. The server default
   is disabled. Restart the service, then verify the CLI can read the same database. The hosted
   finalizer runs on startup and every 15 minutes. Incoming launches and admin queries also close
   any outstanding periods. Verify the first completed day appears in an export.
4. Distribute desktop builds after the server and forwarding route are ready.

## Retention and privacy

MIST converts the UUID to a keyed digest on receipt. The database holds the secret and up to
30 Copenhagen calendar days of daily installation records. For the open calendar month, it
also retains each installation’s latest platform and version until the month closes. Finalization
discards expired installation records after saving the aggregates. Protect database backups and
set their expiry separately because they can contain earlier installation records and the key.

Daily totals and completed daily, rolling, weekly and monthly reports remain available for
historical queries. Launches go to the platform and version reported at that launch.
Each unique installation counts once in a period, under its latest reported platform and version
in that period. All-time reporting counts launches. A shared workstation and multiple installations
per person both affect the relationship between installation counts and the number of people.

## Reports

The interactive `ftitc-admintool` includes desktop usage under **Logs**. The
same report renderer is used by the command line:

```text
cd /opt/ftitc-web
dotnet AnalysisITC.Web.dll desktop-usage summary [--period 7d|30d|week|month|all] [--date YYYY-MM-DD]
dotnet AnalysisITC.Web.dll desktop-usage csv --from YYYY-MM-DD --to YYYY-MM-DD [--series daily,7d,30d,week,month] [--output PATH]
```

Summary periods include the most recent 7 and 30 calendar days, an archived
week or month selected by its Copenhagen date, and lifetime totals. The CSV
report uses long-form, plot-ready rows for daily, rolling seven-day and 30-day,
calendar-week and calendar-month periods, split by overall, operating system,
desktop edition, platform token and version. `period_end` is exclusive, and
the `--to` command-line date is inclusive. A week or month appears once in a
date-range export even if the range contains several days in it. The report
includes zero-launch periods and marks dates before collection as
`pre_collection` with blank counts. Current and collection-boundary periods
are marked `partial`. Future dates are rejected. Without `--output`, CSV is
written to standard output. Output paths must be new files; existing files are
not overwritten. Report dates use Europe/Copenhagen.
