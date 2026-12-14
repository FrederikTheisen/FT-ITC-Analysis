using System;
using System.Collections.Generic;
using System.Linq;
using AnalysisITC.Core.Analysis;
using AnalysisITC.Core.Utilities;

using AnalysisITC.Core.Application;
using AnalysisITC.Core.Analysis.Models;
using AnalysisITC.Core.Presentation;
using AnalysisITC.Core.Units;
using AnalysisITC.Core.Numerics;

namespace AnalysisITC.Core.Data
{
    public class AnalysisResult : ITCDataContainer
    {
        public GlobalSolution Solution { get; private set; }
        public string OperatorName { get; private set; } = "";
        public DateTime? LastContentChangedUtc { get; private set; }

        public override void MarkModified()
        {
            if (DocumentDirtyTracker.IsRestoringDocument) return;
            var now = DateTime.UtcNow;
            LastContentChangedUtc = LastContentChangedUtc.HasValue && now <= LastContentChangedUtc.Value
                ? LastContentChangedUtc.Value.AddTicks(1) : now;
            base.MarkModified();
        }

        internal void RestoreLastContentChangedUtc(DateTime? value) => LastContentChangedUtc = value.HasValue
            ? value.Value.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : value.Value.ToUniversalTime()
            : (DateTime?)null;
        readonly object presentationLock = new object();
        AnalysisResultPresentationData presentationData;
        long presentationRevision = -1;

        /// <summary>Shared, lazily prepared display data for this result.</summary>
        public AnalysisResultPresentationData PresentationData
        {
            get
            {
                lock (presentationLock)
                {
                    var revision = Solution?.PresentationRevision ?? 0;
                    if (presentationData == null || presentationRevision != revision)
                    {
                        presentationData = new AnalysisResultPresentationData(this, deferMemberPreparation: true);
                        presentationRevision = revision;
                    }
                    return presentationData;
                }
            }
        }
        public GlobalModel Model => Solution.Model;
        public FitInformationCriteria InformationCriteria { get; private set; }
        public NullModelComparison NullComparison { get; private set; }
        public BindingAssessmentState BindingAssessment { get; private set; }
        readonly Dictionary<string, BindingAssessmentState> memberAssessments = new Dictionary<string, BindingAssessmentState>(StringComparer.Ordinal);
        readonly Dictionary<string, NullModelComparison> memberComparisons = new Dictionary<string, NullModelComparison>(StringComparer.Ordinal);
        readonly Dictionary<string, FitInformationCriteria> memberInformationCriteria = new Dictionary<string, FitInformationCriteria>(StringComparer.Ordinal);
        public BindingAssessmentScope AssessmentScope => BindingAssessmentScopes.For(Solution);
        public bool IsIndependentAssessmentCollection => AssessmentScope == BindingAssessmentScope.Independent;
        public BindingAssessmentSummaryOutcome CollectionAssessmentOutcome
        {
            get
            {
                if (!IsIndependentAssessmentCollection)
                    return BindingAssessmentSummary.FromOutcome(BindingAssessment?.EffectiveOutcome
                        ?? BindingAssessmentOutcome.NotAssessed);
                return BindingAssessmentSummary.Aggregate(MemberAssessments.Select(member => member.Assessment?.EffectiveOutcome
                    ?? BindingAssessmentOutcome.NotAssessed));
            }
        }
        public NullModelComparison PooledNullComparison => IsIndependentAssessmentCollection ? NullComparison : null;
        public IReadOnlyList<BindingAssessmentMember> MemberAssessments
        {
            get
            {
                var members = Solution?.Solutions ?? new List<SolutionInterface>();
                return members.Select(member => new BindingAssessmentMember(member,
                    IsIndependentAssessmentCollection
                        ? memberAssessments.TryGetValue(member?.Guid ?? string.Empty, out var assessment)
                            ? assessment : BindingAssessmentState.FromComparison(GetOwnedComparison(member))
                        : BindingAssessment,
                    IsIndependentAssessmentCollection ? GetOwnedComparison(member) : NullComparison)).ToList();
            }
        }
        public event EventHandler BindingAssessmentChanged;
        GlobalModelParameters Options => Model.Parameters;

        public bool IsAdvancedAnalysisAvailable => Model.ModelType == AnalysisITC.Core.Analysis.Models.AnalysisModel.OneSetOfSites;
        public bool IsTemperatureDependenceEnabled { get; private set; } = false;
        public bool IsSpolarRecordAnalysisEnabled => IsAdvancedAnalysisAvailable && IsTemperatureDependenceEnabled;
        public bool IsElectrostaticsAnalysisDependenceEnabled => IsAdvancedAnalysisAvailable
            && string.IsNullOrEmpty(ElectrostaticsAnalysisUnavailableReason);
        public bool IsProtonationAnalysisEnabled { get; private set; } = false;
        public string AdvancedAnalysisUnavailableReason => IsAdvancedAnalysisAvailable
            ? string.Empty
            : "Structuring, protonation, and electrostatics analyses are available only for the one-set-of-sites model.";
        public string TemperatureDependenceUnavailableReason => IsTemperatureDependenceEnabled
            ? string.Empty
            : "Requires a temperature span above the configured minimum.";
        public string SpolarRecordAnalysisUnavailableReason => !IsAdvancedAnalysisAvailable
            ? AdvancedAnalysisUnavailableReason
            : IsTemperatureDependenceEnabled ? string.Empty : "Structuring analysis requires a sufficient temperature span.";
        public string ElectrostaticsAnalysisUnavailableReason => !IsAdvancedAnalysisAvailable
            ? AdvancedAnalysisUnavailableReason
            : ElectrostaticsAnalysisAvailability.GetUnavailableReason(Solution.Solutions, SaltAnalysisMinimumSpan, saltAnalysisIncludesBuffer);
        public string ProtonationAnalysisUnavailableReason => !IsAdvancedAnalysisAvailable
            ? AdvancedAnalysisUnavailableReason
            : protonationAnalysisUnavailableReason;
        string protonationAnalysisUnavailableReason = string.Empty;
        internal string ProtonationAnalysisUnavailableToolTip { get; private set; }
        internal double SaltAnalysisMinimumSpan { get; private set; }
        bool saltAnalysisIncludesBuffer;
        internal bool SaltAnalysisIncludesBuffer => saltAnalysisIncludesBuffer;

        public double GetSaltAnalysisIonicStrength(ExperimentData data)
            => BufferAttribute.GetIonicStrength(data, saltAnalysisIncludesBuffer);

        internal bool CanRestoreElectrostaticsAnalysis => IsAdvancedAnalysisAvailable
            && ElectrostaticsAnalysisAvailability.GetMissingSaltReason(Solution.Solutions).Length == 0;

        internal bool EnsureElectrostaticsAnalysisForRestore()
        {
            if (!CanRestoreElectrostaticsAnalysis)
                return false;
            ElectrostaticsAnalysis ??= new ElectrostaticsAnalysis(this);
            return true;
        }

        public FTSRMethod SpolarRecordAnalysis { get; private set; }
        public ProtonationAnalysis ProtonationAnalysis { get; private set; }
        ElectrostaticsAnalysis electrostaticsAnalysis;
        public ElectrostaticsAnalysis ElectrostaticsAnalysis
        {
            get => electrostaticsAnalysis ?? (IsElectrostaticsAnalysisDependenceEnabled
                ? electrostaticsAnalysis = new ElectrostaticsAnalysis(this) : null);
            private set => electrostaticsAnalysis = value;
        }

        public ConcentrationUnit AppropriateAffinityUnit => GetAppropriateAffinityUnit(ParameterType.Affinity1);

        /// <summary>
        /// Selects a readable concentration unit independently for one reported
        /// affinity column. Sequential affinities can differ by several orders of
        /// magnitude, so using the first step's unit for every step is misleading.
        /// </summary>
        public ConcentrationUnit GetAppropriateAffinityUnit(ParameterType key)
        {
            if (key != ParameterType.ApparentAffinity
                && key.GetProperties().ParentType != ParameterType.Affinity1)
                return AppSettings.DefaultConcentrationUnit;

            var values = Solution?.Solutions?
                .Where(solution => solution?.ReportParameters != null
                    && solution.ReportParameters.ContainsKey(key))
                .Select(solution => Math.Abs(solution.ReportParameters[key].Value))
                .Where(value => !double.IsNaN(value) && !double.IsInfinity(value) && value > 0)
                .ToList() ?? new List<double>();

            return values.Count == 0
                ? AppSettings.DefaultConcentrationUnit
                : ConcentrationUnitAttribute.GetMagnitudeUnitFromConcentration(values.Average());
        }

        public AnalysisResult(GlobalSolution solution)
            : this(solution, captureValiditySnapshot: true)
        {
        }

        public AnalysisResultValiditySnapshot ValiditySnapshot { get; private set; }
        public AnalysisResultValidityReport ValidityReport
        {
            get
            {
                var report = ValiditySnapshot?.Compare(Solution)
                    ?? AnalysisResultValidityReport.Unknown("No validity snapshot is stored for this analysis result.");
                var currentResults = DataManager.Results;
                report = IncludeSkippedUncertaintyStatus(IncludeCompetitorSourceStatus(report, currentResults));

                // Detached results are compared with their own inputs, not an unrelated active document.
                if (!currentResults.Contains(this)) return report;

                var experiments = new HashSet<ExperimentData>(DataManager.Data);
                var missing = (Solution?.Model?.Models ?? new List<Model>())
                    .Select(model => model?.Data)
                    .Where(data => data != null && !experiments.Contains(data))
                    .Distinct()
                    .Select(data => $"Experiment missing: {(string.IsNullOrWhiteSpace(data.Name) ? data.UniqueID : data.Name)}.")
                    .ToArray();
                return missing.Length == 0 ? report
                    : AnalysisResultValidityReport.Invalid(report.Reasons.Concat(missing).Distinct());
            }
        }

        public const string SkippedUncertaintyReason =
            "Uncertainty was not estimated because no binding was detected. Use Update Result to estimate it.";

        /// <summary>
        /// Uncertainty is skipped for fits assessed as no binding. A later manual binding assessment
        /// leaves the result without the uncertainty it now needs, so the result is stale until updated.
        /// </summary>
        internal AnalysisResultValidityReport IncludeSkippedUncertaintyStatus(AnalysisResultValidityReport report)
        {
            static bool Skipped(SolverConvergence convergence) =>
                convergence?.ErrorEstimationOutcome == ErrorEstimationOutcome.SkippedNoBinding;

            var reasons = new List<string>();
            if (IsIndependentAssessmentCollection)
                reasons.AddRange(MemberAssessments
                    .Where(member => Skipped(member.Member?.Convergence)
                        && member.Assessment?.EffectiveOutcome != BindingAssessmentOutcome.NoBindingDetected)
                    .Select(member => (member.Member.Data?.Name ?? member.SolutionName) + ": " + SkippedUncertaintyReason));
            else if (BindingAssessment != null
                && BindingAssessment.EffectiveOutcome != BindingAssessmentOutcome.NoBindingDetected
                && (Skipped(Solution?.Convergence) || Solution?.Solutions?.Any(member => Skipped(member?.Convergence)) == true))
                reasons.Add(SkippedUncertaintyReason);
            if (reasons.Count == 0) return report;

            return report.Status == AnalysisResultValidity.Valid
                ? AnalysisResultValidityReport.PartialInvalid(reasons)
                : new AnalysisResultValidityReport { Status = report.Status, Reasons = report.Reasons.Concat(reasons).ToList() };
        }

        internal AnalysisResultValidityReport IncludeCompetitorSourceStatus(
            AnalysisResultValidityReport report, IReadOnlyList<AnalysisResult> currentResults)
        {
            if (report.Status != AnalysisResultValidity.Valid) return report;
            currentResults ??= Array.Empty<AnalysisResult>();
            var sourceReferences = (Solution?.Model?.Models ?? new List<Model>())
                .Where(model =>
                    (model.ModelOptions.TryGetValue(AttributeKey.PreboundLigandAffinity, out var affinity) && affinity.BoolValue)
                    || (model.ModelOptions.TryGetValue(AttributeKey.PreboundLigandEnthalpy, out var enthalpy) && enthalpy.BoolValue))
                .SelectMany(model => model.Data.Attributes)
                .Where(attribute => attribute.Key == AttributeKey.CompetitorResult
                    && !string.IsNullOrWhiteSpace(attribute.StringValue)
                    && !string.IsNullOrWhiteSpace(attribute.SourceSolutionId))
                .Select(attribute => (attribute.StringValue, attribute.SourceSolutionId))
                .Distinct()
                .ToList();
            var staleSources = sourceReferences
                .Where(reference => currentResults.FirstOrDefault(result => result.UniqueID == reference.StringValue) is AnalysisResult current
                    && current.Solution?.UniqueID != reference.SourceSolutionId)
                .ToList();
            if (staleSources.Count > 0)
                return AnalysisResultValidityReport.Invalid(new[] { "A competitor source Analysis Result has changed since this result was fitted." });
            if (sourceReferences.Any(reference => currentResults.All(result => result.UniqueID != reference.StringValue)))
                report.Reasons.Add("A competitor source Analysis Result is missing; captured values remain available.");
            return report;
        }
        public bool IsValidForCurrentData => ValidityReport.Status == AnalysisResultValidity.Valid;
        /// <summary>Current-data validity reasons and analysis warnings, shared by all presenters.</summary>
        public IReadOnlyList<string> HealthReasons => AnalysisResultHealthReasonFormatter.Format(this);

        /// <summary>
        /// Members whose fit warnings count toward result health. Parameters of members assessed
        /// as no binding are not expected to be meaningful, so their fit warnings are excluded.
        /// </summary>
        public IEnumerable<SolutionInterface> FitWarningMembers => MemberAssessments
            .Where(member => member.Member != null && BindingAssessmentInterpretation.TreatAsBinding(member.Assessment))
            .Select(member => member.Member);

        public AnalysisResultHealth Health
        {
            get
            {
                var validity = ValidityReport.Status;
                if (validity == AnalysisResultValidity.Invalid) return AnalysisResultHealth.Invalid;
                if (validity == AnalysisResultValidity.PartialInvalid) return AnalysisResultHealth.PartialInvalid;
                if (validity == AnalysisResultValidity.Unknown) return AnalysisResultHealth.Unknown;

                var hasAnalysisWarning = FitWarningMembers.Any(solution =>
                    solution.ParameterBoundaryHit
                    || solution.BootstrapParameterBoundaryHit
                    || solution.Convergence?.HasErrorEstimationLimitWarnings == true)
                    || MemberAssessments.Any(member => member.Assessment?.EffectiveOutcome == BindingAssessmentOutcome.Inconclusive);
                return hasAnalysisWarning ? AnalysisResultHealth.Warning : AnalysisResultHealth.Valid;
            }
        }

        public AnalysisResult(GlobalSolution solution, bool captureValiditySnapshot)
        {
            Solution = solution;
            NullComparison = solution?.NullComparison;
            InitializeAssessmentState();
            RefreshInformationCriteria();
            if (captureValiditySnapshot) SetValiditySnapshot(AnalysisResultValiditySnapshot.Capture(solution));
            if (captureValiditySnapshot) OperatorName = CurrentOperator();

            //FileName = solution.Model.Solution.SolutionName;
            Date = DateTime.Now;

            SetFileName(Solution.Solutions[0].SolutionName); // Should save (Global.)Model

            // Generate a descriptive name based on the experiments included in this result.
            // Falls back to the underlying solution name if no discriminating label can be generated.
            var suggested = AnalysisResultNameParser.GenerateSuggestedName(Solution);
            Name = EnsureUniqueName(suggested ?? solution.Model.Solution.SolutionName);


            SetupAnalysisOptions();

            InitializeAnalyses();
        }

        public void SetValiditySnapshot(AnalysisResultValiditySnapshot snapshot)
        {
            ValiditySnapshot = snapshot;
            snapshot?.AttachToMembers(Solution);
        }

        static string CurrentOperator() => (AppSettings.UserName ?? "").Trim();

        internal void RestoreOperatorName(string value) => OperatorName = (value ?? "").Trim();

        internal void RestoreNullComparison(NullModelComparison comparison)
        {
            NullComparison = comparison;
            Solution.NullComparison = comparison;
            if (!IsIndependentAssessmentCollection)
            {
                foreach (var member in Solution.Solutions ?? new List<SolutionInterface>())
                    member.NullComparison = comparison;
                BindingAssessment = BindingAssessmentState.FromComparison(comparison);
            }
            BindingAssessmentChanged?.Invoke(this, EventArgs.Empty);
        }

        void InitializeAssessmentState()
        {
            memberAssessments.Clear();
            memberComparisons.Clear();
            memberInformationCriteria.Clear();
            if (IsIndependentAssessmentCollection)
            {
                BindingAssessment = null;
                foreach (var member in Solution.Solutions)
                {
                    memberComparisons[member.Guid] = member.NullComparison;
                    memberAssessments[member.Guid] = BindingAssessmentState.FromComparison(member.NullComparison);
                }
            }
            else
                BindingAssessment = BindingAssessmentState.FromComparison(NullComparison);
        }

        public BindingAssessmentState GetMemberBindingAssessment(SolutionInterface member)
        {
            EnsureOwnedMember(member);
            if (IsIndependentAssessmentCollection && memberAssessments.TryGetValue(member.Guid, out var state)) return state;
            return IsIndependentAssessmentCollection ? BindingAssessmentState.FromComparison(GetOwnedComparison(member)) : BindingAssessment;
        }

        public NullModelComparison GetMemberNullComparison(SolutionInterface member)
        {
            EnsureOwnedMember(member);
            return IsIndependentAssessmentCollection ? GetOwnedComparison(member) : NullComparison;
        }

        public FitInformationCriteria GetMemberInformationCriteria(SolutionInterface member)
        {
            EnsureOwnedMember(member);
            return memberInformationCriteria.TryGetValue(member.Guid, out var criteria) ? criteria : member.InformationCriteria;
        }

        internal void ClearSavedIndependentMemberEvidence()
        {
            if (!IsIndependentAssessmentCollection) return;
            foreach (var member in Solution.Solutions)
            {
                memberComparisons[member.Guid] = null;
                memberAssessments[member.Guid] = BindingAssessmentState.FromComparison(null);
            }
        }

        internal void RemapMemberSolutionIds(IReadOnlyDictionary<string, string> replacements)
        {
            RemapKeys(memberAssessments, replacements);
            RemapKeys(memberComparisons, replacements);
            RemapKeys(memberInformationCriteria, replacements);
        }

        static void RemapKeys<T>(Dictionary<string, T> values, IReadOnlyDictionary<string, string> replacements)
        {
            var entries = values.ToArray();
            values.Clear();
            foreach (var entry in entries)
                values[replacements.TryGetValue(entry.Key, out var replacement) ? replacement : entry.Key] = entry.Value;
        }

        NullModelComparison GetOwnedComparison(SolutionInterface member)
            => member != null && memberComparisons.TryGetValue(member.Guid, out var comparison)
                ? comparison : member?.NullComparison;

        void EnsureOwnedMember(SolutionInterface member)
        {
            if (member == null || !(Solution?.Solutions ?? new List<SolutionInterface>()).Any(value => value.Guid == member.Guid))
                throw new ArgumentException("The solution member does not belong to this result.", nameof(member));
        }

        public void SetMemberBindingAssessmentOverride(string solutionId, BindingAssessmentOutcome outcome)
        {
            if (!IsIndependentAssessmentCollection) throw new InvalidOperationException("Member assessments are only available for independent collections.");
            if (outcome != BindingAssessmentOutcome.BindingDetected && outcome != BindingAssessmentOutcome.NoBindingDetected)
                throw new ArgumentOutOfRangeException(nameof(outcome));
            if (!memberAssessments.TryGetValue(solutionId ?? string.Empty, out var state))
                throw new ArgumentException("The solution ID does not belong to this result.", nameof(solutionId));
            var updated = state.WithOverride(outcome);
            if (state.ManualOverride == updated.ManualOverride) return;
            memberAssessments[solutionId] = updated;
            MarkModified();
            BindingAssessmentChanged?.Invoke(this, EventArgs.Empty);
        }

        public void UseAutomaticBindingAssessments()
        {
            if (!IsIndependentAssessmentCollection) { UseAutomaticBindingAssessment(); return; }
            var changed = false;
            foreach (var id in memberAssessments.Keys.ToList())
            {
                if (memberAssessments[id].IsManual)
                {
                    memberAssessments[id] = memberAssessments[id].WithOverride(null);
                    changed = true;
                }
            }
            if (!changed) return;
            MarkModified();
            BindingAssessmentChanged?.Invoke(this, EventArgs.Empty);
        }

        internal void RestoreMemberAssessment(string solutionId, BindingAssessmentState assessment)
        {
            if (!IsIndependentAssessmentCollection || !(Solution?.Solutions ?? new List<SolutionInterface>()).Any(member => member.Guid == solutionId))
                return;
            memberComparisons.TryGetValue(solutionId, out var comparison);
            memberAssessments[solutionId] = assessment ?? BindingAssessmentState.FromComparison(comparison);
        }

        internal void RestoreMemberComparison(string solutionId, NullModelComparison comparison)
        {
            var member = (Solution?.Solutions ?? new List<SolutionInterface>()).FirstOrDefault(value => value.Guid == solutionId);
            if (member == null) return;
            memberComparisons[solutionId] = comparison;
            memberInformationCriteria[solutionId] = comparison?.BindingInformationCriteria;
            memberAssessments[solutionId] = BindingAssessmentState.FromComparison(comparison);
        }

        internal void RestoreMemberComparisonAndAssessment(string solutionId, NullModelComparison comparison,
            BindingAssessmentState assessment)
        {
            if (!IsIndependentAssessmentCollection || !(Solution?.Solutions ?? new List<SolutionInterface>()).Any(member => member.Guid == solutionId))
                return;
            memberComparisons[solutionId] = comparison;
            memberInformationCriteria[solutionId] = comparison?.BindingInformationCriteria;
            memberAssessments[solutionId] = assessment ?? BindingAssessmentState.FromComparison(comparison);
        }

        public void SetBindingAssessmentOverride(BindingAssessmentOutcome outcome)
        {
            if (IsIndependentAssessmentCollection) throw new InvalidOperationException("Use a member assessment override for an independent collection.");
            if (outcome != BindingAssessmentOutcome.BindingDetected
                && outcome != BindingAssessmentOutcome.NoBindingDetected)
                throw new ArgumentOutOfRangeException(nameof(outcome), "Only binding detected and no binding detected can be selected manually.");
            SetBindingAssessment(BindingAssessment.WithOverride(outcome));
        }

        public void UseAutomaticBindingAssessment()
        {
            if (IsIndependentAssessmentCollection) { UseAutomaticBindingAssessments(); return; }
            SetBindingAssessment(BindingAssessment.WithOverride(null));
        }

        void SetBindingAssessment(BindingAssessmentState state)
        {
            if (BindingAssessment.AutomaticOutcome == state.AutomaticOutcome
                && BindingAssessment.AutomaticRuleId == state.AutomaticRuleId
                && BindingAssessment.ManualOverride == state.ManualOverride) return;
            BindingAssessment = state;
            MarkModified();
            BindingAssessmentChanged?.Invoke(this, EventArgs.Empty);
        }

        internal void RestoreBindingAssessment(BindingAssessmentState assessment)
        {
            BindingAssessment = assessment ?? BindingAssessmentState.FromComparison(NullComparison);
            BindingAssessmentChanged?.Invoke(this, EventArgs.Empty);
        }

        public void UpdateSolution(GlobalSolution solution)
        {
            if (solution == null) throw new ArgumentNullException(nameof(solution));

            lock (presentationLock)
            {
                // Manual assessments are user decisions and survive refits of the same experiments.
                var wasIndependent = IsIndependentAssessmentCollection;
                var resultOverride = wasIndependent ? null : BindingAssessment?.ManualOverride;
                var memberOverrides = wasIndependent
                    ? MemberAssessments
                        .Where(member => member.Assessment?.ManualOverride != null && member.Member?.Data?.UniqueID != null)
                        .GroupBy(member => member.Member.Data.UniqueID)
                        .ToDictionary(group => group.Key, group => group.First().Assessment.ManualOverride)
                    : new Dictionary<string, BindingAssessmentOutcome?>();

                presentationData = null;
                presentationRevision = -1;
                Solution = solution;
                OperatorName = CurrentOperator();
                NullComparison = solution.NullComparison;
                InitializeAssessmentState();

                if (IsIndependentAssessmentCollection == wasIndependent)
                {
                    if (!wasIndependent && resultOverride.HasValue)
                        BindingAssessment = BindingAssessment.WithOverride(resultOverride);
                    foreach (var member in wasIndependent ? Solution.Solutions : new List<SolutionInterface>())
                        if (member?.Data?.UniqueID != null && memberOverrides.TryGetValue(member.Data.UniqueID, out var manual)
                            && memberAssessments.TryGetValue(member.Guid, out var state))
                            memberAssessments[member.Guid] = state.WithOverride(manual);
                }
            }
            RefreshInformationCriteria();
            Date = DateTime.Now;
            SetValiditySnapshot(AnalysisResultValiditySnapshot.Capture(solution));

            IsTemperatureDependenceEnabled = false;
            IsProtonationAnalysisEnabled = false;
            SpolarRecordAnalysis = null;
            ProtonationAnalysis = null;
            ElectrostaticsAnalysis = null;

            SetupAnalysisOptions();
            InitializeAnalyses();
            MarkModified();
            BindingAssessmentChanged?.Invoke(this, EventArgs.Empty);
        }

        void RefreshInformationCriteria()
        {
            InformationCriteria = FitInformationCriteriaCalculator.Calculate(Solution);

            var members = Solution?.Solutions ?? new List<SolutionInterface>();
            memberInformationCriteria.Clear();
            foreach (var member in members)
                member?.SetInformationCriteria(null);

            if (Solution?.Model?.ShouldFitIndividually != true)
                return;

            foreach (var member in members)
            {
                if (member != null)
                {
                    var criteria = FitInformationCriteriaCalculator.Calculate(member, Solution.UseWeightedFitting);
                    member.SetInformationCriteria(criteria);
                    memberInformationCriteria[member.Guid] = criteria;
                }
            }
        }

        void SetupAnalysisOptions()
        {
            // Check temperature variation is great enough
            IsTemperatureDependenceEnabled = (GetMaximumTemperature() - GetMinimumTemperature()) > AppSettings.MinimumTemperatureSpanForFitting;

            SaltAnalysisMinimumSpan = AppSettings.MinimumIonSpanForFitting;
            saltAnalysisIncludesBuffer = AppSettings.IncludeBufferInIonicStrengthCalc;

            protonationAnalysisUnavailableReason = ProtonationAnalysisAvailability.GetUnavailableReason(Solution.Solutions, out var protonationTooltip);
            ProtonationAnalysisUnavailableToolTip = protonationTooltip;
            IsProtonationAnalysisEnabled = IsAdvancedAnalysisAvailable && string.IsNullOrEmpty(protonationAnalysisUnavailableReason);
        }

        void InitializeAnalyses()
        {
            if (IsSpolarRecordAnalysisEnabled) SpolarRecordAnalysis = new FTSRMethod(this);
            if (IsProtonationAnalysisEnabled) ProtonationAnalysis = new ProtonationAnalysis(this);
            if (IsElectrostaticsAnalysisDependenceEnabled) ElectrostaticsAnalysis = new ElectrostaticsAnalysis(this);
        }

        /// <summary>
        /// Result string for the list view cell
        /// </summary>
        /// <returns></returns>
        public string GetResultString()
        {
            string s = GetFitDescription() + Environment.NewLine;
            if (Options.Constraints.All(con => con.Value == VariableConstraint.None)) s += "All variables unconstrained" + Environment.NewLine;
            else
            {
                foreach (var con in DisplayConstraints())
                {
                    if (con.Value != VariableConstraint.None)
                    {
                        s += ConstraintDisplayName(con.Key, includeSlot: false) + ": ";

                        s += ConstraintPresentation.Description(con.Key, con.Value) + Environment.NewLine;
                    }
                }
            }

            var enthalpySlots = ThermodynamicParameterSlots.All
                .Where(slot => Solution.TemperatureDependence.ContainsKey(slot.Enthalpy)
                    || Solution.IndividualModelReportParameters.Contains(slot.Enthalpy))
                .ToList();
            var enthalpyValues = enthalpySlots
                .Select(slot => Solution.GetStandardParameterValue(slot.Enthalpy));
            var enthalpyUnit = EnergyUnitResolver.Resolve(AppSettings.EnergyUnitFamily, enthalpyValues);
            FloatWithError HeatCapacity(ThermodynamicParameterSlot slot) =>
                Model.Parameters.GetConstraintForParameter(slot.Affinity) == VariableConstraint.ThermodynamicallyLinked
                    ? new AnalysisResultAggregateSummaryCalculator(this).EvaluateHeatCapacity(slot).Value
                    : Solution.TemperatureDependence[slot.Enthalpy].Slope;
            var heatCapacityUnit = EnergyUnitResolver.Resolve(
                AppSettings.EnergyUnitFamily,
                enthalpySlots
                    .Where(slot => Solution.TemperatureDependence.ContainsKey(slot.Enthalpy))
                    .Select(slot => HeatCapacity(slot).Value));
            foreach (var slot in enthalpySlots)
            {
                var suffix = enthalpySlots.Count > 1 ? slot.Index.ToString() : string.Empty;
                s += (Model.TemperatureDependenceExposed ? $"∆H{suffix}° = " : $"∆H{suffix} = ");
                s += new Energy(Solution.GetStandardParameterValue(slot.Enthalpy)).ToFormattedString(enthalpyUnit, permole: true) + Environment.NewLine;
                if (Model.TemperatureDependenceExposed && Solution.TemperatureDependence.TryGetValue(slot.Enthalpy, out var dependence))
                    s += $"∆Cₚ{suffix} = " + new Energy(HeatCapacity(slot)).ToFormattedString(heatCapacityUnit, permole: true, perK: true) + Environment.NewLine;
            }

            return s.Trim();
        }

        public string GetListDescriptionString()
        {
            var modelName = Solution.SolutionName;
            var rmsd = Solution.UnweightedRmsd.ToString("G3");

            var line1 = GetFitDescription();
            var line2 = $"{modelName}; RMSD {rmsd}";
            var line3 = GetConstraintSummary();

            return string.Join(Environment.NewLine, line1, line2, line3);
        }

        string GetFitDescription()
        {
            var experimentCount = Solution.Solutions.Count;
            if (experimentCount == 1)
            {
                var experimentName = Solution.Solutions[0]?.Data?.Name;
                if (!string.IsNullOrWhiteSpace(experimentName))
                    return $"Fit of {experimentName}";
            }

            return "Fit of " + experimentCount + " experiment" + (experimentCount == 1 ? "" : "s");
        }

        string GetConstraintSummary()
        {
            string constraints = "";

            if (Options.Constraints.All(con => con.Value == VariableConstraint.None)) constraints += "All variables unconstrained";
            else
            {
                var constraintsToDisplay = DisplayConstraints().ToList();
                var keys = constraintsToDisplay.Select(item => item.Key).ToList();
                foreach (var con in constraintsToDisplay)
                {
                    if (con.Value != VariableConstraint.None)
                    {
                        var includeSlot = Model.ModelType != AnalysisModel.SequentialBindingSites
                            && ThermodynamicParameterSlots.FamilyMemberCount(keys, con.Key) > 1;
                        constraints += ConstraintDisplayName(con.Key, includeSlot) + ": ";

                        constraints += ConstraintPresentation.Description(con.Key, con.Value) + Environment.NewLine;
                    }
                }
            }

            return constraints.Trim();
        }

        List<string> GetListFitOptionSummary()
        {
            var items = new List<string>
            {
                Solution.UseWeightedFitting ? "weighted inj errors" : "unweighted",
                GetListErrorEstimationSummary(),
                $"{Model.NumberOfParameters} fitted pars",
            };

            return items.Where(item => !string.IsNullOrWhiteSpace(item)).ToList();
        }

        string GetListErrorEstimationSummary()
        {
            if (Solution.ErrorEstimationMethod == ErrorEstimationMethod.None) return "no error estimation";

            var method = Solution.ErrorEstimationMethod switch
            {
                ErrorEstimationMethod.BootstrapResiduals => "bootstrap",
                ErrorEstimationMethod.LeaveOneOut => "leave-one-out",
                ErrorEstimationMethod.ProfileLikelihood => "profile likelihood",
                _ => Solution.ErrorEstimationMethod.Description(),
            };

            return Solution.ErrorEstimationMethod == ErrorEstimationMethod.BootstrapResiduals
                ? $"{method} x {Solution.BootstrapIterations}"
                : method;
        }

        static string GetListConstraintName(VariableConstraint constraint)
        {
            return constraint switch
            {
                VariableConstraint.SameForAll => "shared",
                VariableConstraint.TemperatureDependent => "temp-dependent",
                VariableConstraint.ThermodynamicallyLinked => "thermodynamically linked",
                _ => constraint.GetEnumDescription(),
            };
        }

        static string GetListParameterName(ParameterType key)
        {
            if (ThermodynamicParameterSlots.TryResolve(key, out var slot, out var family))
            {
                var suffix = slot.Index == 1 ? string.Empty : slot.Index.ToString();
                return family switch
                {
                    ThermodynamicParameterFamily.Enthalpy => MarkdownStrings.Enthalpy + suffix,
                    ThermodynamicParameterFamily.Affinity => MarkdownStrings.DissociationConstant + (slot.Index == 1 ? string.Empty : "{," + slot.Index + "}"),
                    ThermodynamicParameterFamily.Gibbs => "dG" + suffix,
                    ThermodynamicParameterFamily.EntropyContribution => "-TdS" + suffix,
                    ThermodynamicParameterFamily.HeatCapacity => "dCp" + suffix,
                    _ => key.GetProperties().Name,
                };
            }

            return key switch
            {
                ParameterType.Nvalue1 => "N",
                ParameterType.Nvalue2 => "N{2}",
                _ => key.GetProperties().Name,
            };
        }

        IEnumerable<KeyValuePair<ParameterType, VariableConstraint>> DisplayConstraints()
        {
            var constraints = Options.Constraints.Where(item => item.Value != VariableConstraint.None);
            if (Model.ModelType != AnalysisModel.SequentialBindingSites) return constraints;

            return constraints
                .GroupBy(item => ThermodynamicParameterSlots.TryResolve(item.Key, out _, out var family)
                    ? "thermodynamic:" + family
                    : "parameter:" + item.Key)
                .Select(group => group.First());
        }

        static string ConstraintDisplayName(ParameterType key, bool includeSlot)
        {
            if (!ThermodynamicParameterSlots.TryResolve(key, out var slot, out var family))
            {
                if (key == ParameterType.Nvalue1) return "N-value";
                if (key == ParameterType.Nvalue2) return "N-value2";
                return key.GetProperties().Description;
            }

            var name = family == ThermodynamicParameterFamily.Enthalpy ? "Enthalpy"
                : family == ThermodynamicParameterFamily.Affinity || family == ThermodynamicParameterFamily.Gibbs ? "Affinity"
                : key.GetProperties().Description;
            return includeSlot ? name + slot.Index : name;
        }

        string EnsureUniqueName(string name)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(name)) return name;

                var existing = DataManager.Results
                    .Where(r => r != null && r != this && !string.IsNullOrWhiteSpace(r.Name))
                    .Select(r => r.Name);
                var existingNames = new HashSet<string>(existing);

                if (!existingNames.Contains(name)) return name;

                int i = 2;
                while (existingNames.Contains($"{name} ({i})")) i++;
                return $"{name} ({i})";
            }
            catch
            {
                return name;
            }
        }

        public double GetMinimumTemperature() => Solution.Solutions.Min(s => s.Temp);

        public double GetMaximumTemperature() => Solution.Solutions.Max(s => s.Temp);

        public double[] GetMinMaxIonicStrength()
        {
            var list = Solution.Solutions.Select(sol => BufferAttribute.GetIonicStrength(sol.Data));
            return new double[2] { list.Min(), list.Max() };
        }

        public double GetMaximumParameter()
        {
            double max = double.MinValue;

            foreach (var sol in Solution.Solutions)
            {
                var list = sol.DependenciesToReport;
                foreach (var par in list)
                {
                    var val = par.Item2(sol);

                    if (val > max) max = val;
                }
            }

            return max;
        }

        public double GetMinimumParameter()
        {
            double min = double.MaxValue;

            foreach (var sol in Solution.Solutions)
            {
                var list = sol.DependenciesToReport;
                foreach (var par in list)
                {
                    var val = par.Item2(sol);

                    if (val < min) min = val;
                }
            }

            return min;
        }

        public List<Tuple<string, string>> GetParameterEvaluationList()
        {
            return AnalysisResultParameterEvaluator.EvaluateDefaultList(this);
        }
    }
}
