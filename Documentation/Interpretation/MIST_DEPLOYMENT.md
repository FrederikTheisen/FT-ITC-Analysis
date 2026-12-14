# MIST deployment notes

Deploy the Web project and its dependencies using the existing MIST procedure.
Stage the new service beside the current service, preserving the protected
credential environment, retrieval configuration, and hosted viewer files.
Keep a complete rollback copy of the prior deployment until production health
and a synthetic request have passed. The A01 accounting change also migrates the
usage database; deployment must follow the accounting migration procedure below.

Before activation, run the Web tests and verify that a synthetic package using
the 6.0 envelope returns a response with the evidence schema, guidance
revision, instruction fingerprints, retrieval provenance, and effective-input
fingerprint. Use invented evidence only; never upload real experimental data
for deployment testing. Verify health and the interpretation status endpoint
after activation. Confirm that malformed JSON, missing envelope fields,
unsupported evidence schemas, invalid task types, and oversized bodies are
rejected before a model call. Exercise both the normal interpretation and
summary task with invented evidence; summary must not invoke retrieval and its
usage must be recorded against the caller's shared allowance.

The service keeps its existing model, retrieval, pricing, quota exemptions, and
context-size fallback choices. Each fallback now requires durable, resolved
accounting for the previous attempt. The configured provider timeout covers the whole generation,
including response-body reads and fallback attempts. Before activation, verify
with a controlled provider that a client disconnect propagates through the
deployment's reverse proxy and cancels the provider request without starting a
fallback. In-process cancellation tests do not verify that proxy behavior.
Do not add a formatting registry or
negotiation layer. Scientific instruction resources are retained by revision
in server source. Their fingerprints identify the exact text used but cannot
reconstruct it. A rollback must preserve accounting written after migration;
restoring an old database or an executable that overwrites charges is not a safe
rollback. Keep generation paused until the chosen executable can read and preserve
the complete current ledger, then repeat health checks.

For desktop launch counts, collection settings, and graph exports, see the [desktop usage guide](DESKTOP_USAGE.md).

## Deployment record — 2026-11-04

MIST Web and the standalone status-email runtime were updated to version 1.5.1
from committed source `054332ae5a58a106b5e438f1a36d3d623b224cdb`. The isolated
Release Web suite passed 719 tests. The old/candidate ledger rehearsal retained
all 280 historical execution balances, admitted two invented old-writer records
on copies, and verified their classification and counting with the candidate.
Both deployed runtime hashes match the rehearsed candidate. Existing server
configuration, provider credentials, presets and persistent stores were retained.

The guarded activation completed. Its state, consistent backups, compatibility
report and protected report previews are under
`/var/lib/ftitc-deploy/20261104-104425-v1.5.1/`; runtime rollback directories are
`/opt/ftitc-web-backup-20261104-104425-v1.5.1` and
`/opt/ftitc-status-email-backup-20261104-104425-v1.5.1`. The release-specific runner
requires local registry/storage/viewer readiness and records external provider
alerts separately, rather than rolling back monitoring because a provider probe
fails. A provider alert still makes the status email need attention.

Viewer HTML, token issuance, registration status and interpretation status returned
HTTP 200 from the VPN client. Public access to internal health remained HTTP 404.
An invented OpenAI Instant interpretation and a Mistral Summary each returned a
valid 7.0 response through the VPN-facing API. The interpretation returned a
retrieved source; the Summary returned none. Temporary, quota-limited test accounts
were revoked after the checks; their accounting evidence is retained.

The live report correctly returns `ATTENTION`: all three Cloudflare-to-MIST
reachability checks fail while VPN access works, and OpenAI's separate model-list
access check returns HTTP 403 even though its interpretation generation succeeds.
Mistral's model-list check passes. These are distinct observations; successful
generation over VPN does not establish public Internet accessibility. The existing
morning daily diagnostic state was preserved and is explicitly historical, without
website-route evidence. No extra daily diagnostic was submitted.

The supplied OpenAI credit baseline is installed as protected operational
configuration, and installer download-history collection has its first snapshot.
The daily status-email timer is active at 08:00 Europe/Copenhagen with the updated
four-minute service timeout. Report/HTML preview generation was exercised; no
manual status email was sent during this rollout.

The same day's viewer-monitor correction was deployed to both runtimes from
the same source baseline plus the focused loopback-probe change. All 726 Web
tests passed, including reproduction with production secure cookies. The guarded
rehearsal and deployment preserved all 283 execution balances then present.
State and rollback evidence are under
`/var/lib/ftitc-deploy/20261104-124749-viewer-check/`, with corresponding
`/opt/ftitc-web-backup-20261104-124749-viewer-check` and
`/opt/ftitc-status-email-backup-20261104-124749-viewer-check` directories.
The refreshed non-billable report confirms local viewer token issuance returns
HTTP 200. The daily timer was restored; no email or additional generation was sent.
The OpenAI model-list rejection was separately diagnosed as missing
`api.model.read` permission; the successful interpretation test does not require
that model-list permission. Provider permissions were not changed.

The credit-summary wording was subsequently shortened to estimated remaining
credits and the last supplied balance/time. The 31 credit and email-layout tests
passed, and both runtimes were updated under
`/var/lib/ftitc-deploy/20261104-125258-credit-summary/`. The rehearsal and rollout
preserved all 283 execution balances. The refreshed preview confirms two normal
credit rows; low-balance and accounting warnings remain conditional. The daily
timer is active, and no email or generation was sent for this wording update.

## Accounting migration and availability

### Scoped release activation and recovery

`scripts/publish-web-app.sh [source-directory]` accepts an isolated source tree;
omitting the argument retains the usual project path. Use a HEAD-based worktree
containing only the approved changes. List committed differences from the live
release before activation, as HEAD can include previously undeployed changes.
Do not copy unrelated working-tree changes into the candidate.

Set `FTITC_STAGE_ONLY=1` to test, publish and upload without activation. Preserve
the active application configuration in the candidate. Prepare the status-email
companion with the same runtime binaries while retaining its own configuration.
Keep the activation scripts outside the directories they rename.

The host-side `prepare-web-release.py prepare STATE --specification SPEC` saves
the previous availability policy and accounting maintenance state before pausing.
The protected specification names absolute active, candidate, backup and failed
directories for both Web and status-email, the availability and ledger paths,
a new data-backup directory, a compatibility-report path, and `backup_files`.
Include the accounting and registration databases, public and both operator
registries, generation presets, availability policies, tombstones, Data Protection
keys and current executable/configuration directories. Run `backup STATE` after
checking the recorded paths; it pauses admission, requires drained executions,
stops the service, uses SQLite backup semantics, copies the remaining stores, and
restarts the old service paused. A backup is evidence only: recovery never restores
it over a newer production ledger.

Rehearse on copies in a protected directory with a `.ftitc-rehearsal` marker.
`scripts/DeploymentProbe` loads the chosen published executable in a separate
process and redirects every store into that directory. Run its `initialize` mode
with the candidate, `admit` with the previous executable, then `verify` with the
candidate. The probe admits two invented public requests without calling a provider;
one has a final summary and one does not. The copied public registry must contain
the probe's installation ID. Verification requires both requests to be classified
as public, eligible, and counted after candidate migration runs again. Review the
preflight report for ambiguous classifications and lifetime-unresolved public
installations. Such unresolved liabilities remain local to their installations
across month boundaries.

Only a successful rehearsal authorizes a compatibility report with
`round_trip_passed=true`, `candidate_sha256`, `previous_sha256`, and
`recovery_sha256`, plus `candidate_files` and `recovery_files` dependency hashes.
If the previous executable fails, prepare and rehearse a compatible recovery
build; configure its `recovery` and `incompatible` directories in the saved state.
Without a compatible recovery executable, activation remains blocked.

Run `prepare-web-release.py companion STATE` to stage the status-email runtime.
Set `FTITC_ACTIVATE_ONLY=1`, the same `FTITC_RELEASE_ID`, and
`FTITC_DEPLOYMENT_STATE` to the protected state path when activating through
the publish script. This preserves the rehearsed binaries and host settings
without publishing or uploading again. Alternatively, launch the host runner directly in a transient systemd
unit. Activation must run with `Restart=on-abnormal` independently of SSH:

```bash
sudo systemd-run --unit=ftitc-web-activate-RELEASE --no-block \
  --property=Type=exec --property=Restart=on-abnormal --property=RestartSec=5 \
  --property=TimeoutStartSec=infinity \
  /usr/bin/python3 /usr/local/sbin/ftitc-activate-web-release activate STATE
```

The runner records each phase before and after execution. Stop, rename, start,
health and companion-update failures share the same recovery path. A rerun after
an interrupted activation enters recovery. Manual recovery uses
`python3 /usr/local/sbin/ftitc-activate-web-release recover STATE` and is idempotent.
Recovery retains the complete ledger, checks executable compatibility and service
health, then restores the previous availability and maintenance states. A failed
recovery retains the generation pause and records its precise failing phase.

Provision the public registry's persistent sibling `.lock` file with owner/group
permissions allowing both `ftitc-web` and the administrative CLI to acquire it.
Do not remove or replace that lock file. Test permissions on temporary paths using
both identities before activation. Confirm internal structured health, public
status, public exclusion of `/api/internal/health`, and accounted interpretation
and Summary requests after activation; send the requested daily-status email
through its actual standalone service configuration.

Accounting is a generation prerequisite for every preset and task. Keep
`Interpretation:UsageLog:Enabled` enabled and ensure every service instance uses the
same writable SQLite database. Disabling or losing access to the database returns
503 for hosted generation; it does not disable the viewer. Quota reads must not
report a full allowance when accounting is unavailable or unresolved.

For a later authorized deployment:

1. Pause generation and drain all service instances. Stop the service for the
   migration backup; a process that may still be writing or calling the provider
   has not drained. Preserve pending and uncertain attempts for reconciliation.
2. Take a consistent SQLite backup, including committed WAL content, plus a copy
   of configuration and the previous executable. Copying only the live `.db` file
   can omit recent usage. Use SQLite's backup facility or close all connections
   cleanly before copying the database.
3. Run the new executable's usage inspection against the backup first. Migration
   is transactional and repeatable. Compare per-account historical balances and
   inspect unresolved, inconsistent, orphaned or ambiguously owned records before
   activating generation. Preserve the original backup as evidence.
4. Migrate the production ledger with generation still paused. Verify balances,
   retained client claims, pricing and timestamps; resolve any activation blockers
   through audited administrative review. Old overwritten rows may be unrecoverable:
   migration cannot reconstruct charges for which no record survives.
5. Start the service paused, verify health and accounting inspection, then resume
   generation for the controlled synthetic checks. A retry with the same authenticated
   client request ID must receive 409 without another provider dispatch.

Request-summary totals are reporting data. Authoritative charges come from attempt
receipts and labelled legacy balances, counted exactly once. Server execution IDs
identify executions; client request IDs remain separate correlation and duplicate
claim keys. Historical admitted claims survive migration and monthly resets.
No operation should erase those claims to reset quota.

A timeout, cancellation or network error after dispatch can leave cost unknown.
Unknown cost is not zero and is not released by a restart, elapsed timeout or new
month. Admission remains blocked where that accounting affects a quota-limited
account. If a valid report was generated before a bookkeeping failure, it may still
be delivered; this does not resolve the accounting hold.

## MIST administration

### Daily status email

The `status-email` command does not start Kestrel or require the OpenAI API key.
`sudo dotnet /opt/ftitc-status-email/AnalysisITC.Web.dll status-email preview [--date YYYY-MM-DD]`
prints a metadata-only report; add `--html` to preview the HTML email, or use `send`
in place of `preview` to send it. Email includes a plain-text fallback. Without `--date`,
the report covers the previous Copenhagen calendar day, including days with no requests.
It checks systemd, local and public interpretation status, and usage accounting independently.
Storage health is read from the loopback-only `/api/internal/health` endpoint, so
the probes run inside the web service with its service identity and filesystem
restrictions. The root-run email process never substitutes its own storage
access if that endpoint fails. Registry probes read the existing file and create,
write, replace, read back, and delete disposable sibling files; they do not
rewrite the registry or create accounts. Database probes perform a real SQLite
write in a rolled-back transaction, exercising database locking and journal
access without retaining probe tables or rows. These checks are non-billable.
Warnings, failures, and unavailable checks produce an `[ATTENTION]` email from
their structured states, independently of diagnostic wording. A deliberate
interpretation pause or retirement is not itself a failure; transport and
storage failures still require attention. Update both Web and standalone
status-email binaries together when changing these checks. A preview exercises
the same non-billable health and alert decisions as a send, without sending email.
The email separates local readiness from external access. Local HTTP checks cover
interpretation status, registration status and viewer-token issuance. The
loopback viewer probe supplies `X-Forwarded-Proto: https`, as Caddy does, so token
issuance exercises production's secure-cookie policy. This header is restricted
to HTTP loopback viewer probes; public probes use real HTTPS connections.
The direct public-URL check originates on MIST and is labelled accordingly. External checks
use the existing website Worker at `https://ft-itc.org/api/registration/status`
and `/api/viewer/token`, plus `/api/interpretation/status`: Cloudflare opens an
outside connection into MIST, testing the public ingress separately from loopback
access. The interpretation routes require matching Worker and Caddy updates below.
These are reachability checks, not registration submissions, project uploads or
interpretation generation. A valid registration response can report registrations
unavailable while still proving reachability. Each check uses a unique query and
no-cache/no-store request headers; redirects, cached responses, malformed bodies,
timeouts and transport errors cannot pass. Local and external failures independently
produce `[ATTENTION]`; an unavailable check never establishes public availability.
The endpoint checks within each group run concurrently to bound their contribution
to the scheduled service timeout. Skipped local checks remain labelled skipped.
This is a daily check from Cloudflare's network, not continuous monitoring or proof
of reachability from every client network. If MIST cannot run or send email at all,
this self-report cannot notify an outage; that requires a separately hosted monitor.

**Provider API access** reports OpenAI and Mistral separately using authenticated
`GET /v1/models` requests from the web process. The checks retain each configured
provider origin and path prefix, including Mistral's EU endpoint. They do not send
scientific data or generate an interpretation. Provider keys remain in the web
process; the standalone email process reads the results through loopback health.
Each request has a six-second deadline including its response body, with a bounded
JSON response, no redirects and no retries. Both providers run concurrently.
Missing credentials, HTTP errors, malformed or cached responses, and timeouts need
attention. Providers explicitly not enabled in application configuration are skipped.
API keys must permit model-list reads; the results describe this access check rather
than asserting every generation model or tool works. An older web runtime without
both provider results is treated as an unavailable check. Update both Web and the
standalone email runtime together. A provider pass never overrides a failed outside
access check or a failing local check.
The model-list responses do not provide remaining prepaid-credit balances; a
successful access check is not evidence that funds remain for generation.

The README viewer badge also probes the website's `/api/viewer/token` proxy route.
Shields uses `HEAD`, which the viewer endpoint explicitly supports alongside `GET`.
Using the Cloudflare route lets Shields return an offline badge when UCPH's origin
connection stalls, rather than stalling badge delivery on a direct connection.
Deploy Web's `HEAD` support before publishing the updated README URL. The badge
checks viewer endpoint reachability; it does not test project uploads or generation.

Incomplete accounting is labelled unknown with a known subtotal, never zeroed. The user-activity
section appears before the operational checks, with a separate card for each active account
or public installation. Each card shows the available name/label, account ID, access tier,
daily count and cost, interpretation and summary counts grouped by provider/model and outcome,
first and last request times, and all-time count and cost. Automated diagnostics are excluded.
Missing identity metadata stays explicitly unattributed; no request content or scientific
identifiers are included.

The scheduled service also runs `send --live-checks`. When `Interpretation:DailyProbe`
is enabled, this submits one small invented-evidence interpretation through
`https://ft-itc.org/api/interpretation/generate`. The website Worker forwards this
package into MIST, so the existing single daily generation also tests the outside
submission path. It exercises normal authentication,
validation, Instant preset selection, quota/admission, prompt construction, provider
generation, response handling and durable accounting. This diagnostic does not test
knowledge-base retrieval; ordinary requests retain their configured retrieval and output
limits. The probe uses at most 4 KiB of request JSON, 256 generated tokens (including
reasoning), and the lowest allowlisted reasoning effort available among `none`,
`minimal` and `low`. It retains the Instant model and configured scientific guidance.

Provision a dedicated non-expiring Registered operator credential using the existing
operator-code administration command. Save its raw code only as `{"accessCode":"..."}`
in `/etc/ftitc-web/daily-interpretation-probe.json`, owned by root with mode `0600`.
Set `Interpretation:DailyProbe:Enabled` to `true` and `OperatorCodeId` to that account's
ID in both Web and standalone status-email settings. `CredentialPath` and
`StateDirectory` may override the default credential file and
`/var/lib/ftitc-web/daily-interpretation-probe` directory. The email process never needs
the provider API key. A client header alone cannot grant diagnostic treatment.

The standalone process durably claims the current Copenhagen calendar day before
sending. Success, failure and interrupted runs are reused for the rest of that day,
including repeated email sends and process restarts. The API independently requires
that account's daily request ID; normal duplicate admission prevents another provider
dispatch. A deliberate interpretation pause or retirement skips the probe. No failure
automatically retries a generation. The `--date` option changes the reported usage
period, not the day claimed by a live diagnostic.

The saved result records its submission endpoint. A saved success from an older
runtime without the website-route evidence remains a historical generation success,
but cannot establish that outside package processing was tested. The report needs
attention in that case and does not repeat the generation that day. Fresh outside
interpretation-status checks still run for every report; an older daily success
cannot hide an interpretation-specific access failure.

Before enabling this outside submission route, deploy the extended
`scripts/caddy/website-forwarding.caddy` allowlist, then the website `_worker.js`
allowlist, then the updated Web and standalone status-email runtimes. Both proxies
must carry `/api/interpretation/status` and `/api/interpretation/generate` with the
existing authenticated visitor-forwarding contract. Internal health stays private;
ordinary interpretation authentication, validation, rate limits, quota admission,
provider dispatch and accounting are not bypassed. No extra provider generation is
introduced. If forwarding fails, the test fails; it never retries directly against
`app.ft-itc.org`. These proxy changes need explicit deployment and live verification.

`status-email preview` and ordinary `send` read the saved result without submitting.
`status-email check` runs the daily diagnostic and prints the report without sending
email. This command is billable when no result has been saved for today, and exits
nonzero when the report requires attention. Preview still rejects `--live-checks`.

Diagnostic executions use the server-assigned `daily-diagnostic` effective preset in
the existing ledger. The email's ordinary usage counts, last-user-request time and
user-activity list exclude them. A separate Interpretation diagnostic section reports
the current check and its cost, plus diagnostic activity in the reported usage period.
The result is explicitly limited to its checked time; a saved successful generation
does not override a failing fresh local or external access check.
The success message reports that the test interpretation was generated and accounting
verified. Older saved successes use the same display wording without changing their
stored timestamps, accounting or outcome. The email explicitly labels knowledge-base
retrieval and viewer project opening as untested, and registration as a local simulation
that does not submit a signup, verify Turnstile or test real email delivery. These are
coverage limits, not statements that normal service features have been switched off.
Full accounting and administrative usage exports retain these executions and costs,
including unresolved charges; no financial evidence is deleted or zeroed. Include the
protected credential and daily state directory in deployment/recovery backups.

For delivery, create `admin@ft-itc.org` in iCloud if it is to be the report recipient.
`mist@ft-itc.org` is a sending identity only and does not need an iCloud mailbox;
replies use the existing `support@ft-itc.org` address.
Configure an authenticated SMTP provider capable of sending as `mist@ft-itc.org` with
STARTTLS on port 587. Verify the provider's SPF/DKIM/DMARC instructions against the domain
before sending. Create `/etc/ftitc-web/status-email.json` as root mode `0600` with:

```json
{"Host":"smtp.example.org","Port":587,"Username":"provider-user","Password":"provider-secret"}
```

This credential file is separate from `interpretation.env` and is read only by `send`.
Do not put it in the repository or deployment release. The From and To addresses are fixed
to `mist@ft-itc.org` and `admin@ft-itc.org`, with Reply-To `support@ft-itc.org`.
Resend requires verification of `ft-itc.org`
for sending, not registration of the individual From address. The message excludes request IDs,
email addresses, scientific content, generated text, bearer codes and secrets. Delivery succeeds or fails independently of
the viewer and interpretation service; failures are recorded by the command in the journal.

The status-email command is currently deployed separately at `/opt/ftitc-status-email`
so the active viewer is not replaced by unrelated in-progress Core changes.
After confirming a manual test email arrived,
install the published `ftitc-status-email.service` and `ftitc-status-email.timer` into
`/etc/systemd/system/`, run `sudo systemctl daemon-reload`, and enable/start only the timer.
The timer runs daily at 08:00 Europe/Copenhagen and catches up after downtime. Verify
`systemctl list-timers ftitc-status-email.timer` and the first scheduled delivery using
`journalctl -u ftitc-status-email.service`. Keep the timer disabled until SMTP credentials
and mailbox reception are verified.

### OpenAI credit estimate

The daily email estimates remaining OpenAI credits from an administrator-supplied
USD balance minus MIST's recorded OpenAI attempt costs since that balance's
timestamp. It includes retries, in-flight receipts and daily diagnostic calls,
uses reconciled costs, and excludes Mistral. The estimate runs through the current
check time even when the usage report covers the previous day; it does not reset
at month boundaries. No OpenAI API key or Admin key is needed for this calculation.

Before enabling the updated standalone status-email runtime, install a baseline
at `/etc/ftitc-web/openai-credit-balance.json` as root mode `0600`:

```json
{"balanceUsd":25.00,"checkedAtUtc":"2026-11-02T12:00:00Z","warnBelowUsd":5.00}
```

The values above are examples: use the actual dashboard balance and its check
time with an explicit UTC offset. The baseline is operational configuration,
not part of the public application settings. A prepared local baseline can be
installed with `sudo install -o root -g root -m 0600 openai-credit-balance.json /etc/ftitc-web/openai-credit-balance.json`.
To change its location, set `Interpretation__OpenAiCreditBalanceConfigurationPath`
in `interpretation.env`; the standalone loader accepts this path without loading
provider credentials. Preview the email after installation.

An estimate below the configured threshold, any unresolved or waived unknown
attempt cost, and a missing/invalid baseline or unreadable/disabled ledger make
the email `[ATTENTION]`. Unknown costs never become zero-cost deductions, and
negative estimates remain visible. Reading or sending reports never changes the
baseline or accumulates deductions, so repeated runs cannot double-count usage.

This is an estimate of MIST-recorded spend, not a provider-confirmed account
balance. It misses other applications/API keys in the same OpenAI organization,
storage charges outside the attempt ledger, credit expiration, grants, refunds,
top-ups and provider billing delays or pricing differences. Recheck the dashboard
periodically and atomically replace the baseline with its latest balance/time
after any adjustment or ledger replacement; do not add a top-up to the old
baseline without also accounting for the elapsed usage. Mistral retains its
provider-managed credit warning and has no local balance estimate.

Deployed 2026-11-04 with MIST Web 1.5.1 and the matching standalone status-email
runtime. The baseline remains protected operational configuration; this estimate
does not change provider access or interpretation quotas.

### App download history

The daily `status-email send` job also records the first successful download
snapshot of each Copenhagen calendar day. It queries GitHub's public release
and asset metadata for all published releases, including prereleases, and saves
the installer counters in `/var/lib/ftitc-web/download-statistics.db`. Drafts,
source archives, checksums and signatures are excluded. Each observation keeps
the version tag, GitHub release and asset IDs, filename, platform, package type,
architecture where the filename states it, timestamp and cumulative count.
These are GitHub download counts, not unique users, installations or app usage.
No visitor addresses or installation identifiers are collected.

The existing persistent 08:00 timer catches up after server downtime. Collection
runs in the standalone status-email process, so it does not require a working
web host or successful SMTP delivery. It needs outbound HTTPS access to
`api.github.com` and write access to the statistics database and its directory;
no GitHub token is needed. All release and asset pages must succeed before a
snapshot is committed. A failed attempt preserves history and can be retried
that day. Successful snapshots are immutable, so repeated sends or restarts do
not add duplicate observations.

The email's **App downloads** section has one row per platform and a Total row,
combining versions, architectures and package types, for example
`macOS: 43 (+2)`. Totals cover currently listed installers. The change compares
the same installer assets with the immediately preceding snapshot; both snapshot
times are shown, independently of the report's previous-day usage period. A gap
of several calendar days is labelled with its length and an unavailable daily
breakdown. The first snapshot shows `baseline`. Added, replaced or removed
installers make the affected platform and overall changes unavailable; other
platforms can still show their known increases. Counter decreases also make
affected changes unavailable and require attention. Per-file version details,
including deleted assets and replacements, remain in CSV history. A failed
collection, unreadable history or snapshot older than 36 hours also makes the
report need attention. `preview` reads saved counts without contacting GitHub or
creating a statistics database.

To collect without sending an email, or export the complete history as CSV:

```bash
sudo dotnet /opt/ftitc-status-email/AnalysisITC.Web.dll download-counts collect
sudo dotnet /opt/ftitc-status-email/AnalysisITC.Web.dll download-counts export > downloads.csv
```

Both commands accept `--database PATH`. CSV contains one row per installer
observation, cumulative counts, the previous observation time, an increase when
known, and `baseline`, `observed` or `counter_decreased` interval status. Export
reads saved data without contacting GitHub. `status-email check` also attempts
collection, independently of its existing interpretation diagnostic.

Configuration in the standalone runtime's `appsettings.json` is under
`Interpretation:DownloadStatistics` (`Enabled`, default `true`, and
`DatabasePath`). The corresponding `Interpretation__DownloadStatistics__Enabled`
and `Interpretation__DownloadStatistics__DatabasePath` settings in
`/etc/ftitc-web/interpretation.env` override those values through the standalone
command's credential-filtered loader. Disabling collection leaves existing
history available for export. Include the statistics database in consistent
SQLite backups and deployment recovery inventories. Deploy the updated
status-email runtime and `ftitc-status-email.service` to enable this feature.
The service timeout is 240 seconds to allow the bounded GitHub collection
alongside the existing diagnostics and mail retries. No website, installer or
desktop release changes are required.

Trusted administrators can open the interactive console from any directory:

```bash
sudo ftitc-admintool
```

The launcher changes to `/opt/ftitc-web` and starts the web executable in
administration mode. It does not start Kestrel and does not source
`/etc/ftitc-web/interpretation.env`. Administration uses the configured paths,
whose deployment defaults are `/etc/ftitc-web/operator-codes.json` and
`/var/lib/ftitc-web/interpretation-usage.db`. Preset mappings are stored in
`/etc/ftitc-web/generation-presets.json`.

The console provides:

The main menu header shows the executable version and update time, interpretation-service
state, active-account count, total request count, and most recent request time. Each check
fails independently so a missing registry or usage database does not prevent administration.
Interactive timestamps use the timezone configured by `Interpretation:AdminDisplayTimeZone`
(`Europe/Copenhagen` by default) and include the UTC offset. Stored timestamps and CSV exports
remain in UTC so exported records stay unambiguous and machine-readable.
The administration tool requires an interactive terminal; scripts should use the existing
non-interactive administration commands. Use Up/Down to move the highlighted selection,
Home/End to jump to the first or last row, and Enter to choose it. Menus wrap at both ends and
remember their last selection during the session. Press Backspace or Esc to return from a
submenu. Esc cancels any text-entry or confirmation workflow without applying it; at the main
menu Esc exits. Ctrl+C exits cleanly from any menu. Text-entry prompts still use Enter to submit
a value. Menu redraws do not clear the terminal, so previous output—including log request IDs—
remains available for selection and copy/paste.

- **Status:** systemd state, local and public interpretation status, build and
  schema versions, operator-account totals, and usage-database statistics.
- **Operator accounts:** create accounts or show a compact `ID / Name or label / Email /
  Level` directory. Looking up an account asks directly for its exact ID and opens a
  details page with usage plus a settings menu for updating details, changing access level,
  changing quota, or revoking the account. The details lookup does not print every account.
  Opening the page immediately shows the account identity, access, quota, dates, status,
  lifetime interpretation count, and lifetime estimated cost. **All details** provides the
  period-filtered token, latency, outcome, preset, model, and recent-request breakdown.
  For a quota-limited account, the basic page also shows estimated spend subtracted from the
  effective monthly allowance, the resulting dollar and percentage balance, and the next
  UTC calendar-month reset. Billable failed attempts count. Rejections before dispatch
  incur no provider charge; missing usage after dispatch remains unknown and can block
  further quota-limited work. A displayed known subtotal is not a complete balance
  while unresolved or waived unknown costs remain.
  The page can inspect an
  account's request counts, token use, estimated cost, latency, outcomes, presets, models,
  and recent request metadata over a selected time period. A new secret
  is printed once. Listings and logs never contain the secret or its hash.
- **Logs:** list executions as readable three-line entries containing the execution ID,
  local display time, operator-account ID (or `public`), generation settings, outcome,
  elapsed time, and estimated cost. Show opens the full metadata for one execution and
  its provider attempts; Summary aggregates
  a period with optional model/operator filters, or export metadata to CSV.
  Interactive exports default to `/home/logexports/`, with the UTC export time
  and selected horizon in the filename; an absolute custom path remains available.
- **Generation presets:** list or edit the server-supplied description and allowlisted model/reasoning mapping for
  retrieval-disabled Summary and for Fast, Default, Advanced, and Comprehensive; edit the tier quota defaults; and edit request-size
  limits for Public, Registered, Advanced, and Administrator access. The **Scientific guidance** submenu lists every embedded
  revision and its instruction fingerprint and changes the server-wide interpretation default with confirmation. The global
  default cannot be `none`; guidance omission is an Administrator-only per-request experiment. Size values are whole
  KiB from 1 through 2048. Confirmed changes
  apply immediately. Registered accounts receive $1/month and Advanced-tier accounts
  receive $3/month unless an account override changes that limit. The allowance is shared
  across Default, Advanced, and Comprehensive requests made with that capability code. Fast
  requests do not reduce the monetary allowance.

The preset IDs on the wire remain `instant`, `fast`, `standard`, and `in-depth` for
client compatibility. The public options API reports quota usage only as a whole-number
percentage remaining and a UTC reset time. The authenticated account API additionally
returns the effective dollar allowance and spend, optional account contact details, and
the all-time recorded request summary for the supplied capability code.
Preset descriptions are presentation text stored with the generation configuration. They
are returned by the options API and can be changed immediately through the interactive
admin tool or `generation-presets set-description <ID> "<text>"`; changing one does not
alter generation behavior, access, quota accounting, or provenance.

An operator account is revoked rather than deleted so historical usage remains
attributable to its non-secret record ID. The registry directory is owned by
`root:ftitc-web` with set-group-ID mode `2750`; the registry is `0640`. Atomic
registry replacements preserve owner read/write and group read permissions.

The original non-interactive commands remain available for automation:

```bash
cd /opt/ftitc-web
sudo dotnet AnalysisITC.Web.dll operator-code create --label "Name"
sudo dotnet AnalysisITC.Web.dll operator-code create --label "Name" --tier standard
sudo dotnet AnalysisITC.Web.dll operator-code create --label "Name" --tier standard --name "Person" --email "person@example.org" --organization "Lab"
sudo dotnet AnalysisITC.Web.dll operator-code create --label "Name" --expires-days 7
sudo dotnet AnalysisITC.Web.dll operator-code create --label "Name" --no-expiry
sudo dotnet AnalysisITC.Web.dll operator-code set-quota ACCOUNT_ID 2.50
sudo dotnet AnalysisITC.Web.dll operator-code set-quota ACCOUNT_ID unlimited
sudo dotnet AnalysisITC.Web.dll operator-code list
sudo dotnet AnalysisITC.Web.dll operator-code revoke ID
sudo dotnet AnalysisITC.Web.dll operator-code set-tier ID advanced
sudo dotnet AnalysisITC.Web.dll generation-presets list
sudo dotnet AnalysisITC.Web.dll generation-presets set summary gpt-5.6-luna medium
sudo dotnet AnalysisITC.Web.dll generation-presets set fast gpt-5.6-luna medium
sudo dotnet AnalysisITC.Web.dll generation-presets set-request-size public 128
sudo dotnet AnalysisITC.Web.dll scientific-guidance list
sudo dotnet AnalysisITC.Web.dll scientific-guidance set-default standard
sudo dotnet AnalysisITC.Web.dll usage-log status
sudo dotnet AnalysisITC.Web.dll usage-log inspect
sudo dotnet AnalysisITC.Web.dll usage-log migration status
sudo dotnet AnalysisITC.Web.dll usage-log list --since 24h --limit 100
sudo dotnet AnalysisITC.Web.dll usage-log show SERVER_EXECUTION_ID
sudo dotnet AnalysisITC.Web.dll usage-log summary --since 7d
sudo dotnet AnalysisITC.Web.dll usage-log summary --since 7d --model MODEL --operator ID
sudo dotnet AnalysisITC.Web.dll usage-log export --since 2026-09-01 --output /absolute/path/usage.csv
```

These commands also use the application configuration in `/opt/ftitc-web` and
do not require the protected provider environment file for the default paths.

## Accounting inspection and reconciliation

`usage-log inspect` lists unresolved attempts and waived unknown costs, with server
execution IDs and attempt numbers. `--operator ACCOUNT_ID` filters the account.
List, show and CSV exports distinguish the server execution ID from the client
request ID. A known subtotal is shown separately from unresolved and waived counts;
the total cost remains unknown if either count is nonzero.

Pause generation before changing accounting. The maintenance gate is stored in
SQLite and fences admission and new attempts across instances; the command also
pauses the service-availability policy:

```bash
sudo dotnet AnalysisITC.Web.dll usage-log maintenance pause --reason "Review uncertain provider usage"
sudo dotnet AnalysisITC.Web.dll usage-log maintenance status
```

Wait for active work to drain. A quota hold may remain after the work has ended;
that is expected when a charge is uncertain. If a process crashed, stop **every**
service instance before explicitly attesting that abandoned work has stopped:

```bash
sudo dotnet AnalysisITC.Web.dll usage-log maintenance confirm-stopped --all-hosts-stopped --evidence "All service instances stopped; incident reference"
```

This attestation does not settle provider charges and must not be based on elapsed
time alone. It fences abandoned executions from starting another attempt and records
an audit event. Then reconcile each uncertain attempt using exactly one of these
forms, with a provider receipt or review reference:

```bash
sudo dotnet AnalysisITC.Web.dll usage-log reconcile SERVER_EXECUTION_ID --attempt 1 --cost 0.25 --evidence "Verified provider invoice reference"
sudo dotnet AnalysisITC.Web.dll usage-log reconcile SERVER_EXECUTION_ID --attempt 1 --confirmed-unsent --evidence "Verified that dispatch never occurred"
sudo dotnet AnalysisITC.Web.dll usage-log reconcile SERVER_EXECUTION_ID --attempt 1 --waive "Administrator accepts the unresolved cost" --evidence "Review reference"
```

Use verified cost zero only when there is evidence of a zero charge. An HTTP failure,
disconnect or missing receipt is insufficient. A waiver leaves actual provider cost
unknown; it authorizes admission without inventing a free request. Reconciliation
appends an audit record and preserves the original receipt. Identical repetitions
are harmless; conflicting settlements or attempts to erase known charges fail.

After reviewing the resulting balances and holds, end accounting maintenance:

```bash
sudo dotnet AnalysisITC.Web.dll usage-log maintenance resume
```

This leaves the service-availability policy paused. Resume generation separately
through the admin tool when ready. Pending unknown charges remain visible and block
affected quota-limited accounts; neither maintenance exit nor a calendar reset
erases them. Reconciliation records include the local administrative identity and
evidence reference. Keep those references free of access codes and experimental data.

For migration blockers, `usage-log migration status` lists the surviving legacy
key, issue and review state. A historical request total may disagree with its
attempts, or no attempt breakdown may survive. Review the whole execution against
the backup and provider records, then record a verified **total**, not an amount
to add to the existing charges:

```bash
sudo dotnet AnalysisITC.Web.dll usage-log migration reconcile request:OLD_CLIENT_ID --cost 0.50 --evidence "Verified historical total; invoice reference"
sudo dotnet AnalysisITC.Web.dll usage-log migration reconcile orphan-attempt:OLD_CLIENT_ID --operator ACCOUNT_ID --started 2026-09-01T12:00:00Z --cost 0.25 --evidence "Verified owner, date and provider total"
sudo dotnet AnalysisITC.Web.dll usage-log migration reconcile request:OLD_CLIENT_ID --waive "Historical total cannot be established" --evidence "Administrative review reference"
```

These commands also require paused, drained generation. Use `--operator` only for
an account verified from external records, or `--anonymous` for verified public
work. Known ownership cannot be reassigned. A missing or invalid original start
time requires `--started` when settling a known cost, so quota periods are not
invented. An explicit waiver can leave ownership or timing unknown and accepts
the resulting historical quota uncertainty.

The immutable settlement supplies the reviewed execution total and, where needed,
verified ownership/timing through reporting views. Original records, discrepancies
and per-attempt receipts remain available. A verified total cannot be smaller than
the surviving authoritative charges and is counted once, rather than added to
them. Per-attempt allocation can remain unknown even when the verified execution
total is known. A waiver retains the known subtotal and marks the actual total
unknown. Repeating the same settlement is harmless; conflicting settlements fail.
After a historical total is settled, its original individual attempts cannot be
separately changed through the reconciliation command.

### Scrubbing account personal data

Trusted administrators can permanently scrub an account from live FT-ITC stores. The operation revokes its credential, replaces the label with `Scrubbed account`, clears name/email/organisation and cancels pending registration delivery. Usage and accounting metadata remain under the opaque account ID; external email, exports, backups, journals and provider records are not modified. Interactive administration is available under an account's details menu and requires typing the exact lowercase word `scrub` followed by a `y` confirmation. The non-interactive equivalent is:

```text
sudo dotnet AnalysisITC.Web.dll operator-code scrub <account-id> --confirm scrub
```

Scrubbed IDs are kept in `/etc/ftitc-web/operator-tombstones.json`; this protected tombstone registry must accompany any restoration of an older operator registry backup.

### Email-verified public registration

`POST /api/registration` creates a pending registration only. Email addresses are
trimmed and canonicalized inside the registration store, and submission is a single
SQLite transaction: new, pending, and already-active addresses all receive the same
generic `202 Accepted` response. A pending address may receive the same still-valid
activation link again after the 15-minute cooldown; the submitted identity and consent
record are not replaced. Expired links are rotated.

Activation links use `https://ft-itc.org/activate#token=...`. The fragment is handled by
the website confirmation page and is not sent in the initial HTTP request. Only the
user's explicit confirmation posts the token to `POST /api/registration/activate`.
Activation tokens are 256-bit, expire after 24 hours, are single-use, are stored as a
SHA-256 hash for lookup, and exist in plaintext only inside the Data Protection-encrypted
delivery outbox. Unknown, expired, and consumed tokens share the same safe `410` response.

Successful activation atomically consumes the activation token and queues a separate
access-code email. The delivery worker provisions the Registered operator record before
sending that email and reuses the same encrypted bearer code on retry. Transient delivery
failures are retried at ten-minute intervals, up to five attempts. A credential
that was successfully provisioned remains active when email delivery fails; the
failed delivery is reported separately. Resubmitting the registration after the
configured cooldown can resend a code that failed delivery or was accepted by the
mail provider. A new five-attempt delivery cycle uses the same code and original
verified address while both still match the active Registered account. If
provisioning failed because the address belonged to another account, resubmitting
can retry the verified registration once the conflict clears. An expired,
unrevoked account leaves its address eligible for a new Registered account.
Pausing public registration stops new submissions while activation and pending delivery continue;
retiring hosted interpretation disables activation. Scrubbing cancels either message type
and invalidates any pending activation token.

In the admin tool, **Operator Accounts → List → Website Registrations** shows
registrations awaiting verification, accepted or failed activation emails, and
queued or failed access-code deliveries. The list includes the email address, stage,
and relevant timestamps and failure codes. Access-key regeneration requires an
active account.

The registration database, Data Protection key ring, Turnstile configuration, mail
configuration, registration availability policy, and registered-code registry use the
paths under `Interpretation:Registration`. Back these up together. Startup canonicalizes
legacy email values and stops for manual review if canonical collisions are found; it does
not silently discard an identity or consent record. Existing registrations whose IDs are
already present in the operator registry are reconciled to active without replacing their
 bearer codes.

### Persistent public installation access

Public desktop clients obtain an installation identity from `POST /api/interpretation/public-access` on first use. The server stores only its SHA-256 hash in `/var/lib/ftitc-web/public-access.json`; the desktop keeps the raw code only in its private settings store and never places it in projects, reports, diagnostics or logs. Public options and generation requests must include this bearer code. Administrators can inspect or revoke identities without seeing secrets:

```bash
sudo dotnet AnalysisITC.Web.dll public-access list
sudo dotnet AnalysisITC.Web.dll public-access revoke <public-client-id>
```

The generation registry contains the public defaults (5 requests per rolling 24 hours and 0.10 USD per UTC month per installation, with global ceilings of 100 requests and 5 USD). Inspect them with `generation-presets public-limits`. Public requests remain subject to the existing network rate limiter, with IPv6 clients sharing limits per /64; administrator requests bypass that network limiter.

## Website proxy client addresses

ITC-214's authenticated website forwarding configuration and exact Caddyfile patch are
in [scripts/caddy/README.md](../../scripts/caddy/README.md). Follow its coordinated
Worker/Caddy secret provisioning, validation, rollout and rollback order after
deployment approval. The application retains its one-hop forwarding boundary.
Deployed with approval on 2026-10-21; real-client IPv4 forwarding was verified from
two networks. Live IPv6 forwarding remains unverified.

## Mistral provider activation

The service reads `Interpretation__Mistral__ApiKey` from the existing protected
`/etc/ftitc-web/interpretation.env`. Install it through `sudoedit`; preserve
other entries and the existing root:ftitc-web ownership and mode 0640. Never
place the secret in repository files, CLI arguments, diagnostics or exports.
No restart is needed merely to stage the key before deploying provider support.

Non-secret `Interpretation:Mistral` settings live in the installed application
configuration so both Web and the admin CLI can read them. They include
`Enabled` (initially false), `Endpoint`, `TimeoutSeconds`, `MaxOutputTokens`
and seed `PresetMappings`. Seed mappings only fill presets that have no Mistral
mapping in the registry file; once the registry has been written, editing them
has no effect. Change Mistral mappings through the admin console or CLI.
Mistral mappings are validated only while Mistral is enabled, so a stale
Mistral model never blocks OpenAI. Models in `AllowedModels` declare `Provider`,
`ReasoningEfforts` and optional `MaxOutputTokens`; prices remain keyed by model
ID. The Mistral default output allowance is 15,000 tokens, including reasoning;
it can be overridden per model. Validate the allowance with representative inputs,
since a request may exhaust it before returning a final answer. Configure
`https://api.eu.mistral.ai/v1/chat/completions`, verify the models
through that region's `/v1/models`, and include current regional pricing.
Do not substitute the global endpoint when EU processing is required.

Check Mistral's applicable retention/training controls and hosted-model terms
before enabling user access. Regional inference does not establish zero data
retention or regional handling of every operational record. References:
https://docs.mistral.ai/inference/regional-inference and
https://docs.mistral.ai/admin/monitor-comply/zero-data-retention.

Preserve installed OpenAI configuration and customised preset mappings. The
schema-12 registry retains shared names, descriptions, tiers, quotas and size
limits and adds mappings for each provider. Set mappings through the admin
console or `generation-presets set <preset> <model> <reasoning> --provider mistral`.
Omitting `--provider` retains OpenAI CLI behavior. `default` is a real reasoning
choice meaning omit the API parameter. The daily scheduled probe remains OpenAI.
Mistral Summary and Fast should use a fast model with minimal reasoning. Their
source seed mappings use Small 4 (`mistral-small-2603`) with explicit `none`,
rather than leaving reasoning to the provider default. Existing registries need
the corresponding provider-specific admin updates; seed edits do not change them.
Usage details and CSV exports include provider identity; summaries and exports
accept `--provider`.

Follow the scoped staging, consistent backup, migration rehearsal and compatible
recovery procedure above. Stage Web and status-email together; keep Mistral
disabled until model/pricing configuration and complete mappings validate.
Verify preserved account balances and client claims. Never restore an older
ledger over new charges during rollback.

Live activation permits four tiny invented-evidence requests total: Summary
and Fast once per provider. Use short output limits, estimate cost before each
call and check its durable receipt afterward. The combined estimated ceiling
is USD 0.10. Stop on errors, unresolved billing or a projected overrun; never
retry automatically or increase limits to obtain a passing result. Restore
normal output limits after the checks. Check loopback health, public status,
public exclusion of internal health and admin operation. Disable Mistral if
its checks fail. These are operational smoke tests, not scientific validation
or evidence of equivalent speed or interpretation quality.
