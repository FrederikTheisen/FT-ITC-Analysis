using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

using AnalysisITC.Avalonia.Tools;
using AnalysisITC.Core.Utilities;
using AnalysisITC.Core.Analysis;
using AnalysisITC.Core.Analysis.Models;
using AnalysisITC.Core.Application;
using AnalysisITC.Core.Presentation;

using Xunit;

namespace AnalysisITC.Avalonia.Tests;

[Collection("Avalonia UI")]
public sealed class ExperimentDesignerRetentionTests
{
    static readonly Dictionary<ParameterType, double> OneSiteValues = new()
    {
        [ParameterType.Nvalue1] = 1.7,
        [ParameterType.Enthalpy1] = -43210,
        [ParameterType.Affinity1] = 7.25,
        [ParameterType.Offset] = 1234,
    };

    public static IEnumerable<object[]> SetupTriggers() => new[]
    {
        "instrument", "cell", "syringe", "count", "auto volume", "manual volume",
        "small first injection", "tandem", "tandem segments", "model switch",
    }.Select(trigger => new object[] { trigger });

    [AvaloniaTheory]
    [MemberData(nameof(SetupTriggers))]
    public void SetupChangesKeepParameterValues(string trigger)
    {
        WithWindow(window =>
        {
            foreach (var (key, value) in OneSiteValues)
                window.ApplyUserParameter(key, value);
            var before = window.GenerationFactoryForTesting!;

            Trigger(window, trigger);

            var after = window.GenerationFactoryForTesting!;
            Assert.NotSame(before, after);
            Assert.Equal(AnalysisModel.OneSetOfSites, after.ModelType);
            foreach (var (key, value) in OneSiteValues)
                Assert.Equal(value, Value(after, key));
            Assert.Equal(OneSiteValues.Count, window.ParameterPanelForTesting.Children.Count);
        });
    }

    [AvaloniaFact]
    public void ManualVolumePreservesDraftsAndUsesSubTenthMicroliters()
    {
        WithWindow(window =>
        {
            window.AutoVolumeCheckForTesting.IsChecked = false;
            var box = window.InjectionVolumeBoxForTesting;
            var previous = window.GenerationFactoryForTesting;
            foreach (var draft in new[] { "", "0", "0.", "0.0", "-1", "NaN", "Infinity" })
            {
                box.Text = draft;
                PressEnter(box);
                Assert.Equal(draft, box.Text);
                Assert.Same(previous, window.GenerationFactoryForTesting);
                Assert.False(window.FitButtonForTesting.IsEnabled);
            }

            foreach (var text in new[] { "0.050", "0,05" })
            {
                box.Text = text;
                PressEnter(box);
                Assert.Equal(text, box.Text);
                Assert.True(window.FitButtonForTesting.IsEnabled);
                var injections = window.GenerationFactoryForTesting!.Model.Data.Injections;
                Assert.Equal(5e-7, injections[0].Volume, 15);
                Assert.All(injections.Skip(1), injection => Assert.Equal(5e-8, injection.Volume, 15));
            }
        });
    }

    [AvaloniaFact]
    public void DesignerLimitsEachLoadAndTheNumberOfLoadsToOneHundred()
    {
        WithWindow(window =>
        {
            window.InjectionCountStepperForTesting.Value = 101;
            Assert.Equal(100, window.GenerationFactoryForTesting!.Model.Data.Injections.Count);
            window.InjectionCountStepperForTesting.Value = 2;
            window.TandemCheckForTesting.IsChecked = true;
            window.TandemSegmentCountStepperForTesting.Value = 101;
            Assert.Equal(200, window.GenerationFactoryForTesting!.Model.Data.Injections.Count);
        });
    }

    public static IEnumerable<object[]> DesignerModels() =>
        AnalysisModelAttribute.GetAll().Select(model => new object[] { model });

    [AvaloniaTheory]
    [MemberData(nameof(DesignerModels))]
    public void InjectionCountChangeKeepsEveryParameterInEachModel(AnalysisModel model)
    {
        WithWindow(window =>
        {
            SelectModel(window, model);
            var expected = new Dictionary<ParameterType, double>();
            foreach (var parameter in window.GenerationFactoryForTesting!.GetExposedParameters().ToList())
            {
                var value = parameter.Value == 0 ? 123.0 : parameter.Value * 1.07;
                window.ApplyUserParameter(parameter.Key, value);
                expected[parameter.Key] = value;
            }

            window.InjectionCountStepperForTesting.Value = 21;

            var factory = window.GenerationFactoryForTesting!;
            Assert.Equal(model, factory.ModelType);
            Assert.Equal(21, factory.Model.Data.Injections.Count);
            Assert.Equal(expected.Keys.OrderBy(key => key), factory.GetExposedParameters().Select(p => p.Key).OrderBy(key => key));
            foreach (var (key, value) in expected)
                Assert.Equal(value, Value(factory, key));
        });
    }

    [AvaloniaFact]
    public void UnchangedSetupCommitRegeneratesNoiseWithoutChangingParameters()
    {
        WithWindow(window =>
        {
            window.SimulateNoiseCheckForTesting.IsChecked = true;
            window.ApplyUserParameter(ParameterType.Nvalue1, 1.7);
            var before = window.GenerationFactoryForTesting!;
            var peaks = Peaks(before);

            PressEnter(window.CellConcentrationBoxForTesting);

            var after = window.GenerationFactoryForTesting!;
            Assert.NotSame(before, after);
            Assert.False(peaks.SequenceEqual(Peaks(after)));
            Assert.Equal(1.7, Value(after, ParameterType.Nvalue1));
            Assert.Equal(-30000, Value(after, ParameterType.Enthalpy1));
        });
    }

    [AvaloniaFact]
    public void ValuesEnteredInParameterRowsSurviveSetupChanges()
    {
        WithWindow(window =>
        {
            var keys = window.GenerationFactoryForTesting!.GetExposedParameters().Select(p => p.Key).ToList();
            var row = window.ParameterPanelForTesting.Children[keys.IndexOf(ParameterType.Nvalue1)];
            var box = row.GetLogicalDescendants().OfType<TextBox>().First();
            box.Text = 1.7.ToString(CultureInfo.CurrentCulture);
            PressEnter(box);

            window.InjectionCountStepperForTesting.Value = 21;

            Assert.Equal(1.7, Value(window.GenerationFactoryForTesting!, ParameterType.Nvalue1), 10);
        });
    }

    [AvaloniaFact]
    public void OptionChangesRebuildParameterRowsAndSurviveSetupChanges()
    {
        WithWindow(window =>
        {
            SelectModel(window, AnalysisModel.SequentialBindingSites);
            window.ApplyUserParameter(ParameterType.Affinity1, 6.5);
            Assert.Equal(5, window.ParameterPanelForTesting.Children.Count);
            var siteCount = SiteCountSelector(window);

            siteCount.SelectedIndex = 1;

            Assert.Equal(7, window.ParameterPanelForTesting.Children.Count);
            Assert.Equal(-30000, Value(window.GenerationFactoryForTesting!, ParameterType.Enthalpy3));

            window.InjectionCountStepperForTesting.Value = 21;

            var factory = window.GenerationFactoryForTesting!;
            Assert.Equal(7, factory.GetExposedParameters().Count());
            Assert.Equal(7, window.ParameterPanelForTesting.Children.Count);
            Assert.Equal(6.5, Value(factory, ParameterType.Affinity1));
        });
    }

    static ComboBox SiteCountSelector(ExperimentDesignerWindow window) =>
        window.OptionPanelForTesting.GetLogicalDescendants().OfType<ComboBox>().Single();

    [AvaloniaFact]
    public void SequentialSelectorRebuildsSimulationAndFitAndRetainsDrafts()
    {
        WithWindow(window =>
        {
            SelectModel(window, AnalysisModel.SequentialBindingSites);
            var selector = SiteCountSelector(window);
            Assert.Equal(new[] { 2, 3, 4 }, selector.Items.Cast<ComboBoxItem>().Select(item => (int)item.Tag!));
            Assert.Equal(AttributeKey.SequentialSiteCount.GetProperties().ToolTip, ToolTip.GetTip(selector));
            window.ApplyUserParameter(ParameterType.Affinity1, 6.5);
            foreach (var count in new[] { 2, 3, 4, 2 })
            {
                selector.SelectedIndex = count - 2;
                var factory = window.GenerationFactoryForTesting!;
                Assert.Equal(count, factory.GetExposedModelOptions()[AttributeKey.SequentialSiteCount].IntValue);
                Assert.Equal(2 * count + 1, window.ParameterPanelForTesting.Children.Count);
                Assert.Equal(6.5, Value(factory, ParameterType.Affinity1));
                var fit = window.CreateFitFactory();
                Assert.Equal(count, fit.GetExposedModelOptions()[AttributeKey.SequentialSiteCount].IntValue);
                Assert.Equal(factory.GetExposedParameters().Select(p => p.Key), fit.GetExposedParameters().Select(p => p.Key));
                Assert.All(Peaks(factory), peak => Assert.True(double.IsFinite(peak)));
                if (count == 4) window.ApplyUserParameter(ParameterType.Enthalpy4, -42000);
            }
            selector.SelectedIndex = 2;
            Assert.Equal(-42000, Value(window.GenerationFactoryForTesting!, ParameterType.Enthalpy4));
            SelectModel(window, AnalysisModel.OneSetOfSites);
            SelectModel(window, AnalysisModel.SequentialBindingSites);
            Assert.Equal(2, SiteCountSelector(window).SelectedIndex);
            Assert.Equal(-42000, Value(window.GenerationFactoryForTesting!, ParameterType.Enthalpy4));
            var solver = new Solver();
            window.BeginFit(solver);
            Assert.False(SiteCountSelector(window).IsEffectivelyEnabled);
            solver.ReportAnalysisFinished(SolverConvergence.ReportStopped(DateTime.Now));
            Dispatcher.UIThread.RunJobs();
            Assert.True(SiteCountSelector(window).IsEffectivelyEnabled);
        });
    }

    [AvaloniaFact]
    public void OptionChangesDoNotCarryIntoOtherWindows()
    {
        var stored = ModelFactory.PreviousAttributes.ToList();
        try
        {
            ModelFactory.PreviousAttributes.Clear();
            WithWindow(window =>
            {
                SelectModel(window, AnalysisModel.SequentialBindingSites);
                var siteCount = SiteCountSelector(window);
                siteCount.SelectedIndex = 1;
                Assert.Equal(7, window.ParameterPanelForTesting.Children.Count);

                var fitFactory = window.CreateFitFactory();

                Assert.Equal(3, fitFactory.GetExposedModelOptions()[AttributeKey.SequentialSiteCount].IntValue);
            });

            Assert.Empty(ModelFactory.PreviousAttributes);
            WithWindow(window =>
            {
                SelectModel(window, AnalysisModel.SequentialBindingSites);
                Assert.Equal(2, window.GenerationFactoryForTesting!.GetExposedModelOptions()[AttributeKey.SequentialSiteCount].IntValue);
                Assert.Equal(5, window.ParameterPanelForTesting.Children.Count);
            });
        }
        finally
        {
            ModelFactory.PreviousAttributes.Clear();
            ModelFactory.PreviousAttributes.AddRange(stored);
        }
    }

    [AvaloniaFact]
    public void FittingLocksInputsAndRestoresTheirStates()
    {
        WithWindow(window =>
        {
            var factory = window.GenerationFactoryForTesting!;
            Assert.False(window.InjectionVolumeBoxForTesting.IsEnabled);
            Assert.False(window.NoiseLevelSliderForTesting.IsEnabled);
            var solver = new Solver();

            window.BeginFit(solver);

            Assert.True(window.IsFittingForTesting);
            Assert.False(window.CellConcentrationBoxForTesting.IsEffectivelyEnabled);
            Assert.False(window.ModelComboForTesting.IsEffectivelyEnabled);
            Assert.False(window.ParameterPanelForTesting.IsEffectivelyEnabled);
            Assert.False(window.FitButtonForTesting.IsEnabled);

            window.InjectionCountStepperForTesting.Value = 25;
            window.ApplyUserParameter(ParameterType.Nvalue1, 2.5);
            Assert.Same(factory, window.GenerationFactoryForTesting);
            Assert.Equal(20, factory.Model.Data.Injections.Count);
            Assert.Equal(1, Value(factory, ParameterType.Nvalue1));

            new Solver().ReportAnalysisFinished(SolverConvergence.ReportStopped(DateTime.Now));
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsFittingForTesting);

            solver.ReportAnalysisFinished(SolverConvergence.ReportStopped(DateTime.Now));
            Dispatcher.UIThread.RunJobs();

            Assert.False(window.IsFittingForTesting);
            Assert.True(window.CellConcentrationBoxForTesting.IsEffectivelyEnabled);
            Assert.True(window.ParameterPanelForTesting.IsEffectivelyEnabled);
            Assert.True(window.FitButtonForTesting.IsEnabled);
            Assert.False(window.InjectionVolumeBoxForTesting.IsEnabled);
            Assert.False(window.NoiseLevelSliderForTesting.IsEnabled);
        });
    }

    [AvaloniaFact]
    public void AnotherCalculationDisablesDesignerFitAndRestoresItsTooltip()
    {
        WithWindow(window =>
        {
            var tooltip = ToolTip.GetTip(window.FitButtonForTesting);
            using (var lease = ProcessingActivity.TryBegin()!)
            {
                Dispatcher.UIThread.RunJobs();
                Assert.False(window.FitButtonForTesting.IsEnabled);
                Assert.Equal(FittingStatusPresentation.BusyTooltip, ToolTip.GetTip(window.FitButtonForTesting));
            }
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FitButtonForTesting.IsEnabled);
            Assert.Equal(tooltip, ToolTip.GetTip(window.FitButtonForTesting));
        });
    }

    static void Trigger(ExperimentDesignerWindow window, string trigger)
    {
        switch (trigger)
        {
            case "instrument":
                window.InstrumentComboForTesting.SelectedIndex = (window.InstrumentComboForTesting.SelectedIndex + 1) % window.InstrumentComboForTesting.ItemCount;
                break;
            case "cell":
                window.CellConcentrationBoxForTesting.Text = "25";
                window.CellConcentrationBoxForTesting.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
                break;
            case "syringe":
                window.SyringeConcentrationBoxForTesting.Text = "250";
                PressEnter(window.SyringeConcentrationBoxForTesting);
                break;
            case "count":
                window.InjectionCountStepperForTesting.Value = 21;
                break;
            case "auto volume":
                window.AutoVolumeCheckForTesting.IsChecked = false;
                break;
            case "manual volume":
                window.AutoVolumeCheckForTesting.IsChecked = false;
                window.InjectionVolumeBoxForTesting.Text = "1.5";
                PressEnter(window.InjectionVolumeBoxForTesting);
                break;
            case "small first injection":
                window.SmallFirstInjectionCheckForTesting.IsChecked = false;
                break;
            case "tandem":
                window.TandemCheckForTesting.IsChecked = true;
                break;
            case "tandem segments":
                window.TandemCheckForTesting.IsChecked = true;
                window.TandemSegmentCountStepperForTesting.Value = 3;
                break;
            case "model switch":
                SelectModel(window, AnalysisModel.Dissociation);
                SelectModel(window, AnalysisModel.OneSetOfSites);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(trigger));
        }
    }

    static void SelectModel(ExperimentDesignerWindow window, AnalysisModel model)
    {
        window.ModelComboForTesting.SelectedIndex = AnalysisModelAttribute.GetAll().IndexOf(model);
        Assert.Equal(model, window.GenerationFactoryForTesting!.ModelType);
    }

    static void PressEnter(TextBox box) =>
        box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });

    static double[] Peaks(SingleModelFactory factory) =>
        factory.Model.Data.Injections.Select(injection => injection.PeakArea.Value).ToArray();

    static double Value(SingleModelFactory factory, ParameterType key) =>
        factory.GetExposedParameters().Single(parameter => parameter.Key == key).Value;

    static void WithWindow(Action<ExperimentDesignerWindow> test)
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            var window = new ExperimentDesignerWindow();
            try
            {
                test(window);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
