using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using AnalysisITC.Avalonia.Analysis;
using AnalysisITC.Avalonia.Styling;
using AnalysisITC.Avalonia.Workspace;
using AnalysisITC.Core.Analysis;
using AnalysisITC.Core.Analysis.Models;
using AnalysisITC.Core.Application;
using AnalysisITC.Core.Data;
using AnalysisITC.Core.DataReaders;
using AnalysisITC.Core.Numerics;
using AnalysisITC.Core.Processing;
using AnalysisITC.Core.Presentation;
using AnalysisITC.Core.Units;
using AnalysisITC.Core.Utilities;
using static AnalysisITC.Avalonia.Workspace.WorkspaceControlBuilder;

namespace AnalysisITC.Avalonia.Tools
{
    public sealed class ExperimentDesignerWindow : Window
    {
        const double MicroliterToLiter = 1.0 / 1_000_000.0;
        const double LiterToMicroliter = 1_000_000.0;
        const double SmallInjectionVolume = 0.5 / 1_000_000.0;
        const double DesignerTandemMixingFraction = 0.20;

        readonly IntegratedHeatsGraphControl graph = new IntegratedHeatsGraphControl();
        readonly ComboBox instrumentCombo = Combo(190);
        readonly ComboBox modelCombo = Combo(190);
        readonly TextBox cellConcentrationBox = TextBox("10");
        readonly TextBox syringeConcentrationBox = TextBox("100");
        readonly NumericUpDown injectionCountStepper = Stepper(20, 2, ExperimentDesignerState.MaximumInjectionsPerSegment);
        readonly TextBox injectionVolumeBox = TextBox("2");
        readonly CheckBox autoVolumeCheck = Check("Automatic injection volume", true, "Calculate injection volume from the selected instrument and concentrations.");
        readonly CheckBox smallFirstInjectionCheck = Check("Small first injection", true, "Use a smaller first injection to model the usual equilibration injection.");
        readonly CheckBox simulateNoiseCheck = Check("Simulate noise", false, "Add simulated measurement noise to the synthetic experiment.");
        readonly Slider noiseLevelSlider = Slider(0.1, 5, 0.1);
        readonly TextBlock noiseLevelText = Text("1.0×");
        readonly CheckBox tandemCheck = Check("Tandem simulation", false, "Simulate consecutive loads with back-mixing between segments.");
        readonly NumericUpDown tandemSegmentCountStepper = Stepper(2, 2, ExperimentDesignerState.MaximumSegments);
        readonly TextBlock instrumentInfoText = Text();
        readonly TextBlock injectionInfoText = Text();
        readonly TextBlock statusText = Text();
        readonly StackPanel parameterPanel = InspectorPanel();
        readonly StackPanel optionPanel = InspectorPanel();
        readonly StackPanel setupPanel = InspectorPanel();
        readonly StackPanel modelPanel = InspectorPanel();
        readonly Button fitButton = Button("Apply / Fit", 96);

        readonly ITCInstrument[] instruments = ITCInstrumentAttribute.GetITCInstruments().ToArray();
        readonly AnalysisModel[] models = AnalysisModelAttribute.GetAll().ToArray();
        readonly Random random = new Random();
        readonly ExperimentDesignerState state = new ExperimentDesignerState();

        ExperimentData? data;
        SolverInterface? fittingSolver;
        ProcessingActivity.ProcessingLease? fittingActivity;
        SingleModelFactory? factory;
        bool isUpdating;
        bool invalidInjectionVolume;
        bool isFitting;
        bool isClosed;

        internal CheckBox SimulateNoiseCheckForTesting => simulateNoiseCheck;
        internal Slider NoiseLevelSliderForTesting => noiseLevelSlider;
        internal TextBlock NoiseLevelTextForTesting => noiseLevelText;
        internal double NoiseMultiplierForTesting => NoiseMultiplier;
        internal SingleModelFactory? GenerationFactoryForTesting => factory;
        internal bool IsFittingForTesting => isFitting;
        internal ComboBox InstrumentComboForTesting => instrumentCombo;
        internal ComboBox ModelComboForTesting => modelCombo;
        internal TextBox CellConcentrationBoxForTesting => cellConcentrationBox;
        internal TextBox SyringeConcentrationBoxForTesting => syringeConcentrationBox;
        internal NumericUpDown InjectionCountStepperForTesting => injectionCountStepper;
        internal TextBox InjectionVolumeBoxForTesting => injectionVolumeBox;
        internal CheckBox AutoVolumeCheckForTesting => autoVolumeCheck;
        internal CheckBox SmallFirstInjectionCheckForTesting => smallFirstInjectionCheck;
        internal CheckBox TandemCheckForTesting => tandemCheck;
        internal NumericUpDown TandemSegmentCountStepperForTesting => tandemSegmentCountStepper;
        internal StackPanel ParameterPanelForTesting => parameterPanel;
        internal StackPanel OptionPanelForTesting => optionPanel;
        internal Button FitButtonForTesting => fitButton;

        ITCInstrument Instrument => instruments.ElementAtOrDefault(Math.Max(0, instrumentCombo.SelectedIndex));
        AnalysisModel ModelType => models.ElementAtOrDefault(Math.Max(0, modelCombo.SelectedIndex));
        double NoiseMultiplier => noiseLevelSlider.Value;

        public ExperimentDesignerWindow()
        {
            Title = "Experiment Designer";
            Width = 960;
            Height = 680;
            MinWidth = 780;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            AppTheme.Bind(this, BackgroundProperty, AppTheme.WorkspaceBackground);
            noiseLevelSlider.Value = 1;
            noiseLevelSlider.IsSnapToTickEnabled = true;
            noiseLevelSlider.Height = 40;

            BuildLayout();
            PopulateSelectors();
            WireEvents();
            RefreshNoiseControls();
            SetupExperiment();
            SolverInterface.FittingCompleted += OnFittingCompleted;
            ProcessingActivity.Changed += OnCalculationActivityChanged;
            RefreshFitAvailability();
        }

        protected override void OnClosed(EventArgs e)
        {
            isClosed = true;
            ProcessingActivity.Changed -= OnCalculationActivityChanged;
            if (fittingActivity == null) SolverInterface.FittingCompleted -= OnFittingCompleted;
            base.OnClosed(e);
        }

        void BuildLayout()
        {
            fitButton.Click += (_, _) => FitSyntheticData();

            setupPanel.Children.Add(Section("Instrument",
                Labeled("Instrument", instrumentCombo),
                instrumentInfoText));
            setupPanel.Children.Add(Section("Concentrations",
                Labeled("Cell µM", cellConcentrationBox),
                Labeled("Syringe µM", syringeConcentrationBox)));
            setupPanel.Children.Add(Section("Injections",
                Labeled("Count", injectionCountStepper),
                Labeled("Volume µL", injectionVolumeBox),
                autoVolumeCheck,
                smallFirstInjectionCheck,
                injectionInfoText));
            var noiseLevelRow = Labeled("Noise level", FieldWithSuffix(noiseLevelSlider, noiseLevelText, 40));
            noiseLevelRow.MinHeight = 40;
            setupPanel.Children.Add(Section("Simulation", simulateNoiseCheck, noiseLevelRow));
            setupPanel.Children.Add(Section("Tandem",
                tandemCheck,
                Labeled("Segments", tandemSegmentCountStepper)));

            modelPanel.Children.Add(Section("Model", Labeled("Type", modelCombo)));
            modelPanel.Children.Add(Section("Parameters", parameterPanel));
            modelPanel.Children.Add(Section("Options", optionPanel));

            var tabs = Inspector(
                InspectorTab("Setup", setupPanel),
                InspectorTab("Model", modelPanel));

            Content = WorkspaceControlBuilder.Workspace(
                ContentBorder(graph),
                tabs,
                InspectorFooter(Section("Fit",
                    fitButton,
                    statusText)),
                useOuterMargin: true);
        }

        void PopulateSelectors()
        {
            instrumentCombo.Items.Clear();
            foreach (var instrument in instruments)
                instrumentCombo.Items.Add(instrument.GetProperties().Name);
            var defaultInstrument = Array.IndexOf(instruments, AppSettings.DefaultDesignerInstrument);
            instrumentCombo.SelectedIndex = defaultInstrument >= 0 ? defaultInstrument : 0;

            modelCombo.Items.Clear();
            foreach (var model in models)
                modelCombo.Items.Add(model.GetProperties().Name);
            var defaultModel = Array.IndexOf(models, AnalysisModel.OneSetOfSites);
            modelCombo.SelectedIndex = defaultModel >= 0 ? defaultModel : 0;
        }

        void WireEvents()
        {
            instrumentCombo.SelectionChanged += (_, _) => SetupExperiment();
            modelCombo.SelectionChanged += (_, _) => SetupExperiment();
            foreach (var textBox in new[] { cellConcentrationBox, syringeConcentrationBox, injectionVolumeBox })
            {
                textBox.LostFocus += (_, _) => SetupExperiment();
                textBox.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) SetupExperiment();
                };
            }

            injectionCountStepper.ValueChanged += (_, _) => SetupExperiment();
            tandemSegmentCountStepper.ValueChanged += (_, _) => SetupExperiment();

            autoVolumeCheck.IsCheckedChanged += (_, _) => SetupExperiment();
            smallFirstInjectionCheck.IsCheckedChanged += (_, _) => SetupExperiment();
            tandemCheck.IsCheckedChanged += (_, _) => SetupExperiment();
            simulateNoiseCheck.IsCheckedChanged += (_, _) =>
            {
                RefreshNoiseControls();
                UpdateSyntheticData();
            };
            noiseLevelSlider.ValueChanged += (_, _) =>
            {
                RefreshNoiseControls();
                if (simulateNoiseCheck.IsChecked == true)
                    UpdateSyntheticData();
            };
        }

        void RefreshNoiseControls()
        {
            noiseLevelSlider.IsEnabled = simulateNoiseCheck.IsChecked == true;
            noiseLevelText.Text = $"{NoiseMultiplier:0.0}×";
            ToolTip.SetTip(noiseLevelSlider, "Scale simulated measurement noise. 1.0× preserves the standard designer noise level.");
        }

        void SetupExperiment()
        {
            if (isUpdating || isFitting) return;

            try
            {
                isUpdating = true;
                var instrument = Instrument;
                var data = new ExperimentData("ExperimentDesignerData")
                {
                    Name = "Experiment Designer",
                    Instrument = instrument,
                    CellVolume = instrument.GetProperties().StandardCellVolume,
                    CellConcentration = new FloatWithError(ReadDouble(cellConcentrationBox, 10) / 1_000_000.0, 0),
                    SyringeConcentration = new FloatWithError(ReadDouble(syringeConcentrationBox, 100) / 1_000_000.0, 0),
                    MeasuredTemperature = AppSettings.ReferenceTemperature,
                    TargetTemperature = AppSettings.ReferenceTemperature
                };

                var injectionCount = ReadInt(injectionCountStepper, 20);
                injectionCountStepper.Value = injectionCount;
                if (!TryGetInjectionVolume(injectionCount, out var volume))
                {
                    invalidInjectionVolume = true;
                    SetStatus(ExperimentDesignerState.InvalidInjectionVolume);
                    RefreshFitAvailability();
                    return;
                }
                var segmentCount = UseTandem ? ReadInt(tandemSegmentCountStepper, 2) : 1;
                tandemSegmentCountStepper.Value = Math.Max(2, segmentCount);
                tandemSegmentCountStepper.IsEnabled = UseTandem;

                var segments = new List<TandemConcatenation.TandemInjectionSegment>();
                for (var segment = 0; segment < segmentCount; segment++)
                {
                    var segmentStart = data.Injections.Count;
                    for (var i = 0; i < injectionCount; i++)
                    {
                        var injectionId = data.Injections.Count;
                        var isSmall = i == 0 && smallFirstInjectionCheck.IsChecked == true;
                        data.Injections.Add(new InjectionData(data, injectionId, isSmall ? SmallInjectionVolume : volume, 0, !isSmall));
                    }

                    if (UseTandem)
                        segments.Add(new TandemConcatenation.TandemInjectionSegment(segmentStart, injectionCount, $"Load {segment + 1}"));
                }

                if (UseTandem)
                    TandemConcatenation.ProcessInjectionsWithBackMixing(data, segments, DesignerBackMixingSettings());
                else
                    RawDataReader.ProcessInjections(data);

                instrumentInfoText.Text = $"Syringe volume: {instrument.GetProperties().StandardSyringeVolume * LiterToMicroliter:F1} µL\nCell volume: {instrument.GetProperties().StandardCellVolume * LiterToMicroliter:F1} µL";
                ToolTip.SetTip(instrumentCombo, instrument.GetProperties().Name);
                injectionInfoText.Text = InjectionDescription(data);

                // Replace the experiment and model together so a failure keeps the previous simulation.
                var factory = state.CreateFactory(ModelType, data);
                this.data = data;
                this.factory = factory;
                invalidInjectionVolume = false;
                RefreshFitAvailability();
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
                return;
            }
            finally
            {
                isUpdating = false;
            }

            RebuildParameterRows();
            RebuildOptionRows();
            UpdateSyntheticData();
        }

        void RebuildParameterRows()
        {
            parameterPanel.Children.Clear();
            if (factory == null)
            {
                parameterPanel.Children.Add(Text("No parameters."));
                return;
            }

            foreach (var parameter in factory.GetExposedParameters())
            {
                parameterPanel.Children.Add(AnalysisParameterRowBuilder.BuildDesigner(
                    parameter,
                    apply: ApplyUserParameter,
                    setStatus: SetStatus,
                    isUpdating: () => isUpdating,
                    options: factory.GetExposedModelOptions()));
            }
        }

        internal void ApplyUserParameter(ParameterType key, double value)
        {
            if (isFitting || factory == null) return;

            state.RememberParameter(key, value);
            state.ApplyParameters(factory);
            UpdateSyntheticData();
        }

        void ApplyUserOption(ExperimentAttribute option)
        {
            if (isFitting || factory == null) return;

            var parameterKeys = factory.GetExposedParameters().Select(parameter => parameter.Key).ToList();
            state.RememberOption(option);
            factory.SetModelOption(option);
            if (option.Key == AttributeKey.UseSyringeActiveFraction
                || !parameterKeys.SequenceEqual(factory.GetExposedParameters().Select(parameter => parameter.Key)))
            {
                state.ApplyParameters(factory);
                RebuildParameterRows();
            }
            if (option.Key == AttributeKey.UseSyringeActiveFraction)
                RebuildOptionRows();
            UpdateSyntheticData();
        }

        void RebuildOptionRows()
        {
            optionPanel.Children.Clear();
            if (factory == null || factory.GetExposedModelOptions().Count == 0)
            {
                optionPanel.Children.Add(Text("No model options for this model."));
                return;
            }

            foreach (var option in factory.GetExposedModelOptions())
                optionPanel.Children.Add(BuildOptionRow(option.Key, option.Value));
        }

        Control BuildOptionRow(AttributeKey key, ExperimentAttribute option)
        {
            var properties = key.GetProperties();
            var optionType = properties?.Type ?? ExperimentAttribute.AttributeType.String;
            var options = factory!.GetExposedModelOptions();
            var useSyringeCorrection = options.TryGetValue(AttributeKey.UseSyringeActiveFraction, out var syringeOption)
                && syringeOption.BoolValue;
            var enabled = ModelOptionCatalog.IsOptionEnabled(key, useSyringeCorrection);
            var title = WorkspaceControlBuilder.MarkdownText(key switch
            {
                AttributeKey.PreboundLigandConc => "Total competitor concentration",
                AttributeKey.PreboundLigandAffinity => "Ligand affinity",
                AttributeKey.PreboundLigandEnthalpy => "Ligand enthalpy",
                _ => option.GetDisplayName()
            });
            title.FontWeight = FontWeight.SemiBold;
            AppTheme.Bind(title, TextBlock.ForegroundProperty, enabled ? AppTheme.PrimaryText : AppTheme.MutedText);
            if (!string.IsNullOrWhiteSpace(properties?.ToolTip))
                ToolTip.SetTip(title, properties?.ToolTip);

            Control editor = key switch
            {
                AttributeKey.PreboundLigandConc or AttributeKey.PreboundLigandAffinity or AttributeKey.PreboundLigandEnthalpy =>
                    ModelOptionRowBuilder.BuildDesignerCompetitorEditor(option, (_, copy) => ApplyUserOption(copy), SetStatus),
                AttributeKey.SequentialSiteCount =>
                    ModelOptionRowBuilder.BuildDesignerSequentialSiteCountEditor(option, (_, copy) => ApplyUserOption(copy), SetStatus),
                AttributeKey.NumberOfSites1 or AttributeKey.NumberOfSites2 => StoichiometryOptionEditor(option),
                _ => optionType switch
                {
                    ExperimentAttribute.AttributeType.Bool => BoolOptionEditor(option),
                    ExperimentAttribute.AttributeType.Int => NumericOptionEditor(option, option.IntValue.ToString(CultureInfo.CurrentCulture), integer: true),
                    ExperimentAttribute.AttributeType.Double => NumericOptionEditor(option, option.DoubleValue.ToInputText(), integer: false),
                    ExperimentAttribute.AttributeType.Parameter => NumericOptionEditor(option, option.ParameterValue.Value.ToInputText(), integer: false, parameter: true),
                    ExperimentAttribute.AttributeType.ParameterAffinity => NumericOptionEditor(option, option.ParameterValue.Value.ToInputText(), integer: false, parameter: true),
                    ExperimentAttribute.AttributeType.ParameterConcentration => NumericOptionEditor(option, option.ParameterValue.Value.ToInputText(), integer: false, parameter: true),
                    ExperimentAttribute.AttributeType.String => StringOptionEditor(option),
                    _ => Text("Read-only: " + option.GetDisplayValue())
                }
            };

            editor.IsEnabled = enabled;
            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(title);
            panel.Children.Add(editor);
            var border = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 0, 0, 8),
                Child = panel
            };
            AppTheme.Bind(border, Border.BorderBrushProperty, AppTheme.SectionBorder);
            return border;
        }

        Control BoolOptionEditor(ExperimentAttribute option)
        {
            var tooltip = option.Key == AttributeKey.LockDuplicateParameter
                ? option.Key.GetProperties().ToolTip : "Enable or disable this model option.";
            var check = Check("Enabled", option.BoolValue, tooltip);
            check.IsCheckedChanged += (_, _) =>
            {
                var copy = option.Copy();
                copy.BoolValue = check.IsChecked == true;
                ApplyUserOption(copy);
            };
            return check;
        }

        Control StoichiometryOptionEditor(ExperimentAttribute option)
        {
            var presets = StoichiometryOptions.Presets;
            var combo = Combo(presets.Select(preset => preset.Title).ToArray());
            var currentFactor = option.DoubleValue > 0 ? option.DoubleValue : option.IntValue;
            var selectedPreset = StoichiometryOptions.GetClosest(currentFactor);
            combo.SelectedIndex = Math.Max(0, presets.ToList().FindIndex(preset => preset.Preset == selectedPreset.Preset));
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex < 0 || combo.SelectedIndex >= presets.Count) return;

                var copy = option.Copy();
                copy.DoubleValue = presets[combo.SelectedIndex].Factor;
                ApplyUserOption(copy);
            };
            return combo;
        }

        Control StringOptionEditor(ExperimentAttribute option)
        {
            var box = TextBox(option.StringValue ?? "");
            box.LostFocus += (_, _) =>
            {
                var copy = option.Copy();
                copy.StringValue = box.Text ?? "";
                ApplyUserOption(copy);
            };
            return box;
        }

        Control NumericOptionEditor(ExperimentAttribute option, string text, bool integer, bool parameter = false)
        {
            var box = TextBox(text);
            box.LostFocus += (_, _) =>
            {
                var copy = option.Copy();
                if (integer)
                {
                    if (!int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var value))
                    {
                        SetStatus("Invalid option value.");
                        return;
                    }
                    copy.IntValue = value;
                }
                else
                {
                    if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value))
                    {
                        SetStatus("Invalid option value.");
                        return;
                    }

                    if (parameter) copy.ParameterValue = new FloatWithError(value);
                    else copy.DoubleValue = value;
                }

                ApplyUserOption(copy);
            };
            return box;
        }

        void UpdateSyntheticData()
        {
            if (isFitting || invalidInjectionVolume || factory == null || data == null) return;

            try
            {
                RegenerateSyntheticData();
                SetStatus("Synthetic experiment updated.");
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
            }
        }

        internal void RegenerateSyntheticData()
        {
            if (factory == null || data == null)
                throw new InvalidOperationException("The synthetic experiment is not ready.");

            factory.BuildModel();
            SimulateSyntheticData();
        }

        void SimulateSyntheticData()
        {
            if (data?.Model == null) return;

            data.Model.Solution = SolutionInterface.FromModel(data.Model, SolverConvergence.ReportStopped(DateTime.Now));
            foreach (var injection in data.Injections)
            {
                var injectionMass = IsSmallInitialInjection(injection) ? injection.InjectionMass * 0.8 : injection.InjectionMass;
                var enthalpy = data.Model.EvaluateEnthalpy(injection.ID);
                var noise = simulateNoiseCheck.IsChecked == true
                    ? NoiseMultiplier * 2000 / Math.Sqrt(Math.Max(1e-30, injection.InjectionMass * Math.Pow(10, 11)))
                    : 0;
                var heat = injectionMass * Sample(new FloatWithError(enthalpy, noise));
                injection.SetPeakArea(new FloatWithError(heat));
            }

            graph.SetSource(data, null);
        }

        internal SingleModelFactory CreateFitFactory()
        {
            if (factory == null || data == null)
                throw new InvalidOperationException("The synthetic experiment is not ready.");

            factory.BuildModel();
            var fitData = data.GetSynthClone(new ModelCloneOptions
            {
                ErrorEstimationMethod = ErrorEstimationMethod.None
            });
            var fitFactory = new SingleModelFactory(ModelType, useStoredOptions: false);
            fitFactory.InitializeModel(fitData);
            foreach (var option in factory.GetExposedModelOptions().Values)
                fitFactory.SetModelOption(option.Copy());
            fitFactory.Model.SetModelOptions();
            foreach (var parameter in factory.GetExposedParameters())
                fitFactory.Model.Parameters.AddOrUpdateParameter(parameter.Copy());
            fitFactory.BuildModel();
            return fitFactory;
        }

        void FitSyntheticData()
        {
            if (isFitting || invalidInjectionVolume || factory == null || data?.Model == null) return;
            fittingActivity = ProcessingActivity.TryBegin();
            if (fittingActivity == null) return;
            using var ownership = fittingActivity.Enter();

            try
            {
                RegenerateSyntheticData();
                var fitFactory = CreateFitFactory();
                var solver = SolverInterface.Initialize(fitFactory);
                solver.CanCreateAnalysisResult = false;
                solver.SolverToleranceModifier = 2;
                solver.ErrorEstimationMethod = simulateNoiseCheck.IsChecked == true ? ErrorEstimationMethod.BootstrapResiduals : ErrorEstimationMethod.None;
                solver.BootstrapIterations = 50;
                solver.UseErrorWeightedFitting = FittingOptionsController.UseErrorWeightedFitting;
                if (solver is Solver singleSolver)
                {
                    singleSolver.Model.ModelCloneOptions.IncludeConcentrationErrorsInBootstrap = true;
                    singleSolver.Model.ModelCloneOptions.EnableAutoConcentrationVariance = false;
                }

                BeginFit(solver);
                solver.Analyze();
            }
            catch (Exception ex)
            {
                EndFit();
                SetStatus(ex.Message);
            }
        }

        /// <summary>
        /// Locks the designer inputs before the fit starts. Disabling the containers keeps each
        /// control's own enabled state, which therefore returns unchanged when the fit ends.
        /// </summary>
        internal void BeginFit(SolverInterface solver)
        {
            fittingSolver = solver;
            isFitting = true;
            setupPanel.IsEnabled = false;
            modelPanel.IsEnabled = false;
            CalculationControlAvailability.Update(fitButton, false);
            SetStatus("Fitting synthetic experiment...");
        }

        void EndFit()
        {
            fittingSolver = null;
            isFitting = false;
            setupPanel.IsEnabled = true;
            modelPanel.IsEnabled = true;
            fittingActivity?.Dispose();
            fittingActivity = null;
            RefreshFitAvailability();
        }

        void OnCalculationActivityChanged(object? sender, EventArgs e)
        {
            if (Dispatcher.UIThread.CheckAccess()) RefreshFitAvailability();
            else Dispatcher.UIThread.Post(RefreshFitAvailability);
        }

        void RefreshFitAvailability() => CalculationControlAvailability.Update(fitButton, !isFitting && !invalidInjectionVolume);

        void OnFittingCompleted(object? sender, FittingCompletion completion)
        {
            if (fittingSolver == null || !ReferenceEquals(sender, fittingSolver)) return;

            var fittedSolution = (sender as Solver)?.Model?.Solution;
            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(sender, fittingSolver)) return;

                EndFit();
                if (isClosed) { SolverInterface.FittingCompleted -= OnFittingCompleted; return; }
                graph.SetSource(data, fittedSolution);
                SetStatus(UncertaintyEstimationPresentation.CompletionMessages(completion.Solver,
                    completion.Convergence, completion.Elapsed).First().Text);
            });
        }

        bool TryGetInjectionVolume(int injectionCount, out double volume)
        {
            if (autoVolumeCheck.IsChecked == true)
            {
                var syringeVolume = Instrument.GetProperties().StandardSyringeVolume;
                volume = smallFirstInjectionCheck.IsChecked == true
                    ? (syringeVolume - SmallInjectionVolume) / Math.Max(1, injectionCount - 1)
                    : syringeVolume / injectionCount;
                injectionVolumeBox.Text = (Math.Floor(volume * 10_000_000) / 10_000_000 * LiterToMicroliter).ToInputText();
                injectionVolumeBox.IsEnabled = false;
                return true;
            }

            injectionVolumeBox.IsEnabled = true;
            var valid = ExperimentDesignerState.TryReadInjectionVolumeMicroliters(injectionVolumeBox.Text, out var microliters);
            volume = microliters * MicroliterToLiter;
            return valid;
        }

        TandemConcatenation.BackMixingSettings DesignerBackMixingSettings()
        {
            return new TandemConcatenation.BackMixingSettings
            {
                UseBackMixingMethod = true,
                DidRemoveOverflow = true,
                DeadVolume = Instrument.GetProperties().DeadVolume,
                MixingFraction = DesignerTandemMixingFraction,
                RemoveOverflowVolume = 0
            };
        }

        bool IsSmallInitialInjection(InjectionData injection)
        {
            if (smallFirstInjectionCheck.IsChecked != true) return false;
            if (data?.Segments != null)
                return data.Segments.Any(segment => segment.FirstInjectionID == injection.ID);
            return injection.ID == 0;
        }

        bool UseTandem => tandemCheck.IsChecked == true;

        static string InjectionDescription(ExperimentData data)
        {
            if (data.Injections.Count == 0) return "";

            var groups = data.Injections
                .GroupBy(injection => injection.Volume)
                .Select(group => $"{group.Count()} x {ExperimentDesignerState.FormatInjectionVolume(group.Key)} µL");
            return string.Join(", ", groups);
        }

        static int ReadInt(NumericUpDown stepper, int fallback)
        {
            return decimal.ToInt32(Math.Clamp(stepper.Value ?? fallback, stepper.Minimum, stepper.Maximum));
        }

        static double ReadDouble(TextBox box, double fallback)
        {
            return double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                ? value
                : fallback;
        }

        double Sample(FloatWithError value)
        {
            if (value.SD <= 0) return value.Value;

            var u1 = 1.0 - random.NextDouble();
            var u2 = 1.0 - random.NextDouble();
            var normal = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
            return value.Value + normal * value.SD;
        }

        void SetStatus(string message)
        {
            statusText.Text = message ?? "";
        }
    }
}
