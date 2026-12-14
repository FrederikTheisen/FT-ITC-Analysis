using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AnalysisITC.Core.Analysis;
using AnalysisITC.Core.Application;
using AnalysisITC.Core.Data;
using AnalysisITC.Core.DataReaders;
using AnalysisITC.Core.Export;
using AnalysisITC.Core.Numerics;
using AnalysisITC.Core.Presentation;
using Xunit;

namespace AnalysisITC.Core.Tests;

[Collection("Solver events")]
public sealed class FtxtcFitInputSnapshotPersistenceTests
{
    [Fact]
    public async Task StandalonePrimaryFitRetainsFitInputsAndDetectsChangedExperimentAfterReopen()
    {
        var result = AnalysisResultTemperatureValidityTests.Create(25);
        var member = Assert.Single(result.Solution.Solutions);
        var experiment = member.Data;
        Assert.NotNull(member.FitInputSnapshot);
        experiment.UpdateSolution(member.Model);
        experiment.MeasuredTemperature = 30;

        using var package = await Save(experiment);
        FtxtcJsonSchemaValidationTests.AssertPackageJsonValidates(package);
        var savedSolution = ReadSolution(package);
        Assert.True(savedSolution.TryGetProperty("fitInputSnapshot", out var wireSnapshot));
        Assert.Equal(experiment.UniqueID, wireSnapshot.GetProperty("experiments")[0].GetProperty("experimentId").GetString());

        package.Position = 0;
        var restored = Assert.Single((await FTXTCReader.ReadStream(package)).OfType<ExperimentData>());
        var restoredSolution = restored.Solution;
        Assert.Single(restoredSolution.FitInputSnapshot.Experiments);
        Assert.Equal(25, restoredSolution.FitInputSnapshot.Experiments[0].MeasuredTemperature);

        var source = new PublicationFigureSource(restored, restoredSolution);
        Assert.True(FinalFigureFitWarning.HasMismatch(source));
        restored.MeasuredTemperature = 25;
        Assert.False(FinalFigureFitWarning.HasMismatch(source));
        restored.CellConcentration = new FloatWithError(restored.CellConcentration.Value * 2);
        Assert.True(FinalFigureFitWarning.HasMismatch(source));
        restored.CellConcentration = new FloatWithError(result.ValiditySnapshot.Experiments[0].CellConcentration,
            result.ValiditySnapshot.Experiments[0].CellConcentrationSD);
        Assert.False(FinalFigureFitWarning.HasMismatch(source));
    }

    [Fact]
    public async Task MissingStandaloneSnapshotRemainsUnknownInsteadOfBeingReconstructed()
    {
        var result = AnalysisResultTemperatureValidityTests.Create(25);
        var member = Assert.Single(result.Solution.Solutions);
        var experiment = member.Data;
        experiment.UpdateSolution(member.Model);
        using var package = await Save(experiment);
        using var historical = FTXTCFormatTests.RewriteAuthenticatedPackage(package, (path, bytes) =>
        {
            if (!path.EndsWith("/solution.json", StringComparison.Ordinal)) return bytes;
            var json = JsonNode.Parse(bytes).AsObject();
            json.Remove("fitInputSnapshot");
            return Encoding.UTF8.GetBytes(json.ToJsonString());
        }, schemaMinor: FTXTCFormat.SchemaMinor);

        historical.Position = 0;
        var restored = Assert.Single((await FTXTCReader.ReadStream(historical)).OfType<ExperimentData>());
        Assert.Null(restored.Solution.FitInputSnapshot);
        restored.MeasuredTemperature += 5;
        Assert.False(FinalFigureFitWarning.HasMismatch(new PublicationFigureSource(restored, restored.Solution)));
    }

    [Fact]
    public async Task ResultSnapshotAvoidsDuplicatingEvidenceOnItsMemberSolution()
    {
        var result = AnalysisResultTemperatureValidityTests.Create(25);
        using var package = new MemoryStream();
        await FTXTCWriter.WriteStream(package,
            result.Solution.Solutions.Select(member => member.Data), new[] { result });
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var solutionEntry in archive.Entries.Where(entry => entry.FullName.EndsWith("/solution.json", StringComparison.Ordinal)))
        {
            using var stream = solutionEntry.Open();
            using var document = JsonDocument.Parse(stream);
            Assert.False(document.RootElement.TryGetProperty("fitInputSnapshot", out _));
        }
        FtxtcJsonSchemaValidationTests.AssertPackageJsonValidates(package);
    }

    [Fact]
    public async Task CoupledFitInputsSurviveStandaloneSaveWithoutAnAnalysisResult()
    {
        var result = AnalysisResultTemperatureValidityTests.Create(25, 35);
        var members = result.Solution.Solutions;
        DataManager.LoadResultSolutionsToExperiments(result, markDocumentDirty: false);

        using var package = new MemoryStream();
        await FTXTCWriter.WriteStream(package, members.Select(member => member.Data));
        FtxtcJsonSchemaValidationTests.AssertPackageJsonValidates(package);
        package.Position = 0;
        var restored = (await FTXTCReader.ReadStream(package)).OfType<ExperimentData>().ToArray();
        Assert.Equal(2, restored.Length);
        foreach (var experiment in restored)
        {
            var snapshot = experiment.Solution.FitInputSnapshot;
            Assert.NotNull(snapshot);
            Assert.Equal(2, snapshot.Experiments.Count);
            Assert.Equal(members.Select(member => member.Data.UniqueID).OrderBy(id => id),
                snapshot.Experiments.Select(item => item.ExperimentID).OrderBy(id => id));
            Assert.True(snapshot.TemperatureDependenceEnabled);
        }
        DataManager.Clear(DataClearMode.ResetSession);
        try
        {
            foreach (var experiment in restored) DataManager.AddData(experiment);
            var source = new PublicationFigureSource(restored[0], restored[0].Solution);
            Assert.False(FinalFigureFitWarning.HasMismatch(source));
            restored[1].MeasuredTemperature += 10;
            Assert.True(FinalFigureFitWarning.HasMismatch(source));
            restored[1].MeasuredTemperature -= 10;
            Assert.False(FinalFigureFitWarning.HasMismatch(source));
        }
        finally
        {
            DataManager.Clear(DataClearMode.ResetSession);
        }
    }

    static async Task<MemoryStream> Save(ExperimentData experiment)
    {
        var stream = new MemoryStream();
        await FTXTCWriter.WriteStream(stream, new[] { experiment });
        stream.Position = 0;
        return stream;
    }

    static JsonElement ReadSolution(MemoryStream package)
    {
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        var entry = Assert.Single(archive.Entries,
            item => item.FullName.EndsWith("/solution.json", StringComparison.Ordinal));
        using var stream = entry.Open();
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }
}
