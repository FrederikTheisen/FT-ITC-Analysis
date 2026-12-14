using System;
using System.Collections.Generic;
using System.Linq;
using AnalysisITC.Core.Analysis.Models;
using AnalysisITC.Core.Application;
using AnalysisITC.Core.Data;

namespace AnalysisITC.Core.Presentation
{
    /// <summary>One confirmation per export, scoped to the fits the user approved.</summary>
    public sealed class FinalFigureFitWarning
    {
        public const string Cancel = "Cancel";
        public const string ExportAnyway = "Export Anyway";
        public const string ExportAnywayTooltip = "Export with the existing fit";
        public const string CancelTooltip = "Return without exporting";

        readonly HashSet<SolutionInterface> approved = new();

        public static string FooterText(IEnumerable<PublicationFigureSource> sources)
        {
            var count = sources.Where(HasMismatch).Take(2).Count();
            return count switch
            {
                0 => string.Empty,
                1 => "Fit does not match current data",
                _ => "Fits do not match current data"
            };
        }

        // Call before opening the picker and again with the actual write targets.
        public bool Confirm(IEnumerable<PublicationFigureSource> sources, Func<string, string, bool> prompt)
        {
            var mismatches = new HashSet<SolutionInterface>();
            var count = 0;
            foreach (var source in sources)
            {
                count++;
                var mismatch = MismatchedFit(source);
                if (mismatch != null) mismatches.Add(mismatch);
            }
            if (mismatches.IsSubsetOf(approved)) return true;

            var title = count == 1 ? "Fit Does Not Match Current Data" : "Fits Do Not Match Current Data";
            var message = count == 1
                ? "The selected fit does not match the current data. Export anyway?"
                : "One or more fits do not match the current data. Export anyway?";
            if (!prompt(title, message)) return false;
            approved.UnionWith(mismatches);
            return true;
        }

        public static bool HasMismatch(PublicationFigureSource source) => MismatchedFit(source) != null;

        static SolutionInterface MismatchedFit(PublicationFigureSource source)
        {
            var displayed = PublicationFigureBuilder.ResolveModel(source).Solution;
            if (displayed == null) return null;

            // Embedded Null fits share the input evidence of their paired primary fit.
            var primary = PublicationFigureBuilder.SourceSolution(source);
            var inputs = source.Result == null ? primary.FitInputSnapshot : source.Result.ValiditySnapshot;
            if (inputs?.SchemaVersion != AnalysisResultValiditySnapshot.CurrentSchemaVersion
                || inputs.Experiments == null) return null;

            var group = source.Result?.Solution ?? primary.ParentSolution;
            if (inputs.Experiments.Count > 1 && group != null && inputs.HasCoupledInputs(group))
                return inputs.Compare(group).Status == AnalysisResultValidity.Invalid ? displayed : null;

            var own = inputs.Experiments.FirstOrDefault(e => e?.ExperimentID == source.Experiment.UniqueID);
            if (own == null) return null;
            var reasons = new List<string>();
            if (own.Compare(source.Experiment, primary.Model, reasons)) return displayed;

            // A standalone coupled fit can be reopened without its parent Analysis Result.
            // Compare available peers by saved identity, even after they have been refitted.
            if (group == null && inputs.Experiments.Count > 1)
            {
                var data = DataManager.Data;
                if (!data.Contains(source.Experiment)) return null;
                foreach (var input in inputs.Experiments)
                {
                    if (input == own) continue;
                    var peer = data.FirstOrDefault(d => d.UniqueID == input.ExperimentID);
                    if (peer != null && input.Compare(peer, null, reasons)) return displayed;
                }
            }
            return null;
        }
    }
}
