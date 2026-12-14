using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using AnalysisITC;
using AnalysisITC.Core.Analysis;
using AnalysisITC.Core.Application;
using AnalysisITC.Core.Data;
using AnalysisITC.Core.DataReaders;
using AnalysisITC.Core.Numerics;
using AnalysisITC.Core.Processing;
using AnalysisITC.Platform;
using AnalysisITC.Platform.MacOS;

// Drives the native action and real sheet with Cocoa continuations, without an app bundle.
static class TandemCreationTests
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly List<string> failures = new List<string>();
    static readonly List<Exception> escaped = new List<Exception>();
    static readonly Notifications notifications = new Notifications();

    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    static int Main(string[] args)
    {
        NSApplication.Init();
        var dispatcher = PlatformServices.MainThreadDispatcher;
        var messages = AppEventHandler.ShowAppMessage;
        var notificationService = PlatformServices.AppNotificationService;
        var context = SynchronizationContext.Current;
        try
        {
            PlatformServices.RegisterMainThreadDispatcher(new MacMainThreadDispatcher());
            PlatformServices.RegisterAppNotificationService(notifications);
            var cocoaContext = context ?? (SynchronizationContext)Activator.CreateInstance(
                typeof(NSApplication).Assembly.GetType("AppKit.AppKitSynchronizationContext", true), true);
            SynchronizationContext.SetSynchronizationContext(new CapturingContext(cocoaContext));
            Check(NSThread.IsMain, "harness must run on the main thread");
            DocumentDirtyTracker.Initialize();
            ManualMixingRange(args[1]);
            SourceEligibility();
            CreationFailure(mode: 2, criterion: 0);
            CreationFailure(mode: 2, criterion: 1);
            CreationFailure(mode: 0, criterion: 0);
            CreationFailure(mode: 1, criterion: 0);
            SuccessfulCreation(0);
            SuccessfulCreation(1);
            SuccessfulAutomaticCreation(0, TandemMixingCriterion.OneSiteFit, args[1]);
            SuccessfulAutomaticCreation(1, TandemMixingCriterion.ModelFree, args[1]);
            InvalidDeadVolume();
            SuccessfulCreation(0, "NaN");
            SuccessfulCreation(1, "0", 0);
            SuccessfulCreation(1, "1e40", 1e34);
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("da-DK");
                SuccessfulCreation(1, "80,5", 80.5e-6);
                SuccessfulCreation(1, "80.5", 80.5e-6);
            }
            finally { CultureInfo.CurrentCulture = culture; }
            foreach (var error in escaped) failures.Add("Exception escaped native action: " + error);
            foreach (var failure in failures) Console.Error.WriteLine("FAIL: " + failure);
            if (failures.Count != 0) return 1;
            Console.WriteLine("PASS: native tandem creation, automatic mixing and bootstrap controls");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL: " + error); return 1; }
        finally
        {
            DataManager.Clear(DataClearMode.ResetSession);
            AppEventHandler.ShowAppMessage = messages;
            PlatformServices.RegisterMainThreadDispatcher(dispatcher);
            PlatformServices.RegisterAppNotificationService(notificationService);
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    static void ManualMixingRange(string storyboardPath)
    {
        new Class(typeof(ExperimentMergerViewController));
        new Class(typeof(ToggleSelectTableView));
        new Class(typeof(ExperimentMergerListViewCell));
        using (var resources = NSBundle.FromPath(System.IO.Path.GetDirectoryName(storyboardPath)))
        using (var storyboard = NSStoryboard.FromName("Main", resources))
        using (var controller = (ExperimentMergerViewController)storyboard.InstantiateControllerWithIdentifier("NSViewController-Z6E-PS-hGv"))
        {
            Check(controller.View != null, "merger view loads");
            foreach (var prefix in new[] { "", "Second", "Third" })
            {
                var slider = Outlet<NSSlider>(controller, prefix + "BackMixingSliderControl");
                var label = Outlet<NSTextField>(controller, prefix + "BackMixFracLabel");
                foreach (var fraction in new[] { 0.0, 0.75, 1.0 })
                {
                    slider.DoubleValue = fraction;
                    slider.SendAction(slider.Action, slider.Target);
                    Check(slider.DoubleValue == fraction && label.DoubleValue == fraction,
                        prefix + " manual back-mixing slider and label should accept " + fraction);
                }
            }
        }
    }

    static void SourceEligibility()
    {
        using (var fixture = new Fixture(mode: 0, criterion: 0, baselineCorrected: false))
        {
            Check(Outlet<NSTableView>(fixture.Controller, "MergeTableView").RowCount == 0,
                "the merger listed unprocessed thermograms");
            Check(!Outlet<NSButton>(fixture.Controller, "MergeButtonControl").Enabled,
                "the merger admitted unprocessed thermograms");
        }
    }

    static void CreationFailure(int mode, int criterion)
    {
        using (var fixture = new Fixture(mode, criterion))
        {
            var controller = fixture.Controller;
            var draft = Draft(controller);
            var revision = Revision();
            var controls = controller.View.Subviews.OfType<NSControl>().ToDictionary(c => c, c => c.Enabled);
            var automatic = mode == 2;
            var prefix = "mode=" + mode + ", criterion=" + criterion;
            var processingCompletions = 0;
            EventHandler completed = (sender, _) =>
            {
                var data = sender as ExperimentData;
                if (automatic || data == null || !data.IsTandemExperiment) return;
                // IntegratePeaksCore and DidProcessDataCore each publish. Throw
                // from the latter, after the awaited baseline computation.
                if (++processingCompletions % 2 == 0)
                    throw new InvalidOperationException("Injected tandem processing publication failure");
            };
            DataProcessor.ProcessingCompleted += completed;
            try
            {
                for (var attempt = 1; attempt <= 2; attempt++)
                {
                    var dialogs = 0;
                    var following = Experiment("following");
                    following.Processor.InitializeBaseline(BaselineInterpolatorTypes.Polynomial);
                    ((PolynomialLeastSquaresInterpolator)following.Processor.Interpolator).Degree = 0;
                    Task followingTask = null;
                    var errorsBefore = escaped.Count;
                    AppEventHandler.ShowAppMessage = (sender, error) =>
                    {
                        dialogs++;
                        var operation = sender as ProcessingOperation;
                        Expect(NSThread.IsMain, prefix + ": error presentation left the main thread");
                        Expect(operation != null && ReferenceEquals(operation, ProcessingActivity.Current)
                            && ProcessingActivity.IsCurrentOperation(operation.Id) && ProcessingActivity.IsBusy,
                            prefix + ": error presentation lost operation ownership");
                        Expect(IsCreating(controller) && !Outlet<NSButton>(controller, "MergeButtonControl").Enabled,
                            prefix + ": creation controls restored before error presentation");
                        if (automatic)
                            Expect(controls.Keys.All(c => !c.Enabled), prefix + ": automatic scan controls restored too early");
                        Expect(error.Message.Contains(automatic
                            ? "All included injections must be integrated"
                            : "Injected tandem processing publication failure"), prefix + ": wrong handled error");
                        Expect(ReferenceEquals(controller.PresentingViewController, fixture.Presenter),
                            prefix + ": merger closed on failure");
                        Expect(followingTask != null && !followingTask.IsCompleted,
                            prefix + ": following work was not queued before presentation");
                        PumpFor(TimeSpan.FromMilliseconds(75));
                        Expect(ReferenceEquals(operation, ProcessingActivity.Current) && ProcessingActivity.IsBusy
                            && followingTask != null && !followingTask.IsCompleted
                            && !following.Processor.BaselineCompleted && !following.Processor.IntegrationCompleted,
                            prefix + ": following work ran inside the error's nested event loop");
                        Expect(IsCreating(controller) && !Outlet<NSButton>(controller, "MergeButtonControl").Enabled,
                            prefix + ": nested event loop restored creation eligibility");
                    };

                    fixture.Create();
                    // This call is outside the async action's execution context,
                    // so it queues as an unrelated operation instead of joining.
                    Check(ProcessingActivity.Current == null && ProcessingActivity.IsBusy,
                        prefix + ": fixture did not start an independent action");
                    followingTask = following.Processor.ProcessData();
                    Check(!followingTask.IsCompleted, prefix + ": following work did not wait for creation");
                    PumpUntil(() => !ProcessingActivity.IsBusy && followingTask.IsCompleted, prefix + ": work did not drain");
                    followingTask.GetAwaiter().GetResult();
                    PumpFor(TimeSpan.FromMilliseconds(25));
                    Expect(dialogs == 1 && escaped.Count == errorsBefore,
                        prefix + ": expected exactly one handled error without an escaping exception, attempt=" + attempt);
                    Expect(!IsCreating(controller) && controls.All(c => c.Key.Enabled == c.Value),
                        prefix + ": original control availability was not restored");
                    Expect(Draft(controller) == draft, prefix + ": failure changed selections or settings");
                    Expect(DataManager.Data.SequenceEqual(fixture.Sources)
                        && !DocumentDirtyTracker.IsDirty && Revision() == revision,
                        prefix + ": failed creation published data or changed document dirty state");
                    Expect(fixture.Sources.All(s => s.Processor.BaselineCompleted && s.Injections.All(i => !i.IsIntegrated)),
                        prefix + ": creation changed processing on its sources");
                    Expect(ReferenceEquals(controller.PresentingViewController, fixture.Presenter)
                        && notifications.Count == fixture.InitialNotifications,
                        prefix + ": failed creation dismissed the sheet or sent success notification");
                    Expect(following.Processor.BaselineCompleted && following.Processor.IntegrationCompleted,
                        prefix + ": queued work did not finish after error presentation");
                    Console.WriteLine(prefix + ", attempt=" + attempt + ": dialogs=" + dialogs
                        + ", escaped=" + (escaped.Count - errorsBefore) + ", queued processing completed");
                }
                if (!automatic)
                    Expect(processingCompletions == 4, prefix + ": processing failure did not reach both awaited completion publications");
            }
            finally { DataProcessor.ProcessingCompleted -= completed; }
        }
    }

    static void InvalidDeadVolume()
    {
        foreach (var mode in new[] { 1, 2 })
        using (var fixture = new Fixture(mode, 0))
        {
            var controller = fixture.Controller;
            var field = Outlet<NSTextField>(controller, "DeadVolumeTextField");
            var settings = (TandemConcatenation.BackMixingSettings)typeof(ExperimentMergerViewController)
                .GetProperty("MergeSettings", Instance).GetValue(controller);
            var previous = settings.Copy();
            var revision = Revision();
            var availability = controller.View.Subviews.OfType<NSControl>().ToDictionary(c => c, c => c.Enabled);
            foreach (var text in new[] { "", "abc", "80 uL", "-1", "NaN", "Infinity", "-Infinity", "1e999" })
            {
                field.StringValue = text;
                var draft = Draft(controller);
                var errorsBefore = escaped.Count;
                var dialogs = 0;
                AppEventHandler.ShowAppMessage = (_, error) =>
                {
                    dialogs++;
                    Expect(error.Message.Contains("Dead volume"), "invalid dead volume must identify its field");
                };
                fixture.Create();
                PumpUntil(() => !ProcessingActivity.IsBusy && !IsCreating(controller), "invalid dead volume did not finish");
                Expect(dialogs == 1 && escaped.Count == errorsBefore, "invalid dead volume must produce one handled error");
                Expect(Draft(controller) == draft && ReferenceEquals(controller.PresentingViewController, fixture.Presenter),
                    "invalid dead volume must preserve the sheet and drafts");
                Expect(availability.All(c => c.Key.Enabled == c.Value), "invalid dead volume must restore controls");
                Expect(DataManager.Data.SequenceEqual(fixture.Sources) && !DocumentDirtyTracker.IsDirty && Revision() == revision,
                    "invalid dead volume must not publish or dirty the document");
                Expect(settings.DeadVolume == previous.DeadVolume && settings.MixingFraction == previous.MixingFraction
                    && settings.DidRemoveOverflow == previous.DidRemoveOverflow,
                    "invalid dead volume must not assign merge settings");
                Expect(notifications.Count == fixture.InitialNotifications, "invalid dead volume must not send success notification");
            }
            // Correct the same draft and create successfully after either mode's validation failure.
            field.StringValue = "80";
            Outlet<NSSegmentedControl>(controller, "MergeMethodControl").SelectedSegment = 1;
            typeof(ExperimentMergerViewController).GetMethod("MergeMethodControlAction", Instance)
                .Invoke(controller, new object[] { Outlet<NSSegmentedControl>(controller, "MergeMethodControl") });
            AppEventHandler.ShowAppMessage = (_, error) => failures.Add("Corrected dead volume failed: " + error.Message);
            fixture.Create();
            PumpUntil(() => !ProcessingActivity.IsBusy && !IsCreating(controller), "corrected dead volume did not finish");
            Expect(DataManager.Data.Count() == 3 && controller.PresentingViewController == null,
                "corrected dead volume must publish and dismiss the same sheet");
        }
    }

    static void SuccessfulCreation(int mode, string deadVolume = "80", double expectedVolume = 80e-6)
    {
        using (var fixture = new Fixture(mode, 0))
        {
            Outlet<NSTextField>(fixture.Controller, "DeadVolumeTextField").StringValue = deadVolume;
            var dialogs = 0;
            AppEventHandler.ShowAppMessage = (_, error) => { dialogs++; failures.Add("Unexpected success-path error: " + error.Message); };
            fixture.Create();
            PumpUntil(() => !ProcessingActivity.IsBusy && !IsCreating(fixture.Controller), "successful creation did not finish");
            PumpUntil(() => fixture.Controller.PresentingViewController == null, "successful creation did not dismiss sheet");
            var merged = DataManager.Data.Except(fixture.Sources).Single();
            if (mode != 0)
            {
                var settings = (TandemConcatenation.BackMixingSettings)typeof(ExperimentMergerViewController)
                    .GetProperty("MergeSettings", Instance).GetValue(fixture.Controller);
                Expect(Math.Abs(settings.DeadVolume - expectedVolume) <= Math.Abs(expectedVolume) * 1e-14,
                    "valid dead volume must retain its double-precision value in liters");
                Expect(merged.Injections.All(i => !double.IsNaN(i.ActualCellConcentration)
                    && !double.IsInfinity(i.ActualCellConcentration) && !double.IsNaN(i.ActualTitrantConcentration)
                    && !double.IsInfinity(i.ActualTitrantConcentration)), "valid dead volume must produce finite concentrations");
            }
            Expect(dialogs == 0 && merged.IsTandemExperiment && merged.Processor.BaselineCompleted
                && merged.Processor.IntegrationCompleted && merged.Processor.IsLocked && DocumentDirtyTracker.IsDirty,
                "mode=" + mode + ": successful tandem was not processed and published");
            Expect(merged.Processor.Interpolator.Baseline.All(sample => sample.Value == 0),
                "mode=" + mode + ": merged baseline was not zero");
            Expect(merged.TandemSourceExperimentIds.SequenceEqual(fixture.Sources.Select(s => s.UniqueID)),
                "mode=" + mode + ": successful tandem lost source order");
            Expect(notifications.Count == fixture.InitialNotifications + 1
                && notifications.Title == "Tandem mixing finished" && notifications.Message == "The merged experiment is ready.",
                "mode=" + mode + ": successful tandem did not send its completion notification");
            Console.WriteLine("mode=" + mode + ": success processed, published, notified and dismissed");
        }
    }

    static void SuccessfulAutomaticCreation(int criterionIndex, TandemMixingCriterion criterion, string storyboardPath)
    {
        var read = FTXTCReader.ReadPath("AnalysisITC.Tests/Tandem/280-430-D2mut-1p6mM-JNK-200uM-1_process2.ftxtc");
        PumpUntil(() => read.IsCompleted, "automatic merge sources did not load");
        var sources = read.GetAwaiter().GetResult().OfType<ExperimentData>().Take(2).ToArray();
        foreach (var source in sources)
            foreach (var injection in source.Injections)
                injection.SetPeakArea(new FloatWithError(1e-6));
        var previousMethod = AppSettings.DilutionCalculationMethod;
        AppSettings.DilutionCalculationMethod = DilutionMethod.DiscreteDisplacement;
        try
        {
            using (var fixture = new Fixture(2, criterionIndex, sources: sources))
            {
                AppEventHandler.ShowAppMessage = (_, error) => failures.Add("Automatic creation error: " + error.Message);
                fixture.Create();
                PumpUntil(() => !ProcessingActivity.IsBusy && !IsCreating(fixture.Controller), "automatic creation did not finish");
                var merged = DataManager.Data.Except(fixture.Sources).Single();
                Expect(merged.TandemMergeInfo?.Criterion == criterion && merged.Processor.IsLocked,
                    "automatic creation must publish the chosen criterion with integrated data");
                Expect(merged.Injections[1].PeakArea.Value != 1e-6,
                    "automatic creation must integrate the stitched trace");
                CheckTandemMixingFitControl(merged, storyboardPath);
            }
        }
        finally { AppSettings.DilutionCalculationMethod = previousMethod; }
    }

    static void CheckTandemMixingFitControl(ExperimentData merged, string storyboardPath)
    {
        var type = typeof(DataAnalysisViewController);
        new Class(type);
        new Class(typeof(AnalysisGraphView));
        new Class(typeof(WorkspaceTabControl));
        new Class(type.Assembly.GetType("AnalysisITC.UI.MacOS.CustomViews.AnalysisFitSummaryView", true));
        using (var resources = NSBundle.FromPath(System.IO.Path.GetDirectoryName(storyboardPath)))
        using (var storyboard = NSStoryboard.FromName("Main", resources))
        using (var controller = (DataAnalysisViewController)storyboard.InstantiateControllerWithIdentifier("DataAnalysisViewController"))
        using (var window = new NSWindow(new CGRect(0, 0, 800, 600), NSWindowStyle.Titled, NSBackingStore.Buffered, false))
        {
            window.ContentViewController = controller;
            DataManager.SelectIndex(DataManager.SourceItems.ToList().IndexOf(merged));
            var error = (NSPopUpButton)type.GetProperty("ErrorMethodControl", Instance).GetValue(controller);
            var mixing = (NSButton)type.GetProperty("TandemMixingControl", Instance).GetValue(controller);

            var previousMethod = FittingOptionsController.ErrorEstimationMethod;
            var previousIterations = FittingOptionsController.BootstrapIterations;
            var previousConcentration = FittingOptionsController.IncludeConcentrationVariance;
            var previousAlgorithm = FittingOptionsController.Algorithm;
            var previousWeights = FittingOptionsController.UseErrorWeightedFitting;
            var previousUnlock = FittingOptionsController.UnlockBootstrapParameters;
            var previousPooling = FittingOptionsController.PoolBootstrapResiduals;
            try
            {
                Check(controller.Workspace.TryRebuild(), "automatic tandem must be ready to fit");
                error.SelectItem((int)ErrorEstimationMethod.BootstrapResiduals);
                Check(error.SendAction(error.Action, error.Target), "bootstrap method action must dispatch");
                Check(!mixing.Superview.Hidden && mixing.Enabled && mixing.State == NSCellStateValue.Off,
                    "eligible tandem checkbox must appear and default off");
                Console.WriteLine("Checking visible tandem fit row layout");
                controller.View.LayoutSubtreeIfNeeded();
                CheckFitCheckboxLayout(mixing);

                var regular = DataManager.Data.First(data => !data.IsTandemExperiment);
                mixing.PerformClick(mixing);
                DataManager.SelectIndex(DataManager.SourceItems.ToList().IndexOf(regular));
                Check(mixing.Superview.Hidden, "tandem propagation should hide for a regular experiment");
                DataManager.SelectIndex(DataManager.SourceItems.ToList().IndexOf(merged));
                Check(!mixing.Superview.Hidden && mixing.State == NSCellStateValue.On,
                    "returning to eligible tandem data must restore the checked state");
                mixing.PerformClick(mixing);

                var apply = type.GetMethod("ApplyInspectorSettings", Instance);
                foreach (var requested in new[] { true, false })
                {
                    mixing.PerformClick(mixing);
                    Check(controller.Workspace.ReestimateTandemMixing == requested,
                        "clicking the tandem checkbox must update the workspace");
                    Check(controller.Workspace.TryRebuild() && controller.Workspace.ReestimateTandemMixing == requested,
                        "tandem checkbox choice must survive a fit setup rebuild");
                    Check((bool)apply.Invoke(controller, null), "fit settings must be valid");
                    var solver = (Solver)controller.Workspace.PrepareForSolve(false);
                    Check(solver.Model.ModelCloneOptions.ReestimateTandemMixing == requested,
                        "prepared fit did not capture the current tandem checkbox");
                }

                mixing.PerformClick(mixing);
                var row = mixing.Superview;
                var inspector = (NSStackView)row.Superview;
                var concentration = (NSButton)type.GetProperty("IncludeConcErrorControl", Instance).GetValue(controller);
                var summaryLine = inspector.ArrangedSubviews.SkipWhile(view => view != row).Skip(1).First();
                var visibleGap = concentration.Superview.Frame.Top - summaryLine.Frame.Bottom;
                var rowHeight = row.Frame.Height;
                error.SelectItem((int)ErrorEstimationMethod.LeaveOneOut);
                Check(error.SendAction(error.Action, error.Target), "leave-one-out method action must dispatch");
                Console.WriteLine("Checking collapsed tandem fit row layout");
                controller.View.LayoutSubtreeIfNeeded();
                Check(mixing.Superview.Hidden && !mixing.Enabled, "leave-one-out must hide tandem propagation");
                var hiddenGap = concentration.Superview.Frame.Top - summaryLine.Frame.Bottom;
                Check(rowHeight > 0 && visibleGap - hiddenGap >= rowHeight,
                    "the hidden tandem row must release its space in the fit inspector");
                error.SelectItem((int)ErrorEstimationMethod.BootstrapResiduals);
                Check(error.SendAction(error.Action, error.Target), "bootstrap method action must dispatch again");
                Check(!mixing.Superview.Hidden && mixing.State == NSCellStateValue.On,
                    "returning to bootstrap must restore the tandem checkbox choice");

                var pooling = (NSButton)type.GetProperty("PoolResidualsControl", Instance).GetValue(controller);
                var mode = (NSSegmentedControl)type.GetProperty("AnalysisModeControl", Instance).GetValue(controller);
                regular.Include = true;
                mode.SelectedSegment = 1;
                controller.Workspace.SetGlobalMode(true);
                controller.Workspace.SetConstraint(ParameterType.Affinity1, VariableConstraint.SameForAll, rebuild: false);
                Check(controller.Workspace.TryRebuild(new[] { merged, regular }), "joint tandem fit must be ready");
                type.GetField("inspectorPreviewContext", Instance).SetValue(controller, null);
                type.GetMethod("RefreshBootstrapOptionAvailability", Instance).Invoke(controller, null);
                Console.WriteLine("Checking visible pooling fit row layout");
                controller.View.LayoutSubtreeIfNeeded();
                Check(!pooling.Superview.Hidden, "pooling should appear for a joint fit");
                CheckFitCheckboxLayout(pooling);
            }
            finally
            {
                FittingOptionsController.ErrorEstimationMethod = previousMethod;
                FittingOptionsController.BootstrapIterations = previousIterations;
                FittingOptionsController.IncludeConcentrationVariance = previousConcentration;
                FittingOptionsController.Algorithm = previousAlgorithm;
                FittingOptionsController.UseErrorWeightedFitting = previousWeights;
                FittingOptionsController.UnlockBootstrapParameters = previousUnlock;
                FittingOptionsController.PoolBootstrapResiduals = previousPooling;
            }
        }
    }

    static void CheckFitCheckboxLayout(NSButton button)
    {
        var row = button.Superview;
        var inspector = row.Superview;
        var image = ((NSButtonCell)button.Cell).ImageRectForBounds(button.Bounds);
        var imageInInspector = button.ConvertRectToView(image, inspector);
        var buttonInInspector = button.ConvertRectToView(button.Bounds, inspector);
        Check(Math.Abs((double)(row.Frame.Width - inspector.Bounds.Width)) < 1
            && buttonInInspector.Left <= inspector.Bounds.Left
            && buttonInInspector.Right >= inspector.Bounds.Right,
            button.Title + " must fill the inspector width");
        Check(Math.Abs((double)(imageInInspector.Right - inspector.Bounds.Right)) <= 4,
            button.Title + " must place its checkbox at the right edge");
    }

    sealed class Fixture : IDisposable
    {
        public readonly ExperimentData[] Sources;
        public readonly ExperimentMergerViewController Controller;
        public readonly NSViewController Presenter;
        public readonly NSWindow Window;
        public readonly int InitialNotifications = notifications.Count;

        public Fixture(int mode, int criterion, bool baselineCorrected = true, ExperimentData[] sources = null)
        {
            DataManager.Clear(DataClearMode.ResetSession);
            Sources = sources ?? new[] { Experiment("source A"), Experiment("source B") };
            if (baselineCorrected && sources == null)
                foreach (var source in Sources)
                {
                    source.Processor.InitializeBaseline(BaselineInterpolatorTypes.Polynomial);
                    ((PolynomialLeastSquaresInterpolator)source.Processor.Interpolator).Degree = 0;
                    var correction = source.Processor.InterpolateBaseline(throwOnError: true);
                    PumpUntil(() => correction.IsCompleted, "source baseline correction did not finish");
                    correction.GetAwaiter().GetResult();
                }
            DataManager.AddData(Sources);
            var handle = Send(Send(new Class(typeof(ExperimentMergerViewController)).Handle,
                Selector.GetHandle("alloc")), Selector.GetHandle("init"));
            Controller = Runtime.GetNSObject<ExperimentMergerViewController>(handle);
            Controller.View = new NSView(new CGRect(0, 0, 700, 500));
            foreach (var outlet in typeof(ExperimentMergerViewController).GetProperties(Instance)
                .Where(p => p.GetCustomAttribute<OutletAttribute>() != null))
            {
                var value = (NSView)Activator.CreateInstance(outlet.PropertyType);
                if (value is NSSegmentedControl) ((NSSegmentedControl)value).SegmentCount = 3;
                if (value is NSSlider) ((NSSlider)value).MaxValue = 1;
                outlet.SetValue(Controller, value);
                Controller.View.AddSubview(value);
            }
            // Matches the storyboard's slider-to-value-label connection.
            Outlet<NSSlider>(Controller, "BackMixingSliderControl").Action = new Selector("takeFloatValueFrom:");
            Outlet<NSSlider>(Controller, "BackMixingSliderControl").Target = Outlet<NSTextField>(Controller, "BackMixFracLabel");
            Controller.ViewDidLoad();
            if (baselineCorrected)
                Outlet<NSTableView>(Controller, "MergeTableView").SelectRows(NSIndexSet.FromNSRange(new NSRange(0, 2)), false);
            Outlet<NSSegmentedControl>(Controller, "MergeMethodControl").SelectedSegment = mode;
            Outlet<NSSegmentedControl>(Controller, "AutoCriterionControl").SelectedSegment = criterion;
            Outlet<NSSlider>(Controller, "BackMixingSliderControl").DoubleValue = 0.23;
            Outlet<NSTextField>(Controller, "DeadVolumeTextField").DoubleValue = 80;
            Outlet<NSButton>(Controller, "RemovedTitratedAfterExperimentControl").State = NSCellStateValue.On;
            typeof(ExperimentMergerViewController).GetMethod("MergeMethodControlAction", Instance)
                .Invoke(Controller, new object[] { Outlet<NSSegmentedControl>(Controller, "MergeMethodControl") });
            Check(Outlet<NSButton>(Controller, "MergeButtonControl").Enabled == baselineCorrected,
                "merger eligibility did not match source baseline completion");
            Presenter = new NSViewController { View = new NSView(new CGRect(0, 0, 800, 600)) };
            Window = new NSWindow(new CGRect(100, 100, 800, 600), NSWindowStyle.Titled, NSBackingStore.Buffered, false);
            Window.ContentViewController = Presenter;
            Presenter.PresentViewControllerAsSheet(Controller);
            PumpUntil(() => ReferenceEquals(Controller.PresentingViewController, Presenter), "merger sheet was not presented");
            DocumentDirtyTracker.MarkClean();
        }

        public void Create() => Check(NSApplication.SharedApplication.SendAction(
            new Selector("CreateNewMergedExperimentAction:"), Controller, null), "native creation selector did not dispatch");

        public void Dispose()
        {
            if (Controller.PresentingViewController != null)
            {
                Presenter.DismissViewController(Controller);
                PumpUntil(() => Controller.PresentingViewController == null, "fixture sheet did not dismiss");
            }
            Controller.Dispose();
            Window.OrderOut(null);
            Window.Dispose();
            Presenter.Dispose();
            DataManager.Clear(DataClearMode.ResetSession);
        }
    }

    static ExperimentData Experiment(string name)
    {
        var data = new ExperimentData(name + ".itc")
        {
            CellVolume = 1.4e-3, InitialDelay = 40,
            CellConcentration = new FloatWithError(20e-6), SyringeConcentration = new FloatWithError(200e-6)
        };
        for (int time = 0; time <= 200; time++)
            data.DataPoints.Add(new DataPoint(time, 2e-6f + (time > 40 && time <= 60 ? 4e-6f : 0), 25));
        var injection = InjectionData.FromPEAQFile(data, 0, true, 40, 2e-6, 160, 2, 25);
        data.Injections.Add(injection);
        injection.SetIntegrationLengthByTime(20);
        return data;
    }

    static string Draft(ExperimentMergerViewController controller) => string.Join("|", new object[]
    {
        string.Join(",", Outlet<NSTableView>(controller, "MergeTableView").SelectedRows.ToArray()),
        Outlet<NSSegmentedControl>(controller, "MergeMethodControl").SelectedSegment,
        Outlet<NSSegmentedControl>(controller, "AutoCriterionControl").SelectedSegment,
        Outlet<NSTextField>(controller, "DeadVolumeTextField").StringValue,
        Outlet<NSSlider>(controller, "BackMixingSliderControl").DoubleValue,
        Outlet<NSButton>(controller, "RemovedTitratedAfterExperimentControl").State,
    });

    static bool IsCreating(ExperimentMergerViewController controller) =>
        (bool)typeof(ExperimentMergerViewController).GetField("IsCreatingMergedExperiment", Instance).GetValue(controller);
    static T Outlet<T>(ExperimentMergerViewController controller, string name) =>
        (T)typeof(ExperimentMergerViewController).GetProperty(name, Instance).GetValue(controller);
    static long Revision()
    {
        var stamp = typeof(DocumentDirtyTracker).GetMethod("CaptureSaveStamp", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
        return (long)stamp.GetType().GetProperty("Revision").GetValue(stamp);
    }
    static void PumpFor(TimeSpan duration)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < duration) NSRunLoop.Current.RunUntil(NSDate.FromTimeIntervalSinceNow(0.005));
    }
    static void PumpUntil(Func<bool> complete, string message)
    {
        var timer = Stopwatch.StartNew();
        while (!complete() && timer.Elapsed < TimeSpan.FromSeconds(20))
            NSRunLoop.Current.RunUntil(NSDate.FromTimeIntervalSinceNow(0.005));
        Check(complete(), message);
    }
    static void Expect(bool condition, string message) { if (!condition) failures.Add(message); }
    static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    // Observe async-void exceptions as test failures instead of terminating the
    // harness before it can report the regression. All callbacks still use Cocoa.
    sealed class CapturingContext : SynchronizationContext
    {
        readonly SynchronizationContext inner;
        public CapturingContext(SynchronizationContext inner) { this.inner = inner; }
        public override void Post(SendOrPostCallback callback, object state) => inner.Post(_ =>
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try { callback(state); }
            catch (Exception error) { escaped.Add(error); }
            finally { SetSynchronizationContext(previous); }
        }, null);
    }

    sealed class Notifications : IAppNotificationService
    {
        public int Count;
        public string Title, Message;
        public void ShowInfoAlert(string title, string message, bool useLeftAlignedAccessory = false, string actionUrl = null) =>
            failures.Add("Unexpected info alert: " + message);
        public void ShowSystemNotification(string title, string message) => failures.Add("Unexpected unconditional notification: " + message);
        public void ShowSystemNotificationIfBackground(string title, string message) { Count++; Title = title; Message = message; }
    }
}
