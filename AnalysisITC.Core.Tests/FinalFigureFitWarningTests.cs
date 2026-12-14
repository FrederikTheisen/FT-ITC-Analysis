using System.Linq;
using AnalysisITC.Core.Analysis;
using AnalysisITC.Core.Analysis.Models;
using AnalysisITC.Core.Application;
using AnalysisITC.Core.Data;
using AnalysisITC.Core.Numerics;
using AnalysisITC.Core.Presentation;
using Xunit;

namespace AnalysisITC.Core.Tests;

[Collection("Solver events")]
public sealed class FinalFigureFitWarningTests
{
    static PublicationFigureSource Binding(SolutionInterface member, AnalysisResult owner = null)
        => new(member.Data, member, owner, modelSelection: PublicationFigureModelSelection.BindingModel);

    [Fact]
    public void MonitorFollowsProjectMembershipAndReleasesRemovedExperiments()
    {
        var experiments = AnalysisResultTemperatureValidityTests.Create(25, 25).Solution.Solutions
            .Select(member => member.Data).ToArray();
        var changes = 0;
        using var monitor = new FinalFigureFitMonitor(() => changes++);
        monitor.Observe(experiments);
        monitor.Observe(experiments);
        experiments[0].OnInjectionIncludeChanged();
        experiments[1].UpdateProcessing(invalidate: false);
        Assert.Equal(2, changes);
        monitor.Observe(experiments.Skip(1));
        experiments[0].UpdateSolution();
        experiments[1].UpdateSolution();
        Assert.Equal(3, changes);
        monitor.Dispose();
        experiments[1].OnInjectionIncludeChanged();
        Assert.Equal(3, changes);
    }

    [Fact]
    public void StandalonePrimaryTracksOriginalInputsAcrossRevertsAndRefits()
    {
        var model = InjectionProcessingMethodTests.FittedModel();
        var data = model.Data;
        var solver = new Solver
        {
            Model = model, Silent = true, UseErrorWeightedFitting = true,
            SolverAlgorithm = SolverAlgorithm.LevenbergMarquardt,
            ErrorEstimationMethod = ErrorEstimationMethod.BootstrapResiduals,
            BootstrapIterations = 10, MaxOptimizerIterations = 2000
        };
        Assert.True(solver.Solve().Success);
        Assert.NotEmpty(solver.Solution.BootstrapSolutions);
        Assert.All(solver.Solution.BootstrapSolutions, sample => Assert.Null(sample.FitInputSnapshot));
        var source = Binding(solver.Solution);
        Assert.False(FinalFigureFitWarning.HasMismatch(source));

        var injection = data.Injections.First(i => i.Include);
        var heat = injection.RawPeakArea;
        injection.SetPeakArea(new FloatWithError(0.001));
        Assert.True(FinalFigureFitWarning.HasMismatch(source));
        injection.SetPeakArea(heat);
        Assert.False(FinalFigureFitWarning.HasMismatch(source));

        var temperature = data.MeasuredTemperature;
        injection.Include = false;
        Assert.True(FinalFigureFitWarning.HasMismatch(source));
        data.MeasuredTemperature += 5;
        injection.Include = true;
        Assert.True(FinalFigureFitWarning.HasMismatch(source));
        data.MeasuredTemperature = temperature;
        solver.Solution.InvalidateForExperimentChange();
        Assert.False(FinalFigureFitWarning.HasMismatch(source));

        var concentration = data.CellConcentration;
        data.CellConcentration = new FloatWithError(0.001);
        Assert.True(FinalFigureFitWarning.HasMismatch(source));
        data.CellConcentration = concentration;
        var attribute = ExperimentAttribute.Concentration(AttributeKey.PreboundLigandConc, "", new FloatWithError(2e-6));
        data.Attributes.Add(attribute);
        Assert.True(FinalFigureFitWarning.HasMismatch(source));
        data.Attributes.Remove(attribute);
        Assert.False(FinalFigureFitWarning.HasMismatch(source));

        data.MeasuredTemperature += 2;
        solver.ErrorEstimationMethod = ErrorEstimationMethod.None;
        Assert.True(solver.Solve().Success);
        Assert.False(FinalFigureFitWarning.HasMismatch(Binding(solver.Solution)));
        Assert.True(FinalFigureFitWarning.HasMismatch(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroupScopeFollowsSharingAndSurvivesTransfer(bool coupled)
    {
        var result = AnalysisResultTemperatureValidityTests.Create(25, 25);
        if (coupled)
        {
            result.Model.Parameters.SetConstraintForParameter(ParameterType.Nvalue1, VariableConstraint.SameForAll);
            result.SetValiditySnapshot(AnalysisResultValiditySnapshot.Capture(result.Solution));
        }
        var members = result.Solution.Solutions;
        members[1].Data.MeasuredTemperature = 30;
        Assert.Equal(coupled, FinalFigureFitWarning.HasMismatch(Binding(members[0], result)));
        Assert.True(FinalFigureFitWarning.HasMismatch(Binding(members[1], result)));
        DataManager.LoadResultSolutionsToExperiments(result, markDocumentDirty: false);
        Assert.Equal(coupled, FinalFigureFitWarning.HasMismatch(Binding(members[0].Data.Solution)));
        Assert.True(FinalFigureFitWarning.HasMismatch(Binding(members[1].Data.Solution)));
        members[1].Data.MeasuredTemperature = 25;
        Assert.All(members, member => Assert.False(FinalFigureFitWarning.HasMismatch(Binding(member))));
    }

    [Fact]
    public void MissingEvidenceAndUnrelatedInvalidityAreSilent()
    {
        var model = InjectionProcessingMethodTests.FittedModel();
        model.Data.MeasuredTemperature += 8;
        model.Solution.InvalidateForExperimentChange();
        Assert.False(FinalFigureFitWarning.HasMismatch(Binding(model.Solution)));
        var result = AnalysisResultTemperatureValidityTests.Create(25);
        var member = result.Solution.Solutions.Single();
        member.Convergence.MarkErrorEstimationSkippedForNoBinding();
        Assert.False(result.ValidityReport.IsValid);
        Assert.False(FinalFigureFitWarning.HasMismatch(Binding(member, result)));
        result.SetValiditySnapshot(null);
        member.Data.MeasuredTemperature = 50;
        Assert.False(FinalFigureFitWarning.HasMismatch(Binding(member, result)));
    }

    [Fact]
    public void ApprovalCoversOnlyMismatchesAlreadySeenDuringThisExport()
    {
        var result = AnalysisResultTemperatureValidityTests.Create(25, 25);
        var sources = result.Solution.Solutions.Select(member => Binding(member, result)).ToList();
        var warning = new FinalFigureFitWarning();
        var prompts = 0;
        bool Decide(string title, string message)
        {
            Assert.Equal("Fits Do Not Match Current Data", title);
            Assert.Equal("One or more fits do not match the current data. Export anyway?", message);
            return ++prompts == 1;
        }

        Assert.True(warning.Confirm(sources, Decide));
        Assert.Empty(FinalFigureFitWarning.FooterText(sources));
        Assert.Equal(0, prompts);
        sources[0].Experiment.MeasuredTemperature += 10;
        Assert.Equal("Fit does not match current data", FinalFigureFitWarning.FooterText(sources));
        Assert.True(warning.Confirm(sources, Decide));
        Assert.True(warning.Confirm(sources, Decide));
        Assert.Equal(1, prompts);
        sources[1].Experiment.MeasuredTemperature += 10;
        Assert.Equal("Fits do not match current data", FinalFigureFitWarning.FooterText(sources));
        Assert.False(warning.Confirm(sources, Decide));
        Assert.Equal(2, prompts);
    }
}
