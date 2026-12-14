using System;
using System.Collections.Generic;
using System.Linq;
using AnalysisITC.Core.Data;

namespace AnalysisITC.Core.Presentation
{
    /// <summary>A coupled fit can change when a different experiment is edited.</summary>
    public sealed class FinalFigureFitMonitor : IDisposable
    {
        readonly Action refresh;
        HashSet<ExperimentData> observed = new();

        public FinalFigureFitMonitor(Action refresh) => this.refresh = refresh;

        public void Observe(IEnumerable<ExperimentData> experiments)
        {
            var current = new HashSet<ExperimentData>(experiments);
            foreach (var experiment in observed.Except(current))
            {
                experiment.InjectionIncludeChanged -= Changed;
                experiment.ProcessingUpdated -= Changed;
                experiment.SolutionChanged -= Changed;
            }
            foreach (var experiment in current.Except(observed))
            {
                experiment.InjectionIncludeChanged += Changed;
                experiment.ProcessingUpdated += Changed;
                experiment.SolutionChanged += Changed;
            }
            observed = current;
        }

        void Changed(object sender, EventArgs args) => refresh();

        public void Dispose() => Observe(Array.Empty<ExperimentData>());
    }
}
