using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using AppKit;
using Foundation;

using AnalysisITC.Core;
using AnalysisITC.Core.Analysis;
using AnalysisITC.Core.Analysis.Models;
using AnalysisITC.Core.Application;
using AnalysisITC.Core.Data;
using AnalysisITC.Core.DataReaders;
using AnalysisITC.Core.Export;
using AnalysisITC.Core.Presentation;
using AnalysisITC.Core.Processing;
using AnalysisITC.Core.Units;
using AnalysisITC.Core.Utilities;
using AnalysisITC.Core.Interpretation;

namespace AnalysisITC
{
    public sealed partial class MacGeneralPreferencesViewController : MacPreferencesPaneController
    {
        static readonly int[] AutoSaveIntervalValues = { 1, 2, 5, 10, 20, 30 };

        int loadedAutoSaveInterval;
        bool autoSaveIntervalChanged;

        public MacGeneralPreferencesViewController(IntPtr handle) : base(handle) { }

        internal override int PaneIndex => 0;

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            PopulatePopup(EnergyUnitPopup,
                new[] { EnergyUnitFamily.Joules, EnergyUnitFamily.Calories },
                value => value == EnergyUnitFamily.Joules
                    ? "Joule"
                    : "Calories");
            PopulatePopup(ConcentrationUnitPopup, EnumValues<ConcentrationUnit>(),
                value => value.GetProperties().Name);
            PopulatePopup(TemperatureUnitPopup, EnumValues<TemperatureUnit>(), value => value switch
            {
                TemperatureUnit.Celsius => AnalysisResultExportPresentation.CelsiusLabel,
                TemperatureUnit.Kelvin => AnalysisResultExportPresentation.KelvinLabel,
                _ => value.ToString(),
            });
            TemperatureUnitPopup.ToolTip = AnalysisResultExportPresentation.DefaultTemperatureUnitToolTip;
            PopulatePopup(NumberPrecisionPopup, EnumValues<NumberPrecision>(), FriendlyName);
            NumberPrecisionPopup.ToolTip = "Controls how displayed values are rounded. Values of magnitude 10¹⁰ or more use scientific notation with up to six significant digits, and infinite interval bounds show as ∞. This changes presentation only.";
            PopulatePopup(UncertaintyPopup, EnumValues<UncertaintyDisplayStyle>(), UncertaintyDisplayPresentation.StyleLabel);
            UncertaintyPopup.ToolTip = UncertaintyDisplayPresentation.StyleTooltip;
            SummaryUncertaintyLabel.StringValue = UncertaintyDisplayPresentation.SummaryLabel;
            PopulatePopup(SummaryUncertaintyPopup, EnumValues<SummaryUncertaintyMode>(), value =>
                value == SummaryUncertaintyMode.ReplicateSpread
                    ? UncertaintyDisplayPresentation.ReplicateSpreadLabel
                    : UncertaintyDisplayPresentation.MeanLabel);
            SummaryUncertaintyPopup.ToolTip = UncertaintyDisplayPresentation.SummaryTooltip;
            SummaryUncertaintyPopup.SetValueForKey(new NSString(UncertaintyDisplayPresentation.SummaryLabel),
                new NSString("accessibilityLabel"));
            PopulatePopup(InstrumentPopup, ITCInstrumentAttribute.GetITCInstruments().ToArray(),
                value => value.GetProperties().Name);
            ConfigureDiscreteSlider(AutoSaveIntervalSlider, AutoSaveIntervalValues.Length);
            UpdateAutoSaveControls();
            UpdateTraceabilityControls();
        }

        internal override void LoadState(PreferencesState state)
        {
            SelectPopup(EnergyUnitPopup, state.EnergyUnitFamily);
            SelectPopup(ConcentrationUnitPopup, state.DefaultConcentrationUnit);
            SelectPopup(TemperatureUnitPopup, state.DefaultTemperatureUnit);
            SelectPopup(NumberPrecisionPopup, state.NumberPrecision);
            SelectPopup(UncertaintyPopup, state.UncertaintyDisplayStyle);
            SelectPopup(SummaryUncertaintyPopup, state.SummaryUncertaintyMode);
            SelectPopup(InstrumentPopup, state.DefaultDesignerInstrument);
            ReferenceTemperatureField.StringValue = Format(state.ReferenceTemperature);
            MinimumTemperatureSpanField.StringValue = Format(state.MinimumTemperatureSpanForFitting);
            MinimumIonSpanField.StringValue = Format(state.MinimumIonSpanForFitting * 1000);
            MinimumIonSpanField.ToolTip = ElectrostaticsAnalysisAvailability.MinimumSpanToolTip;
            Set(IncludeBufferCheck, state.IncludeBufferInIonicStrengthCalc);
            Set(OnlineChecksCheck, state.PerformOnlineChecksOnLaunch);
            OnlineChecksCheck.Title = LaunchStatisticsPresentation.SettingLabel;
            OnlineChecksCheck.ToolTip = LaunchStatisticsPresentation.SettingToolTip;
            Set(ConfirmDeleteCheck, state.ConfirmRemoveDelete);
            ReportAuthorField.StringValue = state.UserName ?? "";
            ReportAuthorField.ToolTip = TraceabilityPresentation.UserNameToolTip;
            TraceabilitySectionLabel.StringValue = TraceabilityPresentation.SectionHeader;
            TraceabilityModeDescription.StringValue = TraceabilityPresentation.ModeExplanation;
            UserNameLabel.StringValue = TraceabilityPresentation.UserNameLabel;
            UserNameDescription.StringValue = TraceabilityPresentation.UserNameDescription;
            TraceabilityModeCheck.Title = TraceabilityPresentation.ModeLabel;
            Set(TraceabilityModeCheck, state.TraceabilityModeEnabled);
            Set(ConfirmUserAtStartupCheck, state.ConfirmUserAtStartup);
            Set(PromptForIdentifiersCheck, state.PromptForIdentifiersOnImport);
            ConfirmUserAtStartupCheck.Title = TraceabilityPresentation.ConfirmUserAtStartupLabel;
            PromptForIdentifiersCheck.Title = TraceabilityPresentation.ImportIdentifiersLabel;
            TraceabilityModeCheck.ToolTip = TraceabilityPresentation.ModeToolTip;
            ConfirmUserAtStartupCheck.ToolTip = TraceabilityPresentation.ConfirmUserAtStartupToolTip;
            PromptForIdentifiersCheck.ToolTip = TraceabilityPresentation.ImportIdentifiersToolTip;
            Set(AutoSaveEnabledCheck, state.AutoSaveEnabled);
            loadedAutoSaveInterval = state.AutoSaveIntervalMinutes;
            autoSaveIntervalChanged = false;
            AutoSaveIntervalSlider.DoubleValue = NearestIndex(AutoSaveIntervalValues, loadedAutoSaveInterval);
            UpdateAutoSaveIntervalLabel();
            AutoSaveLimitField.IntValue = state.AutoSaveFileLimit;
            Set(RecoveryPromptCheck, state.PromptForAutoSaveRecovery);
            UpdateAutoSaveControls();
            UpdateTraceabilityControls();
        }

        internal override bool TryUpdateState(PreferencesState state, out PreferencesValidationError error)
        {
            if (!ReadDoublePreservingUnchanged(ReferenceTemperatureField, "reference temperature",
                state.ReferenceTemperature, state.ReferenceTemperature, -273.15, 500,
                out var referenceTemperature, out error)) return false;
            if (!ReadDoublePreservingUnchanged(MinimumTemperatureSpanField, "minimum temperature span",
                state.MinimumTemperatureSpanForFitting, state.MinimumTemperatureSpanForFitting, 0, null,
                out var minimumTemperatureSpan, out error)) return false;
            if (!ReadDoublePreservingUnchanged(MinimumIonSpanField, "minimum ionic-strength span",
                state.MinimumIonSpanForFitting, state.MinimumIonSpanForFitting * 1000, 0, null,
                out var minimumIonSpan, out error)) return false;
            if (!ReadInt(AutoSaveLimitField, "autosave file limit", 1, 100,
                out var autoSaveLimit, out error)) return false;
            if (!PreferencesState.TryValidateTraceability(IsOn(TraceabilityModeCheck), ReportAuthorField.StringValue, out var traceabilityError))
            {
                error = new PreferencesValidationError(traceabilityError, ReportAuthorField);
                return false;
            }

            state.EnergyUnitFamily = PopupValue<EnergyUnitFamily>(EnergyUnitPopup);
            state.DefaultConcentrationUnit = PopupValue<ConcentrationUnit>(ConcentrationUnitPopup);
            state.DefaultTemperatureUnit = PopupValue<TemperatureUnit>(TemperatureUnitPopup);
            state.NumberPrecision = PopupValue<NumberPrecision>(NumberPrecisionPopup);
            state.UncertaintyDisplayStyle = PopupValue<UncertaintyDisplayStyle>(UncertaintyPopup);
            state.SummaryUncertaintyMode = PopupValue<SummaryUncertaintyMode>(SummaryUncertaintyPopup);
            state.DefaultDesignerInstrument = PopupValue<ITCInstrument>(InstrumentPopup);
            state.ReferenceTemperature = referenceTemperature;
            state.MinimumTemperatureSpanForFitting = minimumTemperatureSpan;
            if (!string.Equals(MinimumIonSpanField.StringValue,
                Format(state.MinimumIonSpanForFitting * 1000), StringComparison.Ordinal))
                state.MinimumIonSpanForFitting = minimumIonSpan / 1000;
            state.IncludeBufferInIonicStrengthCalc = IsOn(IncludeBufferCheck);
            state.PerformOnlineChecksOnLaunch = IsOn(OnlineChecksCheck);
            state.ConfirmRemoveDelete = IsOn(ConfirmDeleteCheck);
            state.UserName = ReportAuthorField.StringValue ?? "";
            state.TraceabilityModeEnabled = IsOn(TraceabilityModeCheck);
            state.ConfirmUserAtStartup = IsOn(ConfirmUserAtStartupCheck);
            state.PromptForIdentifiersOnImport = IsOn(PromptForIdentifiersCheck);
            state.AutoSaveEnabled = IsOn(AutoSaveEnabledCheck);
            state.AutoSaveIntervalMinutes = autoSaveIntervalChanged
                ? AutoSaveIntervalValues[SliderIndex(AutoSaveIntervalSlider, AutoSaveIntervalValues.Length)]
                : loadedAutoSaveInterval;
            state.AutoSaveFileLimit = autoSaveLimit;
            state.PromptForAutoSaveRecovery = IsOn(RecoveryPromptCheck);
            error = null;
            return true;
        }

        partial void AutoSaveEnabledChanged(NSObject sender) => UpdateAutoSaveControls();

        partial void TraceabilityModeChanged(NSObject sender) => UpdateTraceabilityControls();

        void UpdateTraceabilityControls()
        {
            if (TraceabilityModeCheck == null) return;
            ConfirmUserAtStartupCheck.Enabled = IsOn(TraceabilityModeCheck);
            PromptForIdentifiersCheck.Enabled = IsOn(TraceabilityModeCheck);
        }

        partial void AutoSaveIntervalChanged(NSObject sender)
        {
            autoSaveIntervalChanged = true;
            UpdateAutoSaveIntervalLabel();
        }

        partial void OpenAutoSaveFolder(NSObject sender)
        {
            try
            {
                Directory.CreateDirectory(AutoSaveManager.Shared.AutoSaveDirectory);
                AppDelegate.OpenAutoSaveFolder();
                Coordinator?.SetCurrentStatus("", false);
            }
            catch (Exception ex)
            {
                Coordinator?.SetCurrentStatus(ex.Message, true);
            }
        }

        void UpdateAutoSaveControls()
        {
            if (AutoSaveEnabledCheck == null) return;
            var enabled = IsOn(AutoSaveEnabledCheck);
            AutoSaveIntervalSlider.Enabled = enabled;
            AutoSaveIntervalValueLabel.Enabled = enabled;
            AutoSaveLimitField.Enabled = enabled;
            RecoveryPromptCheck.Enabled = enabled;
        }

        void UpdateAutoSaveIntervalLabel()
        {
            var value = autoSaveIntervalChanged
                ? AutoSaveIntervalValues[SliderIndex(AutoSaveIntervalSlider, AutoSaveIntervalValues.Length)]
                : loadedAutoSaveInterval;
            AutoSaveIntervalValueLabel.StringValue = $"{value} min";
        }

    }

    public sealed partial class MacInterpretationPreferencesViewController : MacPreferencesPaneController
    {
        InterpretationOperatorOptionsResponse interpretationOptions;
        InterpretationAccountResponse interpretationAccount;
        DateTime? interpretationAccountFetchedAtUtc;
        CancellationTokenSource accountRefreshCancellation;
        CancellationTokenSource publicOptionsCancellation;
        CancellationTokenSource interpretationLifetime = new CancellationTokenSource();
        int interpretationGeneration;
        bool interpretationPaneActive = true;
        readonly System.Collections.Generic.HashSet<Task> interpretationTasks = new();
        readonly object interpretationTasksLock = new();
        bool loadingInterpretationState;
        bool interpretationAccessVerified;
        string verifiedInterpretationAccessCode = "";
        NSPopUpButton InterpretationProviderPopup;
        string selectedInterpretationProvider = AppSettings.InterpretationProvider;
        bool populatingProviders;
        NSPopUpButton InterpretationGuidancePopup;
        NSStackView InterpretationGuidanceRow;
        NSLayoutConstraint interpretationAccountInfoHeight;

        public MacInterpretationPreferencesViewController(IntPtr handle) : base(handle) { }

        internal override int PaneIndex => 4;

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            CreateInterpretationGuidanceControl();
            CreateInterpretationProviderControl();
            ConfigureInterpretationEvaluationControls();
            InterpretationAccessDetailsLabel.Cell.Wraps = true;
            InterpretationAccessDetailsLabel.Cell.UsesSingleLineMode = false;
            InterpretationAccessDetailsLabel.AccessibilityLabel = "Automated interpretation account details";
            InterpretationOperatorCodeField.HorizontalContentSizeConstraintActive = false;
            InterpretationOperatorCodeField.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            RegisterInterpretationButton.SetValueForKey(
                new NSString("Register for Automated Interpretation…"), new NSString("accessibilityLabel"));
            InterpretationAccessLabel.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            InterpretationAccessDetailsLabel.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            interpretationAccountInfoHeight = InterpretationAccessDetailsLabel.Constraints.FirstOrDefault(c => c.FirstAttribute == NSLayoutAttribute.Height);
        }

        public override void ViewWillDisappear()
        {
            interpretationPaneActive = false;
            CancelInterpretationOperations();
            VerifyInterpretationAccessButton.Enabled = true;
            base.ViewWillDisappear();
        }

        public override void ViewWillAppear()
        {
            base.ViewWillAppear();
            interpretationPaneActive = true;
            if (interpretationOptions != null && !string.IsNullOrWhiteSpace(InterpretationOperatorCodeField.StringValue))
                TrackInterpretationOperation(RefreshInterpretationAccountAsync(InterpretationOperatorCodeField.StringValue));
            else if (string.IsNullOrWhiteSpace(InterpretationOperatorCodeField.StringValue))
                TrackInterpretationOperation(RefreshPublicInterpretationOptionsAsync());
        }

        internal override void LoadState(PreferencesState state)
        {
            interpretationPaneActive = true;
            CancelInterpretationOperations();
            VerifyInterpretationAccessButton.Enabled = true;
            loadingInterpretationState = true;
            selectedInterpretationProvider = state.InterpretationProvider;
            InterpretationOperatorCodeField.StringValue = NormalizeInterpretationAccessCode(state.InterpretationOperatorCode);
            interpretationOptions = null;
            interpretationAccount = null;
            interpretationAccountFetchedAtUtc = null;
            interpretationAccessVerified = false;
            verifiedInterpretationAccessCode = "";
            if (state.TryGetInterpretationAccessOptions(out var cached))
            {
                interpretationOptions = cached;
                interpretationAccessVerified = true;
                verifiedInterpretationAccessCode = InterpretationOperatorCodeField.StringValue ?? "";
                selectedInterpretationProvider = state.InterpretationProvider;
                PopulateInterpretationChoices(state.InterpretationGenerationPreset,state.InterpretationEvaluationModel,state.InterpretationEvaluationReasoningEffort,state.InterpretationEvaluationGuidanceVariant);
                InterpretationAccessLabel.StringValue = "Access: Verified (cached)";
                if (state.TryGetInterpretationAccount(out var cachedAccount, out var fetchedAtUtc))
                {
                    interpretationAccount = cachedAccount;
                    interpretationAccountFetchedAtUtc = fetchedAtUtc;
                }
                UpdateInterpretationAccountSummary(cached: interpretationAccount != null);
            }
            else
            {
                SetPopupText(InterpretationModelPopup, state.InterpretationEvaluationModel);
                SetPopupText(InterpretationReasoningPopup, InterpretationProviderPresentation.ReasoningLabel(state.InterpretationEvaluationReasoningEffort));
                InterpretationAccessLabel.StringValue = "Access: Not verified";
                UpdateInterpretationAccountSummary(cached: false);
            }
            loadingInterpretationState = false;
            UpdateInterpretationControlVisibility();
            if (interpretationOptions != null && !string.IsNullOrWhiteSpace(InterpretationOperatorCodeField.StringValue))
                TrackInterpretationOperation(RefreshInterpretationAccountAsync(InterpretationOperatorCodeField.StringValue));
            else if (string.IsNullOrWhiteSpace(InterpretationOperatorCodeField.StringValue)) TrackInterpretationOperation(RefreshPublicInterpretationOptionsAsync());
        }

        internal override bool TryUpdateState(PreferencesState state, out PreferencesValidationError error)
        {
            state.InterpretationOperatorCode = NormalizeInterpretationAccessCode(InterpretationOperatorCodeField.StringValue);
            state.InterpretationProvider = selectedInterpretationProvider;
            state.InterpretationEvaluationModel = InterpretationModelPopup.TitleOfSelectedItem ?? "";
            state.InterpretationEvaluationReasoningEffort = InterpretationProviderPresentation.ReasoningValue(InterpretationReasoningPopup.TitleOfSelectedItem ?? "");
            state.InterpretationEvaluationGuidanceVariant = interpretationOptions?.GuidanceVariants
                .FirstOrDefault(x => x.DisplayName == InterpretationGuidancePopup?.TitleOfSelectedItem)?.Id ?? "";
            state.InterpretationGenerationPreset = interpretationOptions?.Presets.FirstOrDefault(x=>x.Name==InterpretationModelPopup.TitleOfSelectedItem)?.Id ?? "instant";
            state.InterpretationAccessVerified = HasVerifiedInterpretationAccess;
            state.InterpretationAccessCodeHash = state.InterpretationAccessVerified ? AppSettings.InterpretationAccessHash(state.InterpretationOperatorCode) : "";
            state.InterpretationAccessOptionsJson = state.InterpretationAccessVerified ? JsonSerializer.Serialize(interpretationOptions) : "";
            state.InterpretationAccessTier = state.InterpretationAccessVerified ? interpretationOptions?.AccessTier ?? "" : "";
            if (!state.InterpretationAccessVerified)
            {
                state.InterpretationAccountCodeHash = "";
                state.InterpretationAccountJson = "";
                state.InterpretationAccountFetchedAtUtc = "";
            }
            error = null;
            return true;
        }

        void ConfigureInterpretationEvaluationControls()
        {
            InterpretationOperatorCodeField.Changed += (_, _) =>
            {
                if (loadingInterpretationState) return;
                var normalized = NormalizeInterpretationAccessCode(InterpretationOperatorCodeField.StringValue);
                if (!string.Equals(normalized, InterpretationOperatorCodeField.StringValue ?? "", StringComparison.Ordinal))
                {
                    InterpretationOperatorCodeField.StringValue = normalized;
                    return;
                }
                if (!interpretationAccessVerified) InvalidateInterpretationAccess();
                else UpdateInterpretationControlVisibility();
            };
            VerifyInterpretationAccessButton.Activated += (_, _) => TrackInterpretationOperation(VerifyInterpretationAccessAsync());
            RegisterInterpretationButton.Activated += (_, _) =>
                NSWorkspace.SharedWorkspace.OpenUrl(new NSUrl(CitationInfo.InterpretationRegistrationUrl));
            InterpretationModelPopup.Activated += (_, _) => UpdateReasoningPopup();
        }

        internal async System.Threading.Tasks.Task VerifyInterpretationAccessAsync()
        {
            var generation = interpretationGeneration;
            var token = interpretationLifetime.Token;
            var code = NormalizeInterpretationAccessCode(InterpretationOperatorCodeField.StringValue);
            if (string.IsNullOrWhiteSpace(code))
            {
                InvalidateInterpretationAccess(clearPersisted: true);
                InterpretationAccessLabel.StringValue = "Enter an access code.";
                return;
            }
            var previousModel = InterpretationModelPopup.TitleOfSelectedItem;
            accountRefreshCancellation?.Cancel();
            VerifyInterpretationAccessButton.Enabled = false; InterpretationAccessLabel.StringValue = "Verifying…";
            try
            {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                var relay = new FtItcInterpretationClient(http, new Uri("https://app.ft-itc.org"));
                var options = await relay.GetInterpretationOptionsAsync(code, token);
                if (!IsCurrentInterpretationOperation(generation) || !IsCurrentInterpretationAccessCode(code)) return;
                interpretationOptions = options;
                interpretationAccessVerified = true;
                verifiedInterpretationAccessCode = code;
                AppSettings.PersistInterpretationAccessVerification(code, options);
                PopulateInterpretationChoices(AppSettings.InterpretationGenerationPreset,previousModel,AppSettings.InterpretationEvaluationReasoningEffort,AppSettings.InterpretationEvaluationGuidanceVariant);
                InterpretationAccessLabel.StringValue = "Access: Verified";
                UpdateInterpretationAccountSummary(cached: false);
                UpdateInterpretationControlVisibility();
                try
                {
                    var account = await relay.GetInterpretationAccountAsync(code, token);
                    if (!IsCurrentInterpretationOperation(generation) || !IsCurrentInterpretationAccessCode(code)) return;
                    interpretationAccount = account;
                    interpretationAccountFetchedAtUtc = DateTime.UtcNow;
                    AppSettings.PersistInterpretationAccount(code, account);
                    UpdateInterpretationAccountSummary(cached: false);
                }
                catch (AnalysisInterpretationProviderException accountDenied) when (accountDenied.Kind == AnalysisInterpretationFailureKind.AccessDenied)
                {
                    InvalidateInterpretationAccess(clearPersisted: true);
                }
                catch (Exception)
                {
                    UpdateInterpretationAccountSummary(cached: interpretationAccount != null);
                }
            }
            catch (Exception ex)
            {
                if (IsCurrentInterpretationOperation(generation) && IsCurrentInterpretationAccessCode(code))
                {
                    if (ex is AnalysisInterpretationProviderException denied && denied.Kind == AnalysisInterpretationFailureKind.AccessDenied)
                        InvalidateInterpretationAccess(clearPersisted: true);
                    else
                    {
                        InvalidateInterpretationAccess(clearPersisted: true);
                        InterpretationAccessLabel.StringValue = ex.Message;
                    }
                }
            }
            finally { if (IsCurrentInterpretationOperation(generation)) VerifyInterpretationAccessButton.Enabled = true; }
        }

        void InvalidateInterpretationAccess(bool clearPersisted = false)
        {
            CancelInterpretationOperations();
            VerifyInterpretationAccessButton.Enabled = true;
            accountRefreshCancellation?.Cancel();
            interpretationOptions = null;
            interpretationAccount = null;
            interpretationAccountFetchedAtUtc = null;
            interpretationAccessVerified = false;
            verifiedInterpretationAccessCode = "";
            InterpretationAccessLabel.StringValue = "Access: Not verified";
            UpdateInterpretationAccountSummary(cached: false);
            UpdateInterpretationControlVisibility();
            if (clearPersisted)
            {
                AppSettings.ClearInterpretationAccessVerification();
                AppSettings.Save();
            }
        }

        internal async System.Threading.Tasks.Task RefreshInterpretationAccountAsync(string code)
        {
            var generation = interpretationGeneration;
            code = NormalizeInterpretationAccessCode(code);
            accountRefreshCancellation?.Cancel();
            accountRefreshCancellation?.Dispose();
            var cancellation = accountRefreshCancellation = new CancellationTokenSource();
            try
            {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                var account = await new FtItcInterpretationClient(http, new Uri("https://app.ft-itc.org"))
                    .GetInterpretationAccountAsync(code, cancellation.Token);
                if (!IsCurrentInterpretationOperation(generation) || cancellation.IsCancellationRequested || !IsCurrentInterpretationAccessCode(code)) return;
                interpretationAccount = account;
                interpretationAccountFetchedAtUtc = DateTime.UtcNow;
                AppSettings.PersistInterpretationAccount(code, account);
                InterpretationAccessLabel.StringValue = "Access: Verified";
                UpdateInterpretationAccountSummary(cached: false);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (AnalysisInterpretationProviderException ex) when (ex.Kind == AnalysisInterpretationFailureKind.AccessDenied)
            {
                if (IsCurrentInterpretationOperation(generation) && IsCurrentInterpretationAccessCode(code))
                    InvalidateInterpretationAccess(clearPersisted: true);
            }
            catch
            {
                if (IsCurrentInterpretationOperation(generation) && IsCurrentInterpretationAccessCode(code))
                    UpdateInterpretationAccountSummary(cached: interpretationAccount != null);
            }
            finally
            {
                if (ReferenceEquals(accountRefreshCancellation, cancellation)) accountRefreshCancellation = null;
                cancellation.Dispose();
            }
        }

        internal async System.Threading.Tasks.Task RefreshPublicInterpretationOptionsAsync()
        {
            var generation = interpretationGeneration;
            publicOptionsCancellation?.Cancel();
            publicOptionsCancellation?.Dispose();
            var cancellation = publicOptionsCancellation = CancellationTokenSource.CreateLinkedTokenSource(interpretationLifetime.Token);
            try
            {
                using var client=new System.Net.Http.HttpClient { Timeout=TimeSpan.FromSeconds(20) };
                var current=await new FtItcInterpretationClient(client,new Uri("https://app.ft-itc.org")).GetInterpretationOptionsAsync("", cancellation.Token);
                if(!IsCurrentInterpretationOperation(generation) || cancellation.IsCancellationRequested
                    || !ReferenceEquals(publicOptionsCancellation, cancellation)
                    || !string.IsNullOrWhiteSpace(NormalizeInterpretationAccessCode(InterpretationOperatorCodeField.StringValue)))return;
                interpretationOptions=current; UpdateInterpretationAccountSummary(cached:false);
            }
            catch { }
            finally
            {
                if (ReferenceEquals(publicOptionsCancellation, cancellation)) publicOptionsCancellation = null;
                cancellation.Dispose();
            }
        }

        bool IsCurrentInterpretationOperation(int generation) => interpretationPaneActive && generation == interpretationGeneration && !interpretationLifetime.IsCancellationRequested;

        void TrackInterpretationOperation(Task task)
        {
            lock (interpretationTasksLock) interpretationTasks.Add(task);
            _ = task.ContinueWith(completed => { lock (interpretationTasksLock) interpretationTasks.Remove(completed); }, TaskScheduler.Default);
        }

        internal async Task WaitForInterpretationOperationsAsync()
        {
            while (true)
            {
                Task[] tasks;
                lock (interpretationTasksLock) tasks = interpretationTasks.ToArray();
                if (tasks.Length == 0) return;
                await Task.WhenAll(tasks);
            }
        }

        void CancelInterpretationOperations()
        {
            interpretationGeneration++;
            interpretationLifetime.Cancel();
            interpretationLifetime.Dispose();
            interpretationLifetime = new CancellationTokenSource();
            accountRefreshCancellation?.Cancel();
            publicOptionsCancellation?.Cancel();
            publicOptionsCancellation?.Dispose();
            publicOptionsCancellation = null;
        }

        static string NormalizeInterpretationAccessCode(string value) => (value ?? "").Replace("\r", "").Replace("\n", "");

        bool IsCurrentInterpretationAccessCode(string code) => string.Equals(code,
            NormalizeInterpretationAccessCode(InterpretationOperatorCodeField.StringValue), StringComparison.Ordinal);

        bool HasVerifiedInterpretationAccess => interpretationAccessVerified
            && string.Equals(verifiedInterpretationAccessCode,
                NormalizeInterpretationAccessCode(InterpretationOperatorCodeField.StringValue), StringComparison.Ordinal);

        void UpdateReasoningPopup(string preferred = null)
        {
            if (interpretationOptions == null) return;
            var model = interpretationOptions.Models.FirstOrDefault(value => value.Id == InterpretationModelPopup.TitleOfSelectedItem);
            var previous = InterpretationReasoningPopup.TitleOfSelectedItem;
            InterpretationReasoningPopup.RemoveAllItems(); InterpretationReasoningPopup.AddItems((model?.ReasoningEfforts ?? new System.Collections.Generic.List<string>()).Select(InterpretationProviderPresentation.ReasoningLabel).ToArray());
            SelectPopupText(InterpretationReasoningPopup, InterpretationProviderPresentation.ReasoningLabel(preferred ?? previous), InterpretationProviderPresentation.ReasoningLabel(interpretationOptions.DefaultReasoningEffort));
            InterpretationReasoningPopup.Enabled = model?.SelectionType != "summary";
        }

        void PopulateInterpretationChoices(string preset,string model,string reasoning,string guidance)
        {
            populatingProviders = true;
            InterpretationProviderPopup?.RemoveAllItems();
            if (interpretationOptions != null)
            {
                InterpretationProviderPopup?.AddItems(interpretationOptions.Providers.Select(value => value.Name).ToArray());
                var index = interpretationOptions.Providers.FindIndex(value => value.Id == selectedInterpretationProvider);
                if (index >= 0) InterpretationProviderPopup?.SelectItem(index);
                else { InterpretationProviderPopup?.AddItem(selectedInterpretationProvider + " (not available)"); InterpretationProviderPopup?.SelectItem(interpretationOptions.Providers.Count); }
            }
            populatingProviders = false;
            InterpretationModelPopup.RemoveAllItems();
            if(interpretationOptions?.Mode=="presets")
            {
                InterpretationModelPopup.AddItems(interpretationOptions.Presets.Select(x=>x.Name).ToArray());
                var selected=interpretationOptions.Presets.FirstOrDefault(x=>x.Id==preset)??interpretationOptions.Presets.FirstOrDefault(); if(selected!=null)InterpretationModelPopup.SelectItem(selected.Name);
            }
            else
            {
                InterpretationModelPopup.AddItems(interpretationOptions?.Models.Where(x=>x.Provider==selectedInterpretationProvider || x.SelectionType=="summary").Select(x=>x.Id).ToArray()??Array.Empty<string>()); SelectPopupText(InterpretationModelPopup,model,interpretationOptions?.Models.FirstOrDefault(x=>x.Provider==selectedInterpretationProvider && x.SelectionType!="summary")?.Id);
                UpdateReasoningPopup(reasoning);
            }
            InterpretationGuidancePopup?.RemoveAllItems();
            InterpretationGuidancePopup?.AddItems(interpretationOptions?.GuidanceVariants.Select(x => x.DisplayName).ToArray() ?? Array.Empty<string>());
            var guidanceChoice = interpretationOptions?.GuidanceVariants.FirstOrDefault(x => x.Id == guidance)
                ?? interpretationOptions?.GuidanceVariants.FirstOrDefault(x => x.Id == interpretationOptions.DefaultGuidanceVariant)
                ?? interpretationOptions?.GuidanceVariants.FirstOrDefault();
            if (guidanceChoice != null) InterpretationGuidancePopup?.SelectItem(guidanceChoice.DisplayName);
        }

        void UpdateInterpretationControlVisibility()
        {
            var enabled=interpretationOptions != null; var custom=enabled&&interpretationOptions?.Mode=="custom";
            RegisterInterpretationButton.Hidden = HasVerifiedInterpretationAccess;
            if(InterpretationModelPopup?.Superview!=null){InterpretationModelPopup.Superview.Hidden=!enabled;var label=InterpretationModelPopup.Superview.Subviews.OfType<NSTextField>().FirstOrDefault();if(label!=null)label.StringValue=custom?"Model":"Interpretation depth";}
            if(InterpretationReasoningPopup?.Superview!=null)InterpretationReasoningPopup.Superview.Hidden=!custom;
            if(InterpretationGuidanceRow!=null)InterpretationGuidanceRow.Hidden=!custom;
        }

        void CreateInterpretationProviderControl()
        {
            var parent = InterpretationReasoningPopup?.Superview?.Superview as NSStackView;
            if (parent == null) return;
            InterpretationProviderPopup = new NSPopUpButton(CoreGraphics.CGRect.Empty, false)
                { TranslatesAutoresizingMaskIntoConstraints = false, ToolTip = InterpretationProviderPresentation.Tooltip };
            InterpretationProviderPopup.WidthAnchor.ConstraintEqualToConstant(240).Active = true;
            var row = new NSStackView { Orientation = NSUserInterfaceLayoutOrientation.Horizontal,
                Alignment = NSLayoutAttribute.FirstBaseline, Distribution = NSStackViewDistribution.Fill,
                Spacing = 10, TranslatesAutoresizingMaskIntoConstraints = false };
            var label = NSTextField.CreateLabel(InterpretationProviderPresentation.Label);
            label.ToolTip = InterpretationProviderPresentation.Tooltip;
            label.SetContentHuggingPriorityForOrientation(249, NSLayoutConstraintOrientation.Horizontal);
            row.AddArrangedSubview(label); row.AddArrangedSubview(InterpretationProviderPopup);
            // Place Provider above the depth/model row, as in Avalonia.
            var depthRowIndex = Array.IndexOf(parent.ArrangedSubviews, InterpretationModelPopup?.Superview);
            if (depthRowIndex >= 0) parent.InsertArrangedSubview(row, depthRowIndex); else parent.AddArrangedSubview(row);
            InterpretationProviderPopup.Activated += (_, _) =>
            {
                var index = (int)InterpretationProviderPopup.IndexOfSelectedItem;
                if (populatingProviders || interpretationOptions == null || index < 0 || index >= interpretationOptions.Providers.Count) return;
                selectedInterpretationProvider = interpretationOptions.Providers[index].Id;
                var currentPreset = interpretationOptions.Presets.FirstOrDefault(x => x.Name == InterpretationModelPopup.TitleOfSelectedItem)?.Id
                    ?? AppSettings.InterpretationGenerationPreset;
                PopulateInterpretationChoices(currentPreset, "", "", "");
            };
        }

        void CreateInterpretationGuidanceControl()
        {
            var parent = InterpretationReasoningPopup?.Superview?.Superview as NSStackView;
            if (parent == null) return;
            var label = NSTextField.CreateLabel("Scientific guidance");
            label.TranslatesAutoresizingMaskIntoConstraints = false;
            // Let the label fill the available space, just like the storyboard popup rows.
            // A fixed label width raises the window's minimum width when this row is revealed.
            label.SetContentHuggingPriorityForOrientation(249, NSLayoutConstraintOrientation.Horizontal);
            InterpretationGuidancePopup = new NSPopUpButton(CoreGraphics.CGRect.Empty, false)
            { TranslatesAutoresizingMaskIntoConstraints = false };
            InterpretationGuidancePopup.WidthAnchor.ConstraintEqualToConstant(240).Active = true;
            InterpretationGuidanceRow = new NSStackView
            {
                Orientation = NSUserInterfaceLayoutOrientation.Horizontal,
                Alignment = NSLayoutAttribute.FirstBaseline,
                Distribution = NSStackViewDistribution.Fill,
                Spacing = 10,
                TranslatesAutoresizingMaskIntoConstraints = false,
            };
            InterpretationGuidanceRow.AddArrangedSubview(label);
            InterpretationGuidanceRow.AddArrangedSubview(InterpretationGuidancePopup);
            parent.AddArrangedSubview(InterpretationGuidanceRow);
        }

        static void SetPopupText(NSPopUpButton popup, string value)
        { popup.RemoveAllItems(); if (!string.IsNullOrWhiteSpace(value)) { popup.AddItem(value); popup.SelectItem(value); } }

        static void SelectPopupText(NSPopUpButton popup, string preferred, string fallback)
        { var titles = popup.ItemTitles(); var value = titles.Contains(preferred) ? preferred : fallback; if (titles.Contains(value)) popup.SelectItem(value); }

        void UpdateInterpretationAccountSummary(bool cached)
        {
            var details = InterpretationAccessDisplay.PreferenceAccountDetailRows(interpretationAccount, interpretationOptions);
            InterpretationAccessDetailsLabel.StringValue = string.Join(Environment.NewLine,
                details.Select(detail => $"{detail.Label}:\t\t{detail.Value}"));
            InterpretationAccessDetailsLabel.Hidden = details.Count == 0;
            UpdateInterpretationAccountDetailsHeight(details.Count);
            if (cached && interpretationAccount != null && interpretationAccountFetchedAtUtc.HasValue)
                InterpretationAccessLabel.StringValue = $"Access: Verified (cached; last checked {LocalDateTimeFormatter.ShortDateTime(interpretationAccountFetchedAtUtc.Value.ToLocalTime())})";
        }

        void UpdateInterpretationAccountDetailsHeight(int lineCount)
        {
            if (interpretationAccountInfoHeight == null || lineCount == 0) return;
            InterpretationAccessDetailsLabel.LayoutSubtreeIfNeeded();
            var width = Math.Max(1, InterpretationAccessDetailsLabel.Bounds.Width);
            var size = InterpretationAccessDetailsLabel.Cell.CellSizeForBounds(
                new CoreGraphics.CGRect(0, 0, width, 10000));
            interpretationAccountInfoHeight.Constant = (nfloat)Math.Max(16, Math.Ceiling((double)size.Height));
        }
    }

    public sealed partial class MacProcessingPreferencesViewController : MacPreferencesPaneController
    {
        public MacProcessingPreferencesViewController(IntPtr handle) : base(handle) { }

        internal override int PaneIndex => 1;

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            PopulatePopup(DilutionPopup, EnumValues<DilutionMethod>(), value => value.DisplayName());
            DilutionPopup.ToolTip = InjectionBookkeeping.Help + " Default for new data.";
            DilutionDescription.Cell.Wraps = true;
            DilutionDescription.Cell.UsesSingleLineMode = false;
            DilutionDescription.LineBreakMode = NSLineBreakMode.ByWordWrapping;
            DilutionDescription.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            DilutionPopup.Activated += (_, _) => UpdateDilutionDescription();
            PopulatePopup(BufferSubtractionPopup, EnumValues<BufferSubtractionMethod>(),
                value => value.GetDisplayName());
            PopulatePopup(SplineDensityPopup, EnumValues<SplineInterpolator.SplinePointDensity>(), FriendlyName);
            PopulatePopup(SplineHandlePopup, EnumValues<SplineInterpolator.SplineHandleMode>()
                .Where(mode => mode != SplineInterpolator.SplineHandleMode.MinVolatility)
                .ToArray(), FriendlyName);
        }

        internal override void LoadState(PreferencesState state)
        {
            SelectPopup(DilutionPopup, state.DilutionCalculationMethod);
            UpdateDilutionDescription();
            SelectPopup(BufferSubtractionPopup, state.BufferSubtractionDefaultMethod);
            SelectPopup(SplineDensityPopup, state.DefaultSplinePointDensity);
            SelectPopup(SplineHandlePopup, state.DefaultSplineHandleMode);
            Set(DiscardIntegrationCheck, state.DiscardIntegrationRegionForBaseline);
            Set(SplineTimeDraggingCheck, state.DefaultSplinePointTimeDragging);
            Set(CopyIntegrationStartCheck, state.IntegrationRegionCopyIncludesStart);
        }

        void UpdateDilutionDescription()
        {
            var method = EnumValues<DilutionMethod>().FirstOrDefault(value => value.DisplayName() == DilutionPopup.SelectedItem?.Title);
            DilutionDescription.StringValue = InjectionBookkeeping.Description(method);
        }

        internal override bool TryUpdateState(PreferencesState state, out PreferencesValidationError error)
        {
            state.DilutionCalculationMethod = PopupValue<DilutionMethod>(DilutionPopup);
            state.BufferSubtractionDefaultMethod = PopupValue<BufferSubtractionMethod>(BufferSubtractionPopup);
            state.DefaultSplinePointDensity = PopupValue<SplineInterpolator.SplinePointDensity>(SplineDensityPopup);
            state.DefaultSplineHandleMode = PopupValue<SplineInterpolator.SplineHandleMode>(SplineHandlePopup);
            state.DiscardIntegrationRegionForBaseline = IsOn(DiscardIntegrationCheck);
            state.DefaultSplinePointTimeDragging = IsOn(SplineTimeDraggingCheck);
            state.IntegrationRegionCopyIncludesStart = IsOn(CopyIntegrationStartCheck);
            error = null;
            return true;
        }
    }

    public sealed partial class MacFittingPreferencesViewController : MacPreferencesPaneController
    {
        static readonly int[] BootstrapIterationValues =
            FittingOptionsController.BootstrapIterationPresets.ToArray();
        static readonly int[] MaximumIterationValues =
            PreferencesState.OptimizerIterationPresets.ToArray();
        static readonly double[] OptimizerToleranceValues = { 0, 0.25, 0.5, 0.8, 1 };
        static readonly string[] OptimizerToleranceLabels =
            { "Fast", "Relaxed", "Balanced", "Strict", "Very Strict" };

        int loadedBootstrapIterations;
        int loadedMaximumIterations;
        double loadedOptimizerTolerance;
        bool bootstrapIterationsChanged;
        bool maximumIterationsChanged;
        bool optimizerToleranceChanged;

        public MacFittingPreferencesViewController(IntPtr handle) : base(handle) { }

        internal override int PaneIndex => 2;

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            PopulatePopup(SolverPopup, EnumValues<SolverAlgorithm>(), value =>
                value == SolverAlgorithm.NelderMead ? "Nelder–Mead" : "Levenberg–Marquardt");
            PopulatePopup(ErrorMethodPopup, EnumValues<ErrorEstimationMethod>(), value => value.Description());
            PopulatePopup(ParameterLimitPopup, EnumValues<ParameterLimitSetting>(), FriendlyName);
            ConfigureDiscreteSlider(BootstrapIterationsSlider, BootstrapIterationValues.Length);
            ConfigureDiscreteSlider(OptimizerToleranceSlider, OptimizerToleranceValues.Length);
            ConfigureDiscreteSlider(MaximumIterationsSlider, MaximumIterationValues.Length);
            PoolBootstrapResidualsCheck.ToolTip = UncertaintyEstimationPresentation.PoolResidualsTooltip;
        }

        internal override void LoadState(PreferencesState state)
        {
            SelectPopup(SolverPopup, state.DefaultSolverAlgorithm);
            SelectPopup(ErrorMethodPopup, state.DefaultErrorEstimationMethod);
            SelectPopup(ParameterLimitPopup, state.ParameterLimitSetting);
            loadedBootstrapIterations = state.DefaultBootstrapIterations;
            loadedOptimizerTolerance = state.OptimizerTolerance;
            loadedMaximumIterations = state.MaximumOptimizerIterations;
            bootstrapIterationsChanged = false;
            optimizerToleranceChanged = false;
            maximumIterationsChanged = false;
            BootstrapIterationsSlider.DoubleValue = NearestIndex(BootstrapIterationValues, loadedBootstrapIterations);
            OptimizerToleranceSlider.DoubleValue = NearestIndex(OptimizerToleranceValues, loadedOptimizerTolerance);
            MaximumIterationsSlider.DoubleValue = NearestIndex(MaximumIterationValues, loadedMaximumIterations);
            UpdateBootstrapIterationsLabel();
            UpdateOptimizerToleranceLabel();
            UpdateMaximumIterationsLabel();
            Set(ConcentrationBootstrapCheck, state.IncludeConcentrationErrorsInBootstrap);
            Set(PoolBootstrapResidualsCheck, state.DefaultPoolBootstrapResiduals);
            Set(WeightedFittingCheck, state.UseInjectionErrorWeightedFitting);
            Set(CreateSingleResultCheck, state.CreateSingleAnalysisResult);
            Set(CreateGlobalResultCheck, state.CreateGlobalAnalysisResult);
            Set(AutoOpenResultCheck, state.AutoOpenNewAnalysisResult);
        }

        internal override bool TryUpdateState(PreferencesState state, out PreferencesValidationError error)
        {
            state.DefaultSolverAlgorithm = PopupValue<SolverAlgorithm>(SolverPopup);
            state.DefaultErrorEstimationMethod = PopupValue<ErrorEstimationMethod>(ErrorMethodPopup);
            state.ParameterLimitSetting = PopupValue<ParameterLimitSetting>(ParameterLimitPopup);
            state.DefaultBootstrapIterations = bootstrapIterationsChanged
                ? BootstrapIterationValues[SliderIndex(BootstrapIterationsSlider, BootstrapIterationValues.Length)]
                : loadedBootstrapIterations;
            state.OptimizerTolerance = optimizerToleranceChanged
                ? OptimizerToleranceValues[SliderIndex(OptimizerToleranceSlider, OptimizerToleranceValues.Length)]
                : loadedOptimizerTolerance;
            state.MaximumOptimizerIterations = maximumIterationsChanged
                ? MaximumIterationValues[SliderIndex(MaximumIterationsSlider, MaximumIterationValues.Length)]
                : loadedMaximumIterations;
            state.IncludeConcentrationErrorsInBootstrap = IsOn(ConcentrationBootstrapCheck);
            state.DefaultPoolBootstrapResiduals = IsOn(PoolBootstrapResidualsCheck);
            state.UseInjectionErrorWeightedFitting = IsOn(WeightedFittingCheck);
            state.CreateSingleAnalysisResult = IsOn(CreateSingleResultCheck);
            state.CreateGlobalAnalysisResult = IsOn(CreateGlobalResultCheck);
            state.AutoOpenNewAnalysisResult = IsOn(AutoOpenResultCheck);
            error = null;
            return true;
        }

        partial void BootstrapIterationsChanged(NSObject sender)
        {
            bootstrapIterationsChanged = true;
            UpdateBootstrapIterationsLabel();
        }

        partial void OptimizerToleranceChanged(NSObject sender)
        {
            optimizerToleranceChanged = true;
            UpdateOptimizerToleranceLabel();
        }

        partial void MaximumIterationsChanged(NSObject sender)
        {
            maximumIterationsChanged = true;
            UpdateMaximumIterationsLabel();
        }

        void UpdateBootstrapIterationsLabel()
        {
            var value = bootstrapIterationsChanged
                ? BootstrapIterationValues[SliderIndex(BootstrapIterationsSlider, BootstrapIterationValues.Length)]
                : loadedBootstrapIterations;
            BootstrapIterationsValueLabel.StringValue = value.ToString("0");
        }

        void UpdateOptimizerToleranceLabel() =>
            OptimizerToleranceValueLabel.StringValue = OptimizerToleranceLabels[
                SliderIndex(OptimizerToleranceSlider, OptimizerToleranceValues.Length)];

        void UpdateMaximumIterationsLabel()
        {
            var value = maximumIterationsChanged
                ? MaximumIterationValues[SliderIndex(MaximumIterationsSlider, MaximumIterationValues.Length)]
                : loadedMaximumIterations;
            MaximumIterationsValueLabel.StringValue = value.ToString("0");
        }
    }

    public sealed partial class MacExportPreferencesViewController : MacPreferencesPaneController
    {
        public MacExportPreferencesViewController(IntPtr handle) : base(handle) { }

        internal override int PaneIndex => 3;

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            PopulatePopup(ExportSelectionPopup, EnumValues<ExportDataSelection>(), FriendlyName);
            PopulatePopup(FitLinePopup, EnumValues<LineSmoothness>(), FriendlyName);
            PopulatePopup(AttributeDisplayPopup, new[]
            {
                DisplayAttributeOptions.UsedInAnalysis,
                DisplayAttributeOptions.All,
                DisplayAttributeOptions.None
            }, FriendlyName);
            UpdateResidualControls();
        }

        internal override void LoadState(PreferencesState state)
        {
            SelectPopup(ExportSelectionPopup, state.ExportSelectionMode);
            SelectPopup(FitLinePopup, state.FitLineSmoothness);
            SelectPopup(AttributeDisplayPopup, NormalizeAttributeOptions(state.DisplayAttributeOptions));
            ExportDecimalsField.IntValue = state.NumOfDecimalsToExport;
            FigureWidthField.StringValue = Format(state.FinalFigureWidthCentimeters);
            FigureHeightField.StringValue = Format(state.FinalFigureHeightCentimeters);
            Set(ExportCorrectedCheck, state.ExportBaselineCorrectedData);
            Set(ExportFitPointsCheck, state.ExportFitPointsWithPeaks);
            Set(ExportMolarRatioCheck, state.ExportColumns.HasFlag(ExportColumns.MolarRatio));
            Set(ExportInjectionInfoCheck, state.ExportColumns.HasFlag(ExportColumns.InjectionInfo));
            Set(ExportConcentrationsCheck, state.ExportColumns.HasFlag(ExportColumns.Concentrations));
            Set(ExportIncludedCheck, state.ExportColumns.HasFlag(ExportColumns.Included));
            Set(ExportPeakCheck, state.ExportColumns.HasFlag(ExportColumns.Peak));
            Set(ExportFitCheck, state.ExportColumns.HasFlag(ExportColumns.Fit));
            Set(ShowResidualCheck, state.ShowResidualGraph);
            Set(ResidualGapCheck, state.ShowResidualGraphGap);
            Set(UnifyResidualAxisCheck, state.UnifyResidualGraphAxis);
            Set(ParameterBoxCheck, state.FinalFigureShowParameterBoxAsDefault);
            Set(ExperimentDetailsCheck, state.FinalFigureShowDetailsAsDefault);
            Set(ModelInfoCheck, state.FinalFigureShowModelInfoAsDefault);
            Set(AutoAxesCheck, state.AutoAxesIgnoresBadData);
            Set(ThermodynamicCheck, state.FinalFigureParameterDisplay.HasFlag(FinalFigureDisplayParameters.Thermodynamic));
            Set(OffsetCheck, state.FinalFigureParameterDisplay.HasFlag(FinalFigureDisplayParameters.Offset));
            Set(DerivedCheck, state.FinalFigureParameterDisplay.HasFlag(FinalFigureDisplayParameters.Derived));
            Set(TemperatureCheck, state.FinalFigureParameterDisplay.HasFlag(FinalFigureDisplayParameters.Temperature));
            Set(ConcentrationsCheck, state.FinalFigureParameterDisplay.HasFlag(FinalFigureDisplayParameters.Concentrations));
            Set(InjectionDelayCheck, state.FinalFigureParameterDisplay.HasFlag(FinalFigureDisplayParameters.InjectionDelay));
            Set(InstrumentInfoCheck, state.FinalFigureParameterDisplay.HasFlag(FinalFigureDisplayParameters.Instrument));
            Set(AttributesCheck, state.FinalFigureParameterDisplay.HasFlag(FinalFigureDisplayParameters.Attributes));
            UpdateResidualControls();
        }

        internal override bool TryUpdateState(PreferencesState state, out PreferencesValidationError error)
        {
            if (!ReadInt(ExportDecimalsField, "export decimals", 0, 12,
                out var exportDecimals, out error)) return false;
            if (!ReadDoublePreservingUnchanged(FigureWidthField, "figure width",
                state.FinalFigureWidthCentimeters, state.FinalFigureWidthCentimeters, 1, 50,
                out var figureWidth, out error)) return false;
            if (!ReadDoublePreservingUnchanged(FigureHeightField, "figure height",
                state.FinalFigureHeightCentimeters, state.FinalFigureHeightCentimeters, 1, 50,
                out var figureHeight, out error)) return false;

            state.ExportSelectionMode = PopupValue<ExportDataSelection>(ExportSelectionPopup);
            state.FitLineSmoothness = PopupValue<LineSmoothness>(FitLinePopup);
            state.DisplayAttributeOptions = PopupValue<DisplayAttributeOptions>(AttributeDisplayPopup);
            state.NumOfDecimalsToExport = exportDecimals;
            if (!string.Equals(FigureWidthField.StringValue, Format(state.FinalFigureWidthCentimeters), StringComparison.Ordinal))
                state.FinalFigureWidthCentimeters = figureWidth;
            if (!string.Equals(FigureHeightField.StringValue, Format(state.FinalFigureHeightCentimeters), StringComparison.Ordinal))
                state.FinalFigureHeightCentimeters = figureHeight;
            state.ExportBaselineCorrectedData = IsOn(ExportCorrectedCheck);
            state.ExportFitPointsWithPeaks = IsOn(ExportFitPointsCheck);
            state.ExportColumns = BuildExportColumns(state.ExportColumns);
            state.ShowResidualGraph = IsOn(ShowResidualCheck);
            state.ShowResidualGraphGap = IsOn(ResidualGapCheck);
            state.UnifyResidualGraphAxis = IsOn(UnifyResidualAxisCheck);
            state.FinalFigureShowParameterBoxAsDefault = IsOn(ParameterBoxCheck);
            state.FinalFigureShowDetailsAsDefault = IsOn(ExperimentDetailsCheck);
            state.FinalFigureShowModelInfoAsDefault = IsOn(ModelInfoCheck);
            state.AutoAxesIgnoresBadData = IsOn(AutoAxesCheck);
            state.FinalFigureParameterDisplay = BuildFigureDisplay(state.FinalFigureParameterDisplay);
            error = null;
            return true;
        }

        partial void ResidualVisibilityChanged(NSObject sender) => UpdateResidualControls();

        void UpdateResidualControls()
        {
            if (ShowResidualCheck == null) return;
            var enabled = IsOn(ShowResidualCheck);
            ResidualGapCheck.Enabled = enabled;
            UnifyResidualAxisCheck.Enabled = enabled;
        }

        ExportColumns BuildExportColumns(ExportColumns existing)
        {
            const ExportColumns known = ExportColumns.MolarRatio | ExportColumns.InjectionInfo
                | ExportColumns.Concentrations | ExportColumns.Included | ExportColumns.Peak | ExportColumns.Fit;
            var columns = existing & ~known;
            if (IsOn(ExportMolarRatioCheck)) columns |= ExportColumns.MolarRatio;
            if (IsOn(ExportInjectionInfoCheck)) columns |= ExportColumns.InjectionInfo;
            if (IsOn(ExportConcentrationsCheck)) columns |= ExportColumns.Concentrations;
            if (IsOn(ExportIncludedCheck)) columns |= ExportColumns.Included;
            if (IsOn(ExportPeakCheck)) columns |= ExportColumns.Peak;
            if (IsOn(ExportFitCheck)) columns |= ExportColumns.Fit;
            return columns;
        }

        FinalFigureDisplayParameters BuildFigureDisplay(FinalFigureDisplayParameters existing)
        {
            const FinalFigureDisplayParameters known = FinalFigureDisplayParameters.Model
                | FinalFigureDisplayParameters.Thermodynamic | FinalFigureDisplayParameters.Offset
                | FinalFigureDisplayParameters.Derived | FinalFigureDisplayParameters.Temperature
                | FinalFigureDisplayParameters.Concentrations | FinalFigureDisplayParameters.InjectionDelay
                | FinalFigureDisplayParameters.Instrument | FinalFigureDisplayParameters.Attributes;
            var display = existing & ~known;
            if (IsOn(ModelInfoCheck)) display |= FinalFigureDisplayParameters.Model;
            if (IsOn(ThermodynamicCheck)) display |= FinalFigureDisplayParameters.Thermodynamic;
            if (IsOn(OffsetCheck)) display |= FinalFigureDisplayParameters.Offset;
            if (IsOn(DerivedCheck)) display |= FinalFigureDisplayParameters.Derived;
            if (IsOn(TemperatureCheck)) display |= FinalFigureDisplayParameters.Temperature;
            if (IsOn(ConcentrationsCheck)) display |= FinalFigureDisplayParameters.Concentrations;
            if (IsOn(InjectionDelayCheck)) display |= FinalFigureDisplayParameters.InjectionDelay;
            if (IsOn(InstrumentInfoCheck)) display |= FinalFigureDisplayParameters.Instrument;
            if (IsOn(AttributesCheck)) display |= FinalFigureDisplayParameters.Attributes;
            return display;
        }

        static DisplayAttributeOptions NormalizeAttributeOptions(DisplayAttributeOptions options)
        {
            if (options == DisplayAttributeOptions.All || options == DisplayAttributeOptions.None) return options;
            return DisplayAttributeOptions.UsedInAnalysis;
        }
    }
}
