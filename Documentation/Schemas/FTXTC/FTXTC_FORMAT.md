# Native FTXTC project format 1.6

FTXTC is the native FT-ITC Analysis project format. An `.ftxtc` file is a ZIP package containing a normalized JSON object graph, typed binary matrices, and a checksum manifest. This document is maintainer documentation, not a third-party compatibility promise.

Legacy `.ftitc` files are read-only imports; saving an imported document creates a new `.ftxtc` file.

Fit clone options may include `poolBootstrapResiduals` (default false) and `reestimateTandemMixing` (default false). The latter re-estimates saved tandem back-mixing fractions for residual-bootstrap refits when the tandem metadata supports it. Files without either field retain the corresponding default behavior. Prepared residual pools and one-site mixing seeds are transient; pool scaling follows from the saved weighting choice and is not stored.

When residual bootstrap unlocks a locked shared parameter, the existing `isGlobalClone` flag records that the primary fit and refits ran jointly. An independent fit with the unlock option enabled retains its saved independent classification.

## Package layout

```text
manifest.json
project.json

experiments/000000/experiment.json
experiments/000000/thermogram.ftxb
experiments/000000/baseline.ftxb

solutions/000000/solution.json
solutions/000000/bootstrap.json
solutions/000000/bootstrap-parameters.ftxb
solutions/000000/bootstrap-parameter-locks.ftxb
solutions/000000/bootstrap-injections.ftxb
solutions/000000/bootstrap-injection-includes.ftxb

results/000000/result.json

reports/000000/report.json
```

Project saves and autosaves capture all payload bytes synchronously while holding the shared processing-admission gate, only when processing is idle. The gate is released before asynchronous archive writing and atomic file replacement; the writer then reads only the captured bytes. A busy request does not replace the previous file. This admission rule does not change the package schema.

Ordinal directory names make output deterministic; stable object IDs live inside JSON. `project.json` contains metadata references for experiments, normalized solutions, and results. A solution attached to an experiment and referenced by a result is stored once.

Paths are relative, use `/`, and cannot contain empty, `.` or `..` segments. ZIP timestamps are normalized. Dictionaries, parameters, options, references, and manifest entries are emitted in ordinal order. Determinism is assessed using normalized JSON and entry hashes rather than compressed ZIP bytes.

## Manifest and validation

`manifest.json` contains `format` (`"ftxtc"`), schema major/minor (`1.6`), writer version, root (`"project.json"`), and a sorted declaration for every payload with media type, uncompressed length, and lowercase SHA-256.

The root-level `manifest.schema.json`, `project.schema.json`, and
`component.schema.json` are the current JSON Schema entry points for package
schema 1.6/project schema 4. Historical schemas are kept in numbered
subdirectories and are documentation for reader migrations, not writer targets.
Schema validation is intentionally per JSON entry: ZIP membership and unique
safe paths, declared-entry checksums and lengths, cross-entry IDs/references,
and FTXB headers and matrix dimensions require package context and are checked
by the reader. A schema failure identifies an invalid JSON entry; reader
failures identify the corresponding manifest, root-reference, FTXB, or component
restore error.

In strict mode, the package-level failure messages identify the stage: missing
or hash-mismatched declarations report the affected entry; an unavailable
solution experiment reports `Solution '{id}' was omitted because experiment
'{id}' is unavailable`; unavailable result members report the corresponding
`Result '{id}' was omitted because member solution(s) ... are unavailable`;
invalid FTXB data reports an `invalid FTXB header`, `invalid shape`, `invalid
payload length`, or a versioned trace-column requirement; and an invalid
solution identity or model schema is reported as `Solution identity or schema is
invalid` under the affected solution restore error. Recovery mode records these
same conditions as structured recovery issues where recovery is permitted.

Reading first validates safe unique paths, entry count, expanded sizes, declarations, lengths, hashes, root schema, and root references. Expanded data is bounded to 512 MiB per entry and 2 GiB per package, with any caller-supplied resource budgets also applied. Actual decompressed lengths must match the ZIP declarations. Compression ratio is not restricted because repeated bootstrap metadata and matrices can legitimately compress extremely well. Domain objects are built as a detached graph and published only after restoration completes.

Optional cumulative JSON and binary byte budgets count each expanded ZIP entry once by its normalized, case-sensitive path, including manifest/project JSON and bootstrap matrices. Reading or referencing the same entry again does not charge its bytes again. Archive and individual-entry size limits remain independent, as does the root-component limit. Sample, bootstrap-replicate, and injection-record budgets continue to count repeated restoration work, including separate result contexts.

Snapshot preparation requires nonempty, globally unique root IDs across experiments, normalized solutions, results, and reports. An empty or conflicting ID produces an actionable save failure before file writing or destination replacement. Shared saved fits are still normalized to one solution entry. Project imports, including legacy `.ftitc` imports, resolve overlaps through Skip Duplicates or reference-preserving Import Copies before publishing incoming content.

Root failures are fatal: unreadable ZIP, missing or malformed manifest/project, unsafe or duplicate paths, unsupported package schema, and empty or duplicate root IDs. Strict reads also reject a solution whose experiment is not declared by `project.json`. Recovery mode treats that missing component reference as recoverable: the orphaned solution and its bootstrap payloads are omitted, and every result containing an unavailable member solution is omitted as an atomic unit. Recovery can also omit other damaged components: missing thermograms retain integrated injections; an unavailable or shape-invalid baseline clears reconstructed processed output; missing buffer-reference experiments without stored reference values retain the persisted corrected heats; damaged solutions lose the fit; damaged bootstrap data loses confidence bands; and damaged results are skipped. A recovered desktop document is detached, dirty, and must use Save As.

## JSON wire rules

JSON is UTF-8, camel-case, SI-based, and uses invariant round-trip numbers and ISO-8601 dates. Models, parameters, experiment attributes, processors, instruments, algorithms, and enums use explicit stable wire strings.

`FloatWithError` records contain `isMissing`, `value`, `standardDeviation`, `lower95`, and `upper95`. Profile-likelihood endpoints use the existing lower/upper fields; their symmetric display SD is an equivalent scale, not a Gaussian sample SD.

The optional `competitor-result` experiment attribute stores a source result ID in `stringValue`, the source solution ID last resolved at fit launch, and captured `FloatWithError` values for competitor Kd and binding enthalpy. A missing source result does not remove the captured values. Competitive member solutions retain the resolved affinity and enthalpy in their model options.

Schema 1.5 adds the required `contentOrder` array to `project.json`. Each entry contains a stable `type` (`experiment` or `result`) and root object `id`; every experiment and result must occur exactly once. This preserves the canonical mixed Data / Results list order independently of the normalized experiment and result payload collections. Recovery mode falls back to the historical experiment-then-result order when this non-scientific ordering metadata is malformed. Schemas 1.0–1.4 are migrated by synthesizing that historical order.

Schema 1.6 adds the root `reports` collection. Each report is stored as
`reports/{ordinal}/report.json` and contains its ordered result references,
structured study context, interpretation settings, and at most one approved
constrained-Markdown interpretation with provenance. A report may also contain an
ordered `supportingExperimentIds` list referencing experiments already stored in the project.
The list records report inclusion only and never copies, processes, integrates, subtracts, or
fits experiment data. Missing lists from earlier 1.6 writers are restored as empty. Reports are deliberately outside
`contentOrder`. A dangling result reference is retained so report context and
approved text survive; the report remains unresolved until that result is
available. Schemas 1.0–1.5 migrate with an empty reports collection. Interpretation settings additionally preserve the optional
`includeThermograms` preference (default false when absent). Optional generation provenance
records the evidence fingerprint scheme, optional server scientific-guidance variant, revision, instruction
fingerprints, effective-input fingerprint, whole-report evidence omissions, and available
knowledge-base/source identifiers separately from the original request fingerprint used for
freshness. It may also record the effective server-defined generation preset and its configuration
revision; both are optional so earlier schema 1.6 files remain readable. The optional
`assessmentContextFingerprint` records the result identities, effective and automatic binding assessments, assessment modes, and automatic-rule identifiers associated with interpretation text. It is optional and does not change the package schema version. Missing context remains readable and produces an unknown-context notice when the report is built; changed context retains the text and produces a review notice. Generation records its assessment context, approval preserves that context, and manual text saves or edits record the current context.
The provenance `taskType` distinguishes `interpretation` from `summary`; when absent it defaults
to `interpretation` for compatibility. Missing provenance fields remain readable; saved text
is not discarded when a legacy record lacks a verifiable evidence fingerprint, but it cannot verify
freshness. Server scientific-guidance revisions do not make unchanged evidence stale. Instruction fingerprints identify the exact
scientific and output instruction text used but cannot reconstruct it. The interpretation transport contract version is
independent of the native project schema.

Report metadata optionally records `lastEditedUtc`, the time of the last Save Report,
Save Report As, or Project Information rename that changed saved content. No-op saves,
opening, generating output, saving the project, restoration, and project reordering do
not change it. Missing historical timestamps remain unknown until a saved change;
creation time is not substituted. This keeps package schema 1.6 and report schema 1.
Detached and imported copies retain the recorded timestamp. Report drafts are detached
and are not included in project saves or autosave until explicitly saved.

Result metadata optionally stores `lastContentChangedUtc`, a UTC timestamp of the
last result content modification, including names, comments, binding assessments,
and solution updates. It is separate from `date`, which retains its existing
creation/fit-update meaning. Reading, rendering, project saving, restoration, and
identity remapping do not advance this timestamp; copied and imported results retain
it. Missing values remain absent, and report review checks fall back to the result's
historical local `date`. This optional field does not change the project schema version.

New interpretation freshness uses `sha256:utf8:canonical-package-json-v2`, which excludes
only the report display name and its report evidence-catalog label from the fingerprint.
Renaming a report therefore leaves its approved interpretation current when its evidence
is unchanged. The full AI request still contains the display name. Earlier v1 fingerprints
remain readable and are verified using the optional `reportNameForFingerprint` in approved
interpretation provenance, retaining the name used before a rename. Original stored
fingerprints are never rewritten. The optional name is absent until needed by a legacy
record, and does not enter the interpretation package or scientific evidence.

Optional interpretation provenance `reportIdForFingerprint` and `reportDateUtcForFingerprint`
retain the source report identity and exact package date string across Save Report As.
The date is the package's UTC round-trip (`O`) string, not a separately converted date
value. Both v1 and v2 freshness checks substitute these values only while checking the
original fingerprint; new requests use the current report identity. Repeated copies
retain the original source. New interpretations begin in their own report context.
The optional `confirmedAtUtc` records confirmation that retained text is still accurate,
without changing approval dates or fingerprints. `reviewedResultIds` records the result
scope at writing, approval, or confirmation; absent historical scope is captured when
the report's selections next change. The builder's review warning compares that scope
and each result's `lastContentChangedUtc` (or historical local `date` when absent)
against the UTC writing/approval/confirmation time. It is separate from fingerprint
freshness and is not printed.

A user-provided interpretation uses the existing manual origin and saved writing
time. Editing AI-generated text retains its AI origin, generation details, and
fingerprints, sets the existing `userEdited` flag, and updates the existing
approval/review timestamp and reviewed result scope. Such text follows the normal
manual parsing and report review checks; it is no longer evaluated as untouched AI
text for freshness. Editing clears a previous confirmation; confirming records the
current time and reviewed result scope. Whitespace-only text clears the approved
interpretation. A new accepted generation starts with `userEdited` false. These
editing semantics use the existing schema 1.6 fields and add no wire fields.

Report metadata optionally stores a `presentationSettings` object containing the optional user-entered `reportId` (empty when absent), title, subtitle, automatic-title state, energy family and optional exact-unit override, temperature unit, uncertainty style, injection-table and repeated-experiment choices, extra traceability state, and advanced-section requests with optional correlation member scope. The optional `expandedExplanations` boolean defaults to false when absent, preserving earlier report presentation. Enum-like fields use stable wire identifiers. Author name, software version, and generation time are refreshed at report generation and are never stored in this object. Older reports without these settings use desktop defaults.

Instrument identifiers include `ta-nano-itc-low-volume`, `ta-nano-itc-standard`, `ta-affinity-itc-low-volume`, and `ta-affinity-itc-standard`. The existing `ta-itc-low-volume` and `ta-itc-standard` identifiers retain their generic TA meaning. Readers preserve saved identities rather than repeating volume-based identification. The experiment’s numeric `cellVolume` is retained independently of the instrument’s representative volume default.

Experiment metadata stores identity/source fields, concentrations and uncertainties, instrument settings, typed attributes, injections (including integration and actual-concentration state), tandem segments, processor configuration, and an optional attached-solution ID. Tandem experiments may include the optional `originDescription` wire property (mapped to `TandemMergeDescription` in the application), preserving the generated merge description separately from editable comments. This internal name clarification leaves the stored key unchanged. Date provenance uses `data-file`, `file-system`, or `user-modified`; the latter designates a date supplied or changed in the application by a user. The raw thermogram, saved baseline, and raw injection heats are authoritative. Corrected thermogram points are reconstructed as raw power minus baseline. Corrected injection peak areas are persisted as a fallback for selected-project exports or unavailable buffer references; when references are available, current buffer-subtracted peak areas are recalculated after all experiment references are restored. Loading never reruns interpolation or peak integration.

The experiment's `included` boolean stores the user's inclusion choice independently of integration readiness. An unintegrated experiment remains ineligible for analysis, but saving and reopening preserves its choice for when integration completes. Readers restore the saved boolean literally; a false value written by an earlier writer is not reinterpreted. This does not change the field type or package schema.

A `buffer-subtraction` attribute may carry an optional `bufferReferenceSnapshot` with the reference's `referenceName` and ordered `points`. Each point holds the `injectionNumber` (injection ID + 1) and the raw integrated `heat` of one included, integrated reference injection; these are the values the subtraction methods read. New snapshots also include the injection `volume` in litres, including for methods that do not use it. The volume is optional when reading older snapshots; the Mean method requires it. A missing volume in an older stored snapshot can be supplied by loading its reference experiment before switching that correction to Mean. Save Selected writes a snapshot when a target is saved without its reference experiment, and writers keep an existing snapshot. A reference experiment present in the package or document takes precedence and refreshes the snapshot. When the reference is absent, corrected heats are recalculated from the snapshot, and strict reads accept the package. Without a snapshot, an absent reference remains a strict-read failure and a recoverable warning. Snapshot points must have finite, strictly increasing injection numbers. The field is optional and does not change the package schema version; earlier readers ignore it and keep the persisted corrected heats.

The optional experiment metadata array `tandemSourceExperimentIds` records the stable IDs of merge-tool sources in merge order. Absent or null arrays restore as empty. IDs are retained even when their experiments are not included in the package; missing sources do not prevent loading the tandem. These links are read-only provenance and do not affect fit validity. Single-file concatenated imports record their detected run count and applied mixing/bookkeeping settings in `originDescription`, leave editable comments unchanged, and have no source experiment IDs. Earlier imports and merges are not assigned inferred links. These additions do not change the package version or bootstrap metadata.

The optional `tandemMergeInfo` experiment object captures automatic-merge evidence independently of the description. It stores original selected fractions, criterion (`one-site` or `model-free`), bookkeeping, dead volume and overflow settings, local window size, uncertainty method (`grid-95` or `monte-carlo-95`), confidence level 0.95, grid spacing or Monte Carlo count (200) and residual heat-noise SD in joules. Each interval has nullable lower/upper fractions and explicit side statuses (`crossing`, `bound-reached`, `unavailable`). Fractions use 0-1 units. Bound-reached sides have endpoint 0 or 1; unavailable sides have null endpoints. The residual heat-noise SD uses a nominal degrees-of-freedom adjustment, counting four cubic coefficients and one mixing fraction per refill against the number of unique included residuals. Individual draws and scan scores are transient. Missing records remain absent on reopening and are never inferred from the description or current preferences. Immutable records are retained through duplication and synthetic cloning. These optional fields keep the existing package schema version.

Processor state is a versioned tagged union: `none`, `spline`, `polynomial`, or `segmented`. The retired `asl` (asymmetric least-squares) type is read-only: writers emit `asl: null` and never write the `asl` type, and readers restore an `asl` processor as a polynomial processor with default settings, ignoring its `asl` settings and retaining the saved baseline and completion state. Validity snapshots that recorded `asl` keep that type, so they differ from the restored processor. Spline points include all handle/lock/display fields. Segmented state contains exact bounds, centers, kinds, injection IDs, and polynomial coefficients.

`integrationLengthMode` is `time`, `factor`, or `fit`. `fit` records that a successful Fit Peaks run over all injections set the current end points; any later end-point edit stores `time`. It does not change the package schema version. Readers map unrecognized values to `time`, so older builds read `fit` as `time`. Packages written before `fit` existed store `time` even when Fit Peaks was used, so `time` does not establish manually set regions.

Experiment metadata may also contain optional `externalExperimentId`, `cellSampleId`, and `syringeSampleId` strings. Empty fields are omitted; absent or null fields restore as empty. These are user-entered labels, not project keys, and do not affect processing or fit validity. Result metadata may contain an optional `operatorName` snapshot captured when the result is created or successfully updated. Missing historical attribution restores as empty and is not filled from the current preference. These additions remain optional in package schema 1.6/project schema 4. Older builds may discard these fields when saving a project.

Solution metadata stores the stable model ID and model schema, validity, a `parameterBoundaryHit` boolean, clone/model options, weighting/error method, fitted parameters and locks, reported `FloatWithError` estimates, and convergence. Restoration initializes the concrete model normally, directly installs captured options, restores fitted parameters, applies model options, creates the solution, directly restores the validated bootstrap set without applying current preference limits, and finally reapplies reported estimates, boundary state, and validity.

Solution metadata also optionally stores `nullComparison`, using the same captured
evidence representation as result metadata. This preserves the Null fit attached to
an experiment even when no Analysis Result is saved. The optional
`isIndependentMemberComparison` flag preserves an independent member's comparison
scope; its absence means false. Pooled comparisons retain all captured member
snapshots, including when Save Selected writes only one experiment, without
recalculating criteria from a subset. Embedded Null solutions omit their back-reference
to the comparison. Missing comparison metadata in older solutions remains readable;
malformed optional evidence is rejected in strict mode and discarded with a warning
in recovery mode while retaining the primary solution. These optional fields do not
change the package schema version.

The clone-option fields `enableAutoConcentrationVariance` and `autoConcentrationVariance` remain in the wire format for historical results. New fits store `false` and `0`; concentration resampling uses only the SDs entered on the experiment. Opening and saving an older result retains its recorded clone options without changing its fitted or bootstrap values.

Convergence metadata stores `loss` as the unweighted RMSD display diagnostic in µJ. It may also include `objective`, the optimizer's exact accepted objective: squared joules for unweighted fitting or squared standardized residuals for weighted fitting. `objective` is optional and is omitted when unavailable; older packages remain readable with no objective restored. It may also include `molarRmsdJoulesPerMole`, the optional display-only unweighted RMSD of per-injection molar heat residuals in SI J/mol. Its absence means the metric was not captured and must not be reconstructed from potentially changed experiment data. Convergence metadata may also include the optional structured residual-bootstrap counts `errorEstimationAttemptedRefits`, `errorEstimationSucceededRefits`, and `errorEstimationFailedRefits`. Their absence in older packages means the counts are unknown; readers may recover them only from the writer's recognized keyed convergence summary and otherwise must not infer a failure rate. These optional fields do not change the package schema version. Convergence `errorOutcome` is `none`, `not-run`, `completed`, `partial-failure`, `complete-failure`, `cancelled`, or `skipped-no-binding`. `skipped-no-binding` records that uncertainty estimation was requested but not run because the fit was automatically or manually assessed as no binding; the solution then has no bootstrap, leave-one-out or profile data. A multi-experiment convergence uses it only when every estimated member was skipped; a mix of skipped and completed members aggregates to `completed`. The value does not change the package schema version, but readers written before it cannot open packages that contain it.

Convergence records can also store `reducedChiSquareQ`, `reducedChiSquareObservationCount`, and `reducedChiSquareParameterCount`. These optional fields hold the standardized residual sum, included observation count, and free parameter count from the accepted fit. Older records omit the fields.

Residual-bootstrap primary convergence may additionally store optional nonnegative `requestedBootstrapIterations`, the configured request per fit, including when estimation was skipped. New independent collections save the common per-member request on the result root and each primary member; it is not summed. Single and pooled results likewise retain the request on root and primary members. None, leave-one-out, profile likelihood, uncertainty refits, and embedded Null comparison snapshots omit it. Absence means unknown; do not infer the original request from retained refits or current settings. Update Result uses the saved request when present, otherwise its existing combined-retained-count/current-preference fallback. This optional field does not change schema versions. Transient update-retention feedback is never included in convergence snapshots or serialized summaries.

`sequential-binding-sites` is a genuine sequential solution with model
schema version `2` (historical heat), `3` (Dumas heat), or `4` (Discrete displacement heat). It must contain the explicit integer model option
`sequential-site-count` with value 2–4, exactly one fitted
`affinity-log10-i`/`enthalpy-i` pair for every active step, one `offset`, and no
stoichiometry parameter. Reported parameters contain the corresponding Kd,
enthalpy, Gibbs, and entropy-contribution values for every active step. Model
schema version `1` retains the historical dormant/fallback meaning and is not
silently interpreted as a sequential solution. A missing count or malformed
shape is rejected in strict mode; recovery mode omits the affected solution or
bootstrap component and reports the reason. The package schema is 1.6.

The appended stable parameter IDs are `affinity-log10-3`,
`affinity-log10-4`, `enthalpy-3`, `enthalpy-4`, `gibbs-3`, `gibbs-4`,
`heat-capacity-3`, `heat-capacity-4`, `entropy-3`, `entropy-4`,
`entropy-contribution-3`, and `entropy-contribution-4`. These strings and
`sequential-site-count` are storage API and are not derived from enum names or
ordinals.

Result metadata stores the global-solution ID, global validity, ordered member-solution IDs, model, constraints, global parameters, clone options, convergence, and a historical fit-input validity snapshot. Global results also optionally store `referenceTemperatureKelvin`, the fixed origin used for temperature relationships; older files derive it once from their member temperatures. Constraint values use `none`, `temperature-dependent`, `same-for-all`, or `thermodynamically-linked`; the historical temperature-dependent value retains its existing shared-ΔG meaning. The snapshot retains fit-time corrected heats so stale results can still be diagnosed. Optional `memberTemperaturesKelvin` maps member solution IDs to captured fit-time temperatures. Optional `globalReplicates` records each global refit's `index`, participating `memberSolutionIds`, and `globalParameters` using the existing parameter representation. Local values and temperatures come from the matching member bootstrap snapshots. Refits inherit the parent constraints and fixed reference; explicit membership includes leave-one-out subsets. Readers retain the primary result when recovery discards malformed global replicate metadata. Without these fields, the existing common-index reconstruction remains available; loading does not refit missing coordinates.

Validity snapshot schema 1 optionally records `temperatureDependenceEnabled`, the fit-time state of the result's temperature relationship, and each validity-experiment snapshot optionally records `measuredTemperature` in degrees Celsius, matching experiment metadata. Any detected fit-input change fully invalidates a result whose captured temperature dependence is enabled, even when members were fitted individually. Capturing this flag preserves the rule when edited temperatures collapse the span before reopening. Missing/null temperature is unknown and is not compared or backfilled from `memberTemperaturesKelvin`; missing/null dependence state falls back to the restored model's existing flag without filling the snapshot. Null fields are omitted when writing. These additions retain package schema 1.6/project schema 4 and validity schema 1. They detect stale inputs without changing thermodynamic evaluation or standalone-solution temperature persistence.

Primary solution metadata may also contain optional `fitInputSnapshot`, using the same validity schema. It preserves the fit-time inputs for a standalone saved fit, including fits attached to experiments when Save Selected omits their result. Independent fits store only that fit's experiment; a coupled fit stores the complete shared input set. When the same primary solution is a member of a result whose `validity` snapshot covers it, the writer keeps that evidence on the result and omits the duplicate solution field. Embedded Null solutions and bootstrap/refit trials never contain `fitInputSnapshot`. Missing or null evidence remains unknown and is never reconstructed from the current experiment or result. Import Copies remap experiment and nested result/solution references in both result and solution snapshots. This optional field retains package schema 1.6/project schema 4.

An independent result has at least two members and no required global fit coordinates. It optionally stores `memberAssessments`, keyed by stable solution ID and in current member order. Each record preserves its automatic outcome and rule, optional manual override, effective outcome, member binding and Null model criteria, fit statuses, signed ΔAICc, and unavailable reasons. Loading recalculates each automatic outcome and rule ID from that member's saved comparison evidence using the current rule, regardless of the saved rule ID, while retaining the manual override. Saved effective outcomes are checked against their saved automatic state and override before recalculation; they need not match the recalculated outcome. The shared null-prediction snapshots remain in `nullComparison`; member records do not duplicate observations or predictions. Independent results do not write or consume result-level `bindingAssessment`. If member records are absent, each member restores as Not assessed; pooled evidence is never inherited. Strict reads reject malformed, duplicate, or unknown member IDs. Recovery discards malformed records and every record for a duplicated ID while preserving valid siblings. A saved manual override remains effective when comparison evidence is absent. Historical `nullComparison` member scope `shared` remains readable.

Saved Null comparison members may embed an ordinary solution with `modelId` = `offset`. Its model schema version follows the same heat-bookkeeping convention as other non-sequential solutions: 1 for `legacy`, 2 for `dumas-simpson`, and 3 for `pytc-discrete`. The published component schema accepts these existing writer/reader payloads; this does not change the file format.

When the paired binding fit is available, its validity also determines the restored Null fit's validity. Comparison fit-success flags, captured predictions and criteria retain their fit-time meaning when the fits become stale. A comparison capture failure aborts snapshot preparation and reaches the existing save-error handling; writers do not replace detailed evidence with a status-only fallback.

Result metadata optionally stores independently versioned `bindingAssessment` state (schema version 1): `automaticOutcome`, `ruleId`, and nullable `manualOverride`. Outcomes use `not-assessed`, `no-binding-detected`, `inconclusive`, and `binding-detected`; manual overrides are limited to the two detected/not-detected outcomes. The current automatic rule is `aicc-0-15-v1`: using the saved signed ΔAICc = AICc(null) − AICc(binding), values ≤0 mean no binding detected, values strictly between 0 and 15 are inconclusive, and values ≥15 mean binding detected. Loading recalculates the automatic outcome and rule ID from the saved comparison evidence using the current rule, regardless of the saved automatic outcome or rule ID. A valid saved manual override is retained. This recalculation does not refit, change fitted parameters, or mark the document dirty. These are selected cutoffs without a calibrated false-positive guarantee; no binding detected means the experiment does not favor the binding model over the Null model used for the comparison, not that binding is impossible. The rule uses the saved global pooled comparison for global results and does not refit on load. Missing assessment metadata is initialized from surviving comparison evidence, or as not assessed when unavailable; this migration leaves the document clean. Malformed optional state is rejected in strict mode and discarded in recovery mode while retaining the result and deriving the automatic outcome from surviving evidence. A valid manual override remains usable if comparison evidence is unavailable.

Schema 1.2 optionally adds `advancedAnalyses` to result metadata. Completed Spolar Record, electrostatics, and protonation analyses are stored as independently versioned JSON objects using stable mode/method IDs and SI-valued `FloatWithError` estimates. Reconstructable input points and discarded Monte Carlo samples are not duplicated. A missing subtype means that analysis has not completed. Desktop and viewer readers restore saved outputs without rerunning calculations; recovery mode may discard one invalid advanced subtype while retaining the parent result. Schema 1.3 adds the per-solution boundary boolean; readers restore it as `false` when opening older packages. Schema 1.4 adds profile-likelihood run diagnostics and the `profile-likelihood` method ID.

Completed protonation payloads retain the existing `bindingEnthalpy` and `protonationChange` fields and schema version. `protonationChange` is the slope of observed binding enthalpy against buffer **ionization** enthalpy: positive means net proton uptake by the binding system, negative means release, per binding event. `bindingEnthalpy` is the buffer-independent intercept at the experimental pH, not fully intrinsic binding enthalpy. Earlier captures already stored this slope with the same sign, despite negated desktop output and misleading buffer-protonation labels. Readers preserve the saved centers, SDs and complete interval endpoints without conversion or recalculation (ITC-194).

Completed electrostatics payloads include the nullable wire field `includeBufferInIonicStrengthCalc`, recording whether buffer contributions were included in the completed ionic-strength calculation. A present `false` is complete metadata. Saved ionic-strength observations and their fitted curve use this policy; eligibility, result columns, and the next calculation independently use preferences captured when the result is constructed, reopened, or updated. Reopening never substitutes the saved plotting policy for that run context.

Restoring electrostatics requires this policy and the required estimates in every non-null component fit (`kd0`, `sensitivity`, `curvature`, `usesCurvature` for ionic strength; `slope`, `intercept`, `referenceX` for the version-2 salt-dependence slope). A null component is a valid unavailable component, including a completed attempt with both components null. An incomplete optional electrostatics object is treated as absent in both strict and recovery reads, without a recovery issue; the parent ITC result and other analyses survive. A normal uncalculated salt analysis remains available where current eligibility permits. Re-saving omits the skipped analysis until recalculation completes. Schema, malformed-value, model, and salt-metadata checks still apply. The buffer-policy wire field remains optional in the current schema.

Electrostatics subtype **version 2** stores the salt-dependence regression `ln(Kd / 1 M) = b + s ln(c_salt / 1 M)`, using the same single salt's recorded formula-unit concentration for monovalent and multivalent salts. No concentration powers, valence scaling, activity correction or inferred buffer/pH-adjustment ions are applied. Repeated entries of one salt are summed; positive mixtures or changing identities disable this component. The outer Salt eligibility/spacing rule is unchanged; this component needs three distinct positive concentrations with usable affinities. Repeated observations remain and zero concentrations are excluded from the logarithmic fit. Original-data estimates, complete intervals, sampling counts and completed settings retain their meaning.

Editing calculation inputs invalidates the affected electrostatics components before writing: their fits are null and sampling counts zero. If neither component retains a current completed attempt, the electrostatics subtype is omitted. Input checks are transient; no additional file fields or changes to existing saved-output restoration are introduced.

Readers accept **version 1** (also the historical default when its version field is absent), preserve its ionic-strength component and run metadata, and omit its obsolete `counterIonReleaseFit` and `counterIonReleaseIterations` (restored as null and zero). Incomplete obsolete slope fields do not prevent restoring an otherwise complete version-1 ionic-strength component. No automatic rescaling or recalculation occurs. Primary fits, other advanced analyses and saved report text are preserved; changed salt evidence is detected by existing interpretation-freshness checks. Opening alone does not write a file. Re-saving writes version 2 with the currently available components; recalculation supplies a new slope when eligible. The existing wire fields and report section ID `counter-ion-release` remain stable, while interpretation evidence uses `salt-dependence-slope` with explicit `xAxis`, `yAxis` and `slopeParameter` definitions. Only this subtype version changes; application and package versions remain unchanged (ITC-204).

The optional `profile` object records confidence level, calibration (`unweighted-f-calibrated-rss`, `weighted-f-calibrated-standardized-rss`, or the legacy `weighted-chi-squared`), `n`, `p`, `q`, `df`, baseline objective, target increment, solver algorithm, weighting, tolerance modifier, the `optimizerToleranceSetting` snapshot, candidate iteration cap, expansion/refinement limits, attempted solver calls, elapsed time, and overall outcome (`none`, `not-run`, `completed`, `partial-failure`, `complete-failure`, or `cancelled`). New weighted profiles use processing-derived injection SDs as unchanged relative weights and estimate the overall residual scale when calibrating the interval. The legacy `weighted-chi-squared` value identifies saved intervals that treated those SDs as fixed observation errors; readers retain that meaning and do not recalculate restored endpoints. Each coordinate records its stable parameter ID, scope (`local` or `shared`), local experiment identity when applicable, primary optimizer index, best value, effective lower/upper bounds, and shape warnings. Its lower and upper side records use stable outcomes (`endpoint-found`, `bound-reached-before-crossing`, `search-exhausted`, `optimizer-failure`, `non-finite-candidate`, `cancelled`, or `primary-minimum-improved`), endpoint/crossing values, evaluation counts, solver-call counts, and side warnings. Missing `profile` metadata in schemas 1.0–1.3 means no profile run is restored; reported endpoint values remain in the ordinary `FloatWithError` lower/upper fields.

## Bootstrap representation

### Injection-bookkeeping provenance

Package schema remains 1.6/project schema 4. Experiments, bootstrap replicate descriptors and historical validity-experiment snapshots optionally store `concentrationMethod` (`microcal`, `exponential`, or `pytc-discrete`) and `heatMethod` (`legacy`, `dumas-simpson`, or `pytc-discrete`). Missing/null concentration metadata means the saved concentration law is unknown. Missing/null heat metadata means historical behavior; it never opts into Dumas or Discrete displacement. Dumas experiment/replicate state requires explicit `exponential` concentration metadata. The `pytc-discrete` concentration and heat methods must occur together. Unknown wire identifiers are rejected. Loading retains stored concentrations without recalculation.

**Discrete displacement** is the UI and implementation name for the method originally labelled pytc. Its stable `pytc-discrete` wire identifiers and numeric preference value `2` are unchanged; renaming requires no file migration or schema change.

Every new solution records its own `heatMethod`, independently of the current experiment or preferences. The exact supported model-schema combinations are:

| Heat method | Ordinary models | Sequential binding |
|---|---:|---:|
| `legacy` (also missing/null) | 1 | 2 |
| `dumas-simpson` | 2 | 3 |
| `pytc-discrete` | 3 | 4 |

A missing heat method with a Dumas/Discrete displacement schema, or another mismatched schema/method combination, is rejected. Older readers consequently reject unsupported fits instead of evaluating them as historical models. Recovery can omit an unsupported fit while retaining usable experimental data where the experiment metadata is understood. This is not a guarantee that older software can read or refit newer-method data correctly.

Bootstrap methods must match their primary model. Replicate concentrations, sampled syringe concentration and segment starts reconstruct the exponential midpoint without mutable cross-injection state. Validity snapshots compare the applied concentration law and heat method as well as numerical inputs, so a historical Exponential-to-Dumas switch invalidates a fit even when concentrations are identical. Legacy snapshots without the additional fields remain readable. A stale saved model may retain a different heat method from its explicitly reprocessed experiment; its invalidity is preserved, not silently refitted. A solution marked valid must match its experiment's heat method; readers and writers reject an inconsistent valid fit.

Discrete displacement heat uses `Qafter - (1-v/V)*Qbefore`, subtracting incoming syringe binding heat for dissociation. Concentrations follow the product of individual `(1-v/V)` shot retentions; they cannot be reconstructed from cumulative volume alone. Segment starts and stored injection concentrations suffice for order-independent evaluation. The method identifier describes bookkeeping only: FT-ITC retains its existing equilibrium solvers, offsets and parameter conventions, including its two-site and dissociation extensions.

`bootstrap.json` declares explicit replicate indices, parameter columns, injection columns, sampled experiment values, a `parameterBoundaryHit` boolean for each replicate, complete sampled model options, tandem segments, and the four matrix paths. Every replicate must contain every declared column.

- parameter values: Float64, replicate × parameter;
- parameter locks: UInt8, replicate × parameter;
- injections: Float64, replicate × (`4 × injection`), ordered as volume, actual cell concentration, actual titrant concentration, ratio;
- injection inclusion: UInt8, replicate × injection.

Each replicate restores to an independent experiment/model/solution. Evaluated curves and confidence-band arrays are not stored; they are regenerated from the versioned native model and captured bootstrap state.

## FTXB matrices

FTXB is little-endian and row-major:

| Offset | Size | Meaning |
| --- | ---: | --- |
| 0 | 4 | ASCII `FTXB` |
| 4 | 1 | format version (`1`) |
| 5 | 1 | scalar type (`1` Float32, `2` Float64, `3` UInt8) |
| 6 | 1 | layout (`1` row-major) |
| 7 | 1 | reserved (`0`) |
| 8 | 4 | signed row count |
| 12 | 4 | signed column count |
| 16 | remaining | row-major scalar values |

Thermogram arrays use three Float32 columns: time, power, and temperature. Baselines use four Float64 columns: value, standard deviation, lower 95%, and upper 95%.

## Compatibility

Writers emit schema 1.6. Readers also accept native 1.0 through 1.5 packages. Schema 1.0 thermogram and corrected-trace matrices contain seven Float32 columns ordered as time, power, temperature, cell/reference temperature difference, shield temperature, ATP, and JFBI; the reader retains only the first three values, translates legacy enum ordinals, ignores redundant corrected traces, and reconstructs normalized state from raw values and baselines, using a persisted corrected peak area when a buffer reference is unavailable. Schema 1.1 normally uses three-column thermograms, but the reader also accepts the seven-column variant emitted by early 1.1 writers and retains its first three values. Schema 1.1 projects load with no persisted advanced-analysis state. Schema 1.2 packages have no persisted parameter-boundary warning state and therefore restore those flags as `false`. Schemas 1.0–1.4 have no persisted mixed content ordering and load experiments before results. Schema 1.5 has no reports collection. Schema 1.6 optionally records the automatic null-model comparison on results. It stores both AICc snapshots, their signed difference when available, an ordinary Offset solution and parameter state, and the captured injection identity, amount, ratio, observed heat, and predicted heat needed for plotting. Stored heat values use joules. Restoring this evidence does not refit. Earlier files have no comparison record and display “Not calculated.” Other schema versions remain unsupported until an explicit migration becomes necessary.
