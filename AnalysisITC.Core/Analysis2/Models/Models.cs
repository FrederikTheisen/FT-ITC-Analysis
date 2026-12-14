using System;
using System.Collections.Generic;
using System.Linq;
using AnalysisITC.Core.Analysis;

using AnalysisITC.Core.Application;
using AnalysisITC.Core.Data;
using AnalysisITC.Core.DataReaders;
using AnalysisITC.Core.Processing;
using Buffer = AnalysisITC.Core.Data.Buffer;
using AnalysisITC.Core.Numerics;
using AnalysisITC.Core.Units;
using AnalysisITC.Core.Utilities;
using AnalysisITC.Core.Presentation;

namespace AnalysisITC.Core.Analysis.Models
{
    public class Model
    {
        internal const double InvalidObjectiveResidualPenalty = 1e20;

        public static EnergyUnit ReportEnergyUnit => EnergyUnitResolver.DefaultUnit(AppSettings.EnergyUnitFamily);

		public ExperimentData Data { get; private set; }
		public virtual AnalysisModel ModelType => AnalysisModel.OneSetOfSites;
        public virtual bool IsNullModel => false;
		public ModelParameters Parameters { get; set; }
        public ModelCloneOptions ModelCloneOptions { get; set; }
        public IDictionary<AttributeKey, ExperimentAttribute> ModelOptions { get; set; } = new Dictionary<AttributeKey, ExperimentAttribute>();
        public bool ReuseAttachedSolutionInitialValues { get; set; } = true;
        public InjectionHeatMethod HeatMethod { get; internal set; }
        
        public SolutionInterface Solution { get; set; }

        public int NumberOfParameters => Parameters.FittingParameterCount;
        public int NumberOfPoints => Data.Injections.Count(inj => inj.Include);
        public string ModelName => ModelType.GetProperties().Name;
        bool DataHasSolution => Data.Solution != null;
        bool SolutionHasParameter(ParameterType key) => DataHasSolution && Data.Solution.Parameters.ContainsKey(key);

        internal double ResidualBootstrapScale(int includedInjections, GlobalModelParameters jointParameters, int totalPoints)
        {
            if (includedInjections == 0)
                throw new InvalidOperationException($"'{Data.Name}' has no included injections.");

            // Correct for scatter absorbed by the fit. Charge each member its own fitted
            // parameters and a share of the shared ones proportional to its included injections.
            var fittedParameters = jointParameters?.FittingParametersForMember(this, totalPoints) ?? NumberOfParameters;
            if (includedInjections <= fittedParameters)
                throw new InvalidOperationException($"Residual bootstrap requires more included injections than fitted parameters in '{Data.Name}'. "
                    + $"Included injections ({includedInjections}) must exceed the effective fitted parameter count ({fittedParameters:G4}).");

            return Math.Sqrt(includedInjections / (includedInjections - fittedParameters));
        }

        public virtual double GuessEnthalpy() => Data.Injections.First(inj => inj.Include).Enthalpy - GuessOffset();
        public virtual double EnthalpyMax() => Data.Injections.Where(inj => inj.Include).OrderBy(inj => Math.Abs(inj.Enthalpy)).Last().Enthalpy - GuessOffset();
        public virtual double GuessOffset()
        {
            var included = Data.Injections.Where(inj => inj.Include).ToList();
            return 0.8 * included.Skip(Math.Max(0, included.Count - 2)).Average(inj => inj.Enthalpy);
        }
        public virtual double GuessN()
        {
            // Ratio stores the plotting coordinate, which can be a concentration.
            var last = Data.Injections.Last();
            return last.ActualTitrantConcentration / last.ActualCellConcentration / 2;
        }
        public virtual double GuessAffinity() => 1000000;
        public double GuessLogAffinity() => Math.Log10(GuessAffinity());
        public virtual double GuessAffinityAsGibbs()
        {
            double logK = GuessLogAffinity();
            double K = Math.Pow(10.0, logK);
            return -Energy.R * Data.MeasuredTemperatureKelvin * Math.Log(K);
        }

        BootstrappedEvaluationStorage BootstrappedEvaluationStorage { get; set; }

        //TODO consider implementing this feature, but not sure about how it should work yet
        public virtual double PreviousOrDefault(ParameterType key, double baseguess = 0)
        {
            if (ReuseAttachedSolutionInitialValues && SolutionHasParameter(key))
            {
                return Data.Solution.Parameters[key];
            }
            else return baseguess;
        }

        public Model(ExperimentData data)
		{
			Data = data;
            HeatMethod = data.HeatMethod;

			Parameters = new ModelParameters(Data);
        }

        // Imports can reuse an existing experiment while retaining the saved fit
        // parameters, fit-time temperature and this model's own result context.
        internal void BindImportedExperiment(ExperimentData data) => Data = data;

        public virtual void InitializeParameters(ExperimentData data)
        {
            Parameters = new ModelParameters(data);
            ModelOptions.Clear();
            foreach (var (key, option) in ModelOptionCatalog.CreateOptions(ModelType))
                ModelOptions.Add(key, option);
        }

        public void SetModelOptions(IDictionary<AttributeKey, ExperimentAttribute> options = null)
        {
            if (options != null)
                ModelOptions = options.ToDictionary(entry => entry.Key, entry => entry.Value.Copy());

            // Model options define the model structure. Experiment attributes are
            // resolved only immediately before a fit, so the option editor remains
            // usable while data is incomplete.
            ApplyModelOptions();
        }

        public virtual void ApplyModelOptions()
        {

        }

        protected (double cellConc, double titrantConc) GetReferencePreStateConcentrations(int injectionIndex)
        {
            // If this injection is a segment start, use the stored pre-state.
            if (Data.Segments != null)
            {
                var seg = Data.Segments.FirstOrDefault(s => s.FirstInjectionID == injectionIndex);
                if (seg != null) return (seg.SegmentInitialActiveCellConc, seg.SegmentInitialActiveTitrantConc);
            }

            // Normal run start
            if (injectionIndex <= 0) return (Data.CellConcentration, 0.0);

            // Normal within-segment case: previous injection post-state
            var prev = Data.Injections[injectionIndex - 1];
            return (prev.ActualCellConcentration, prev.ActualTitrantConcentration);
        }

        protected double DeltaHeatFromHeatContent(int injectionIndex, Func<double, double, double> heatContent)
        {
            var inj = Data.Injections[injectionIndex];

            if (HeatMethod == InjectionHeatMethod.IdealContinuousMixing)
                return DumasInjectionHeat(injectionIndex, heatContent);
            if (HeatMethod == InjectionHeatMethod.DiscreteDisplacement)
                return DiscreteDisplacementInjectionHeat(injectionIndex, heatContent);

            var Qi = heatContent(inj.ActualCellConcentration, inj.ActualTitrantConcentration);

            var (cmPrev, clPrev) = GetReferencePreStateConcentrations(injectionIndex);
            var Qprev = heatContent(cmPrev, clPrev);

            // Malvern Instruments, MicroCal PEAQ-ITC Analysis Software User Manual,
            // MAN0576-01-EN-00 (2015), printed p. 103 (PDF p. 107), eq. (10):
            // https://www.malvernpanalytical.com/en/learn/knowledge-center/user-manuals/man0576en
            // Converts the change in cell heat content to injection heat, accounting for
            // displaced solution using the average of the pre- and post-injection heat contents.
            return Qi + (inj.Volume / Data.CellVolume) * ((Qi + Qprev) / 2.0) - Qprev;
        }

        protected double DumasInjectionHeat(int injectionIndex,
            Func<double, double, double> heatContent, double incomingHeatDensity = 0.0)
        {
            var injection = Data.Injections[injectionIndex];
            var (cell, titrant) = GetReferencePreStateConcentrations(injectionIndex);
            return InjectionHeatCalculator.Dumas(Data.CellVolume, injection.Volume,
                Data.SyringeConcentration.Value,
                new InjectionConcentrationState(cell, titrant),
                new InjectionConcentrationState(injection.ActualCellConcentration, injection.ActualTitrantConcentration),
                heatContent, incomingHeatDensity);
        }

        protected double DiscreteDisplacementInjectionHeat(int injectionIndex,
            Func<double, double, double> heatContent, double incomingHeatDensity = 0.0)
        {
            var injection = Data.Injections[injectionIndex];
            var (cell, titrant) = GetReferencePreStateConcentrations(injectionIndex);
            return InjectionHeatCalculator.DiscreteDisplacement(Data.CellVolume, injection.Volume,
                new InjectionConcentrationState(cell, titrant),
                new InjectionConcentrationState(injection.ActualCellConcentration, injection.ActualTitrantConcentration),
                heatContent, incomingHeatDensity);
        }

        internal void InvalidatePredictionCache() => BootstrappedEvaluationStorage = null;

        public virtual double Evaluate(int injectionindex, bool withoffset = true)
		{
			throw new NotImplementedException();
		}

        /// <summary>
        /// Optimizer-facing evaluation contract. A false result marks an expected,
        /// recoverable trial point; exceptions still represent unexpected failures.
        /// </summary>
        internal virtual bool TryEvaluate(int injectionindex, bool withoffset, out double value)
        {
            value = Evaluate(injectionindex, withoffset);
            return FWEMath.IsFinite(value);
        }

		public double EvaluateEnthalpy(int injectionindex, bool withoffset = true)
		{
			return Evaluate(injectionindex, withoffset) / Data.Injections[injectionindex].InjectionMass;
		}

        public FloatWithError EvaluateBootstrap(int inj, bool withoff = true)
        {
            if (Solution?.BootstrapSolutions == null || Solution.BootstrapSolutions.Count == 0) return new (EvaluateEnthalpy(inj, withoff));
            if (BootstrappedEvaluationStorage == null || !BootstrappedEvaluationStorage.Matches(this))
            {
                try
                {
                    BootstrappedEvaluationStorage = BuildBootstrapEvaluationStorage();
                }
                catch
                {
                    // A failure at another injection must not prevent this request from succeeding.
                    // Keep a per-injection cache so the failed whole curve is not retried until invalidation.
                    BootstrappedEvaluationStorage = new BootstrappedEvaluationStorage(this);
                }
            }
            if (BootstrappedEvaluationStorage.IsValid(this, inj, withoff)) return BootstrappedEvaluationStorage.GetDataPoint(inj, withoff);

            var results = new List<double>();

            //Evaluates with offset to include errors in offset (offset error covaries with enthalpy and must therefore be included)
            foreach (var sol in Solution.BootstrapSolutions)
            {
                if (sol?.Model == null) continue;
                results.Add(sol.Model.EvaluateEnthalpy(inj, withoffset: true));
            }

            if (results.Count == 0) results.Add(EvaluateEnthalpy(inj, withoffset: true));

            FloatWithError val;

            if (!withoff)
            {
                val = Solution.SummarizeBootstrapDistribution(
                    results.Select(r => r - Solution.Offset),
                    EvaluateEnthalpy(inj, withoffset: true) - Solution.Offset); 
            }
            else
            {
                val = Solution.SummarizeBootstrapDistribution(results, EvaluateEnthalpy(inj, withoffset: true));
            }

            BootstrappedEvaluationStorage.SetDataPoint(inj, withoff, val);

            return val;

        }

        BootstrappedEvaluationStorage BuildBootstrapEvaluationStorage()
        {
            var storage = new BootstrappedEvaluationStorage(this);
            var count = Data.InjectionCount;
            var primary = new double[count];
            var predictions = new List<double>[count];
            for (var i = 0; i < count; i++)
            {
                primary[i] = EvaluateEnthalpy(i, withoffset: true);
                predictions[i] = new List<double>(Solution.BootstrapSolutions.Count);
            }

            foreach (var solution in Solution.BootstrapSolutions)
            {
                var model = solution?.Model;
                if (model == null) continue;
                try
                {
                    // The objective scope also reuses adjacent heat states in a saved replicate curve.
                    model.BeginObjectiveEvaluation();
                    for (var i = 0; i < count; i++)
                        predictions[i].Add(model.EvaluateEnthalpy(i, withoffset: true));
                }
                finally
                {
                    model.EndObjectiveEvaluation();
                }
            }

            for (var i = 0; i < count; i++)
            {
                var values = predictions[i];
                if (values.Count == 0) values.Add(primary[i]);
                storage.SetDataPoint(i, true, Solution.SummarizeBootstrapDistribution(values, primary[i]));
                storage.SetDataPoint(i, false, Solution.SummarizeBootstrapDistribution(
                    values.Select(value => value - Solution.Offset), primary[i] - Solution.Offset));
            }
            return storage;
        }

        protected virtual void BeginObjectiveEvaluation() { }

        protected virtual void EndObjectiveEvaluation() { }

		public double LossFunction(double[] parameters, bool errorweighted)
		{
            LossFunctionMisc(parameters);
            try
            {
                BeginObjectiveEvaluation();
                var included = Data.Injections.Where(i => i.Include).ToList();
                double loss = 0;
                foreach (var inj in included)
                {
                    var res = ObjectiveResidual(inj, errorweighted, included);
                    loss += res * res;
                }
                return loss;
            }
            finally
            {
                EndObjectiveEvaluation();
            }
        }

        internal bool TryLossFunction(double[] parameters, bool errorweighted, out double loss)
        {
            LossFunctionMisc(parameters);
            try
            {
                BeginObjectiveEvaluation();
                var included = Data.Injections.Where(i => i.Include).ToList();
                loss = 0;
                foreach (var injection in included)
                {
                    if (!TryObjectiveResidual(injection, errorweighted, included, out var residual))
                    {
                        loss = double.NaN;
                        return false;
                    }
                    var squared = residual * residual;
                    if (!FWEMath.IsFinite(squared) || !FWEMath.IsFinite(loss + squared))
                    {
                        loss = double.NaN;
                        return false;
                    }
                    loss += squared;
                }
                return FWEMath.IsFinite(loss);
            }
            finally
            {
                EndObjectiveEvaluation();
            }
        }

        public double[] LossFunctionResiduals(double[] parameters, bool errorweighted)
        {
            LossFunctionMisc(parameters);
            try
            {
                BeginObjectiveEvaluation();
                var included = Data.Injections.Where(i => i.Include).ToList();
                double[] loss = new double[included.Count()];
                int i = 0;
                foreach (var inj in included)
                {
                    loss[i] = ObjectiveResidual(inj, errorweighted, included);
                    i++;
                }
                return loss;
            }
            finally
            {
                EndObjectiveEvaluation();
            }
        }

        internal bool TryLossFunctionResiduals(
            double[] parameters,
            bool errorweighted,
            out double[] residuals)
        {
            LossFunctionMisc(parameters);
            try
            {
                BeginObjectiveEvaluation();
                var included = Data.Injections.Where(i => i.Include).ToList();
                residuals = new double[included.Count];
                for (var index = 0; index < included.Count; index++)
                {
                    if (TryObjectiveResidual(
                            included[index], errorweighted, included,
                            out residuals[index]))
                        continue;
                    residuals = null;
                    return false;
                }
                return true;
            }
            finally
            {
                EndObjectiveEvaluation();
            }
        }

        bool TryObjectiveResidual(
            InjectionData injection,
            bool errorWeighted,
            IReadOnlyCollection<InjectionData> includedInjections,
            out double residual)
        {
            residual = double.NaN;
            if (!TryEvaluate(injection.ID, withoffset: true, out var prediction))
                return false;

            residual = injection.PeakArea - prediction;
            if (errorWeighted)
                residual /= GetSigmaForWeighting(injection, includedInjections);
            return FWEMath.IsFinite(residual);
        }

        double ObjectiveResidual(
            InjectionData injection,
            bool errorWeighted,
            IReadOnlyCollection<InjectionData> includedInjections)
        {
            var residual = Residual(injection);
            if (!FWEMath.IsFinite(residual)) return InvalidObjectiveResidualPenalty;

            if (errorWeighted)
                residual /= GetSigmaForWeighting(injection, includedInjections);

            return FWEMath.IsFinite(residual)
                ? residual
                : InvalidObjectiveResidualPenalty;
        }

        internal bool HasFiniteIncludedPredictions()
        {
            foreach (var injection in Data.Injections.Where(candidate => candidate.Include))
            {
                if (!TryEvaluate(injection.ID, withoffset: true, out var prediction)
                    || !FWEMath.IsFinite(prediction))
                    return false;
            }

            return true;
        }

        internal static double GetSigmaForWeighting(InjectionData inj, IEnumerable<InjectionData> includedInjections)
        {
            double sigma = inj.PeakAreaError;

            if (FWEMath.IsFinite(sigma) && sigma > 0)
                return sigma;

            var fallback = includedInjections
                .Select(i => i.PeakAreaError)
                .Where(s => FWEMath.IsFinite(s) && s > 0);

            if (fallback.Count() > 0)
            {
                var fallbackvalue = fallback.Average();

                if (FWEMath.IsFinite(fallbackvalue) && fallbackvalue > 0)
                    return fallbackvalue;
            }

            // Last-resort numerical guard.
            return 1.0e-10;
        }

        void LossFunctionMisc(double[] parameters)
        {
            BootstrappedEvaluationStorage = null; //kill this object if the fitting algorithm touches this

            //Only way to cancel the Simplex algorithm seems to be from the loss function
            if (SolverInterface.TerminateAnalysisFlag.Up) throw new OptimizerStopException();

            Parameters.UpdateFromArray(parameters);
            ApplyModelOptions();
        }

        /// <summary>
        /// Get the unweighted model loss in microjoule
        /// </summary>
        /// <returns></returns>
		internal GaussianLikelihoodEvaluation ResidualStatistics()
		{
			return ResidualStatistics(errorWeighted: false);
		}

        internal GaussianLikelihoodEvaluation ResidualStatistics(bool errorWeighted)
        {
            return GaussianLikelihoodEvaluator.Evaluate(
                this,
                errorWeighted
                    ? GaussianLikelihoodMode.EstimatedWeightedVariance
                    : GaussianLikelihoodMode.EstimatedCommonVariance);
		}

		public double Loss()
		{
			return ResidualStatistics().RmsdMicrojoules;
		}

        public double Residual(InjectionData inj) => inj.PeakArea - Evaluate(inj.ID, withoffset: true);

        public virtual Model GenerateSyntheticModel()
        {
            return GenerateSyntheticModel(BootstrapRandomStreams.CreateOne());
        }

        internal virtual Model GenerateSyntheticModel(Random random)
        {
            return GenerateSyntheticModel(random, ModelCloneOptions);
        }

        internal virtual Model GenerateSyntheticModel(Random random, ModelCloneOptions options)
        {
            var mdl = new Model(Data.GetSynthClone(options, random));

            SetSynthModelParameters(mdl, random, options);

            return mdl;
        }

        internal void SetSynthModelParameters(Model mdl)
        {
            SetSynthModelParameters(mdl, BootstrapRandomStreams.CreateOne());
        }

        internal void SetSynthModelParameters(Model mdl, Random random)
            => SetSynthModelParameters(mdl, random, ModelCloneOptions);

        internal void SetSynthModelParameters(Model mdl, Random random, ModelCloneOptions options)
        {
            mdl.HeatMethod = HeatMethod;
            mdl.Data.HeatMethod = HeatMethod;
            foreach (var par in Parameters.Table)
            {
                var _par = par.Value.Copy();
                if (options.EffectiveUnlockBootstrapParameters)
                    _par.Unlock();

                mdl.Parameters.AddOrUpdateParameter(_par);
            }

            foreach (var opt in ModelOptions)
            {
                var newopt = opt.Value.Copy();
                newopt.ParameterValue = options.EffectiveSampleModelOptionParameters
                    ? new(newopt.ParameterValue.Sample(random))
                    : new(newopt.ParameterValue.Value);
                mdl.ModelOptions.Add(opt.Key, newopt);
            }
        }
    }

    public class SolutionInterface
	{
        public string Guid { get; private set; } = System.Guid.NewGuid().ToString();
        /// <summary>
        /// Optional per-render context used by publication/result presenters.
        /// Keeping this on the solution avoids mutating process-wide settings
        /// while a figure is being built.
        /// </summary>
        public EnergyUnit? PresentationEnergyUnitOverride { get; set; }
        public EnergyUnit ReportEnergyUnit => PresentationEnergyUnitOverride ?? Model.ReportEnergyUnit;
        public string ParentSolutionID { get; set; }
        public Model Model { get; protected set; }
        public ExperimentData Data => Model.Data;
        public AnalysisModel ModelType => Model.ModelType;
        public IDictionary<AttributeKey, ExperimentAttribute> ModelOptions => Model.ModelOptions;
        public Dictionary<ParameterType, FloatWithError> Parameters { get; } = new Dictionary<ParameterType, FloatWithError>();
        public GlobalSolution ParentSolution { get; private set; }
        internal AnalysisResultValiditySnapshot FitInputSnapshot { get; set; }
        public SolverConvergence Convergence { get; private set; }
        public ErrorEstimationMethod ErrorMethod { get; set; } = ErrorEstimationMethod.None;
        ProfileLikelihoodRunResult profileLikelihoodRun;
        public ProfileLikelihoodRunResult ProfileLikelihoodRun
        {
            get => profileLikelihoodRun;
            internal set
            {
                if (ReferenceEquals(profileLikelihoodRun, value)) return;
                profileLikelihoodRun = value;
                ParentSolution?.TouchPresentation();
            }
        }
        public ProfileLikelihoodRunResult ProfileLikelihood => ProfileLikelihoodRun;
        public FitInformationCriteria InformationCriteria { get; private set; }
        public NullModelComparison NullComparison { get; internal set; }
        public virtual List<SolutionInterface> BootstrapSolutions { get; protected set; }
        DerivedRefitEstimates derivedRefitEstimates;
        bool HasProfileRun => ProfileLikelihoodRun != null || ParentSolution?.ProfileLikelihoodRun != null;
        private protected DerivedRefitEstimates RefitEstimates => HasProfileRun ? null : derivedRefitEstimates;
        internal IReadOnlyList<AnalysisCValue> RefitCValues => RefitEstimates?.CValues;

        private protected sealed class DerivedRefitEstimates
        {
            internal Dictionary<ParameterType, FloatWithError?> Thermodynamics { get; } = new();
            internal FloatWithError? TotalEnthalpy { get; set; }
            internal (FloatWithError? Ka, FloatWithError? Kd, FloatWithError? Enthalpy) Apparent { get; set; }
            internal IReadOnlyList<AnalysisCValue> CValues { get; set; }
        }
		public bool ParameterBoundaryHit { get; private set; }
		public bool BootstrapParameterBoundaryHit => BootstrapSolutions?.Any(solution => solution?.ParameterBoundaryHit == true) == true;
		internal int? BootstrapReplicateIndex { get; set; }
		
        public bool UseWeightedFitting { get; set; } = false;
        public bool IsValid { get; private set; } = true;
        public bool IsGlobalAnalysisSolution => ParentSolution != null && ParentSolution.Model.Parameters.Constraints.Where(con => con.Value != VariableConstraint.None).Count() > 0;
        public string SolutionName => (IsGlobalAnalysisSolution ? "Global." : "") + Model.ModelName.Replace(" ", "").Replace("-", "");
        public double Temp => ParentSolution?.Model.Parameters.Constraints.Values.Contains(VariableConstraint.ThermodynamicallyLinked) == true
            ? Model.Parameters.ExperimentTemperature - 273.15 : Data.MeasuredTemperature;
        public double TempKelvin => Temp + 273.15;
		public double UnweightedRmsd => Convergence.UnweightedRmsd;
		public double Loss => UnweightedRmsd;
        public double? Objective => Convergence?.Objective;
        public Energy? MolarRMSD => Convergence?.MolarRMSD;
        public FloatWithError TotalEnthalpy => RefitEstimates?.TotalEnthalpy ?? FittedTotalEnthalpy;

        private protected FloatWithError FittedTotalEnthalpy
        {
            get
            {
                var dH = new FloatWithError(0.0);
                foreach (var par in ParametersConformingToKey(ParameterType.Enthalpy1)) dH += par;
                return dH;
            }
        }
        public List<FloatWithError> ParametersConformingToKey(ParameterType key)
        {
            try
            {
                var pars = new Dictionary<ParameterType, FloatWithError>(Parameters);
                var values = pars.Where(par => par.Key.GetProperties().ParentType == key).Select(par => par.Value).ToList();

                return values;
            }
            catch
            {
                var pars = new Dictionary<ParameterType, FloatWithError>(Parameters);
                var values = pars.Where(par => par.Key.GetProperties().ParentType == key).Select(par => par.Value).ToList();

                return values;
            }
        }

        //public virtual FloatWithError K => FWEMath.Pow(10.0, Parameters[ParameterType.Affinity1]);
        public virtual Energy Offset => Parameters[ParameterType.Offset].Energy;

        protected bool UseSyringeCorrectionMode
        {
            get
            {
                if (ModelOptions.ContainsKey(AttributeKey.UseSyringeActiveFraction))
                    return ModelOptions[AttributeKey.UseSyringeActiveFraction].BoolValue;

                return false;
            }
        }

        public void SetID(string guid) => Guid = guid;

        internal void SetInformationCriteria(FitInformationCriteria informationCriteria)
        {
            InformationCriteria = informationCriteria;
        }

        public List<FloatWithError> GetCorrectedStoichiometryGuides()
        {
            var nValues = ParametersConformingToKey(ParameterType.Nvalue1);

            if (!UseSyringeCorrectionMode)
                return nValues;

            double site1 = ModelOptions[AttributeKey.NumberOfSites1].DoubleValue;
            double site2 = ModelOptions.ContainsKey(AttributeKey.NumberOfSites2) ? ModelOptions[AttributeKey.NumberOfSites2].DoubleValue : site1;

            var corrected = new List<FloatWithError>(nValues.Count);

            for (int i = 0; i < nValues.Count; i++)
            {
                double siteScale = i == 1 ? site2 : site1;
                corrected.Add((1.0 / nValues[i]) * siteScale);
            }

            return corrected;
        }

        public virtual List<FloatWithError> GetCorrectedEnthalpyGuides()
        {
            if (UseSyringeCorrectionMode)
            {
                var ns = ParametersConformingToKey(ParameterType.Nvalue1);
                var hs = new List<FloatWithError>(ns.Count);

                int i = 0;
                foreach (var h in ParametersConformingToKey(ParameterType.Enthalpy1))
                {
                    hs.Add(ns[i] * h);

                    i++;
                }

                return hs;
            }  

            return ParametersConformingToKey(ParameterType.Enthalpy1);
        }

        public void SetParentSolution(GlobalSolution parent)
        {
            if (parent != null) // Set directly
            {
                ParentSolution = parent;
            }
            else if (!string.IsNullOrWhiteSpace(ParentSolutionID)) // Resolve from loaded ID
            {
                parent = DataManager.Results.Find(res => res.Solution.UniqueID == ParentSolutionID)?.Solution;

                if (parent != null)
                    SetParentSolution(parent);
            }
        }

		public void Invalidate()
        {
            IsValid = false;

            if (IsGlobalAnalysisSolution && ParentSolution.IsValid)
            {
                ParentSolution.Invalidate();
            }

            Data.UpdateSolution();
        }

        /// <summary>
        /// Marks this stored solution invalid without changing the model attached to
        /// its experiment or publishing a separate experiment update.  Processing
        /// changes can affect several saved results for the same experiment; their
        /// updates are coalesced by <see cref="DataManager"/>.
        /// </summary>
        internal void InvalidateForExperimentChange()
        {
            IsValid = false;
        }
		
		public static SolutionInterface FromModel(Model model, SolverConvergence convergence)
		{
            SolutionInterface solution = null;

            switch (model.ModelType)
			{
				case AnalysisModel.OneSetOfSites: solution = new OneSetOfSites.ModelSolution(model); break;
				case AnalysisModel.TwoSetsOfSites: solution = new TwoSetsOfSites.ModelSolution(model); break;
                case AnalysisModel.CompetitiveBinding: solution = new CompetitiveBinding.ModelSolution(model); break;
                case AnalysisModel.SequentialBindingSites: solution = new SequentialBindingSites.ModelSolution(model); break;
                case AnalysisModel.Dissociation: solution = new Dissociation.ModelSolution(model); break;
                case AnalysisModel.Offset: solution = new Offset.ModelSolution(model); break;
				default: throw new Exception("Model Solution not implemented");
			}

            solution.Convergence = convergence;
            solution.ParameterBoundaryHit = HasRelevantParameterBoundaryContact(model, convergence);

            foreach (var par in model.Parameters.Table) solution.Parameters.Add(par.Key, new (par.Value.Value));

            return solution;
		}

        static bool HasRelevantParameterBoundaryContact(Model model, SolverConvergence convergence)
        {
            var experimentId = model?.Data?.UniqueID;
            return convergence?.ParameterBoundaryContacts?.Any(contact =>
                contact != null
                && (contact.Scope == ParameterBoundaryScope.Shared
                    || contact.Scope == ParameterBoundaryScope.Local
                    && string.Equals(contact.ExperimentIdentity, experimentId, StringComparison.Ordinal))) == true;
        }

        public virtual List<Tuple<ParameterType, Func<SolutionInterface, FloatWithError>>> DependenciesToReport => new List<Tuple<ParameterType, Func<SolutionInterface, FloatWithError>>>();

        /// <summary>
        /// This method returns a parameter table with values in the expected form.
        /// </summary>
        /// <returns>Affinity -> Kd</returns>
        public virtual Dictionary<ParameterType, FloatWithError> ReportParameters => new Dictionary<ParameterType, FloatWithError>();

        bool HasStoredOnlyLinkedUncertainty(ThermodynamicParameterSlot slot) =>
            ParentSolution.ProfileLikelihoodRun == null && BootstrapSolutions.Count > 0
            && !ParentSolution.BootstrapSolutions.Any(replicate => replicate.Model.Parameters.GlobalTable.ContainsKey(slot.Gibbs));

        protected FloatWithError LinkedThermodynamicParameter(ParameterType key, FloatWithError fallback)
        {
            if (ParentSolution == null || !ThermodynamicParameterSlots.TryResolve(key, out var slot, out var family)
                || ParentSolution.Model.Parameters.GetConstraintForParameter(slot.Affinity) != VariableConstraint.ThermodynamicallyLinked)
                return fallback;
            if (HasStoredOnlyLinkedUncertainty(slot)) return fallback;
            var evaluated = LinkedThermodynamicEvaluation.Build(ParentSolution, slot, family, this).Evaluate(Temp);
            // Report the saved member center even when the uncertainty method is incomplete.
            var shift = fallback.Value - evaluated.Value;
            return new FloatWithError(fallback.Value, evaluated.SD, evaluated.Lower + shift, evaluated.Upper + shift);
        }

        /// <summary>
        /// Returns a directly transformed profile coordinate for reporting. A
        /// shared global profile is consulted through the owning solution so
        /// member reports do not average repeated copies of that coordinate.
        /// </summary>
        protected FloatWithError ProfileMappedParameter(ParameterType parameter,
            Func<double, double> transform, FloatWithError fallback)
        {
            if (ParentSolution != null && ThermodynamicParameterSlots.TryResolve(parameter, out var linkedSlot, out var linkedFamily)
                && linkedFamily == ThermodynamicParameterFamily.Affinity
                && ParentSolution.Model.Parameters.GetConstraintForParameter(parameter) == VariableConstraint.ThermodynamicallyLinked)
            {
                if (HasStoredOnlyLinkedUncertainty(linkedSlot)) return fallback;
                var curve = LinkedThermodynamicEvaluation.Build(ParentSolution, linkedSlot,
                    ThermodynamicParameterFamily.Gibbs, this);
                var gibbs = curve.Evaluate(Temp);
                double Convert(double value) => transform(GlobalConstraintSemantics.Log10AffinityFromGibbs(value, TempKelvin));
                if (curve.Replicates.Count > 0)
                    return new FloatWithError(curve.Replicates.Select(replicate => Convert(replicate.EvaluateScalar(Temp))), fallback.Value);
                var lower = Convert(gibbs.Lower);
                var upper = Convert(gibbs.Upper);
                var sd = ProfileLikelihoodEstimator.EquivalentStandardDeviation(fallback.Value,
                    Math.Min(lower, upper), Math.Max(lower, upper));
                return new FloatWithError(fallback.Value, sd, Math.Min(lower, upper), Math.Max(lower, upper));
            }
            var localRun = ProfileLikelihoodRun;
            var coordinate = localRun?.CanUseIntervals == true ? localRun.Coordinates.FirstOrDefault(c =>
                c.Id.Parameter == parameter && c.Id.Scope == ParameterBoundaryScope.Local
                && string.Equals(c.Id.ExperimentIdentity, Data?.UniqueID, StringComparison.Ordinal)) : null;
            var parentRun = ParentSolution?.ProfileLikelihoodRun;
            if (parentRun?.CanUseIntervals != true) parentRun = null;
            var parentLocal = parentRun?.Coordinates.FirstOrDefault(c =>
                c.Id.Parameter == parameter && c.Id.Scope == ParameterBoundaryScope.Local
                && string.Equals(c.Id.ExperimentIdentity, Data?.UniqueID, StringComparison.Ordinal));
            var shared = parentRun?.Coordinates.FirstOrDefault(c =>
                c.Id.Parameter == parameter && c.Id.Scope == ParameterBoundaryScope.Shared);
            if (coordinate == null) coordinate = parentLocal ?? shared;
            if (coordinate == null && parentRun != null
                && ThermodynamicParameterSlots.TryResolve(parameter, out var slot, out var family)
                && family == ThermodynamicParameterFamily.Affinity)
            {
                var gibbs = parentRun.Coordinates.FirstOrDefault(c =>
                    c.Id.Parameter == slot.Gibbs && c.Id.Scope == ParameterBoundaryScope.Shared);
                if (gibbs != null && ParentSolution.Model.Parameters.GetConstraintForParameter(parameter) == VariableConstraint.TemperatureDependent)
                    return gibbs.Transform(value => transform(
                        GlobalConstraintSemantics.Log10AffinityFromGibbs(value, TempKelvin)));
            }
            if (coordinate != null && coordinate.HasCompleteInterval)
                return coordinate.Transform(transform);
            return fallback;
        }

        public virtual List<Tuple<string, string>> UISolutionParameters(FinalFigureDisplayParameters info)
        {
            var output = new List<Tuple<string, string>>();

            if (info.HasFlag(FinalFigureDisplayParameters.Model))
            {
                output.Add(new(SolutionName, Convergence == null ? "" : Loss.ToString("G3")));
                //output.Add(new(SolutionName, ""));
            }

            return output;
        }

        public List<Tuple<string,string>> UIExperimentModelAttributes(DisplayAttributeOptions info)
        {
            if (info.HasFlag(DisplayAttributeOptions.UsedInAnalysis))
            {
                if (Model.ModelType == AnalysisModel.CompetitiveBinding) info |= DisplayAttributeOptions.Competitor;

                if (ParentSolution != null)
                {
                    var result = DataManager.Results.Find(r => r.Solution == this.ParentSolution);

                    if (result?.IsElectrostaticsAnalysisDependenceEnabled == true) info |= DisplayAttributeOptions.Salt;
                    if (result?.IsProtonationAnalysisEnabled == true) info |= DisplayAttributeOptions.ProtonationEnthalpy;
                }
            }

            var output = new List<Tuple<string, string>>();

            if (info.HasFlag(DisplayAttributeOptions.Competitor) && Model.Data.Attributes.Exists(att => att.Key == AttributeKey.PreboundLigandConc))
            {
                var att = Model.Data.Attributes.Find(att => att.Key == AttributeKey.PreboundLigandConc);
                output.Add(new(att.GetDisplayName(), att.ParameterValue.AsFormattedConcentration(true)));
            }

            if (info.HasFlag(DisplayAttributeOptions.Buffer) && Model.Data.Attributes.Exists(att => att.Key == AttributeKey.Buffer))
            {
                foreach (var opt in Model.Data.Attributes.FindAll(att => att.Key == AttributeKey.Buffer)) output.Add(new(opt.ParameterValue.AsFormattedConcentration(ConcentrationUnit.mM, true) + " " + ((Buffer)opt.IntValue).GetProperties().AttributedName + " pH " + opt.DoubleValue.ToString("F1"), ""));
            }

            if (info.HasFlag(DisplayAttributeOptions.Salt) && Model.Data.Attributes.Exists(att => att.Key == AttributeKey.Salt))
            {
                foreach (var opt in Model.Data.Attributes.FindAll(att => att.Key == AttributeKey.Salt)) output.Add(new(opt.ParameterValue.AsFormattedConcentration(ConcentrationUnit.mM, true) + " " + ((Salt)opt.IntValue).GetProperties().AttributedName, ""));
            }

            if (info.HasFlag(DisplayAttributeOptions.IonicStrength) && Model.Data.Attributes.Exists(att => att.Key == AttributeKey.Salt))
            {
                output.Add(new("[I]", new FloatWithError(DataManager.Results.Find(result => result.Solution == ParentSolution)?.GetSaltAnalysisIonicStrength(Model.Data)
                    ?? BufferAttribute.GetIonicStrength(Model.Data)).AsF1FormattedConcentration(true)));
            }

            if (info.HasFlag(DisplayAttributeOptions.ProtonationEnthalpy)
                && BufferAttribute.TryGetIonizationEnthalpy(Model.Data, out var bufferEnthalpy))
            {
                output.Add(new(MarkdownStrings.IonizationEnthalpy, bufferEnthalpy.ToString(ReportEnergyUnit, "F1", true, true)));
            }

            return output;
        }

        public void SetBootstrapSolutions(List<SolutionInterface> list)
		{
			BootstrapSolutions = ValidateBootstrapSolution(list);

            if (BootstrapSolutions.Count > 0) ComputeErrorsFromBootstrapSolutions();
            else derivedRefitEstimates = null;
            ParentSolution?.TouchPresentation();
		}

        internal FloatWithError SummarizeBootstrapDistribution(IEnumerable<double> distribution, double primaryValue)
        {
            return new FloatWithError(distribution, primaryValue);
        }

        internal void RefreshDerivedRefitEstimates() => derivedRefitEstimates =
            BootstrapSolutions?.Count > 0 && !HasProfileRun ? BuildDerivedRefitEstimates() : null;

        private protected virtual DerivedRefitEstimates BuildDerivedRefitEstimates() => null;

        internal FloatWithError? SummarizeDerivedRefits(FloatWithError? primary, IEnumerable<FloatWithError?> refits)
        {
            if (!primary.HasValue || !SummaryUncertainty.HasValue(primary.Value)) return null;

            var center = primary.Value.Value;
            var values = new List<double>(BootstrapSolutions.Count);
            foreach (var refit in refits)
            {
                if (!refit.HasValue || !SummaryUncertainty.HasValue(refit.Value))
                    return new FloatWithError(center);
                values.Add(refit.Value.Value);
            }

            var estimate = SummarizeBootstrapDistribution(values, center);
            return FWEMath.IsFinite(estimate.SD) ? estimate : new FloatWithError(center);
        }

        /// <summary>
        /// Restores bootstrap replicates that have already passed storage shape and
        /// identity validation. Persisted data must not be filtered through the
        /// parameter limits selected in the current application session.
        /// </summary>
        internal void RestoreBootstrapSolutions(List<SolutionInterface> list)
        {
            BootstrapSolutions = list ?? new List<SolutionInterface>();
            derivedRefitEstimates = null;
            ParentSolution?.TouchPresentation();
        }

        internal void RestoreValidity(bool isValid)
        {
            IsValid = isValid;
        }

        internal void RestoreParameterBoundaryHit(bool parameterBoundaryHit)
        {
            ParameterBoundaryHit = parameterBoundaryHit;
        }

        List<SolutionInterface> ValidateBootstrapSolution(List<SolutionInterface> list)
        {
            var validated = new List<SolutionInterface>();
            if (list == null) return validated;

            var expectedParameterKeys = new HashSet<ParameterType>(Parameters.Keys);

            foreach (var sol in list)
            {
                if (sol?.Model == null || sol.ModelType != ModelType) continue;
                if (!expectedParameterKeys.SetEquals(sol.Parameters.Keys)) continue;

                validated.Add(sol);
            }

            return validated;
        }

        public virtual void ComputeErrorsFromBootstrapSolutions()
        {
            RefreshDerivedRefitEstimates();
            Data.UpdateSolution(null);
        }

        //public virtual string GetClipboardString(double magnitude, EnergyUnit eunit)
        //{
        //    return null;
        //}
    }

    [Flags]
    public enum FinalFigureDisplayParameters
    {
        None = 0,
        Model = 1,
        Nvalue = 2,
        Affinity = 4,
        Enthalpy = 8,
        Entropy = 16,
        Gibbs = 32,
        Offset = 64,

        Temperature = 128,
        Concentrations = 256,

        Attributes = 512,

        Misc = 1024,
        InjectionDelay = 2048,
        Instrument = 4096,

        Thermodynamic = Nvalue | Affinity | Enthalpy,
        Fitted = Thermodynamic | Offset,
        Derived = Entropy | Gibbs,
        ExperimentInfo = Temperature | Concentrations | InjectionDelay | Instrument,

        Default = Model | Thermodynamic | Derived | Temperature | Concentrations | Attributes,
        All = Model | Fitted | Offset | Derived | ExperimentInfo | Attributes | Misc,

        ListView = Model | Affinity | Enthalpy,
        AnalysisView = Model | Fitted | Derived | Misc
    }

    [Flags]
    public enum DisplayAttributeOptions
    {
        None = 0,
        UsedInAnalysis = 1,
        Buffer = 2,
        Salt = 4,
        IonicStrength = 8,
        ProtonationEnthalpy = 16,
        Competitor = 32,

        All = Buffer | Salt | IonicStrength | ProtonationEnthalpy | Competitor,
        Solvent = Buffer | Salt,

        Default = UsedInAnalysis,
    }

    public class BootstrappedEvaluationStorage
    {
        readonly InjectionHeatMethod heatMethod;
        readonly int processingRevision;
        readonly SolutionInterface solution;
        readonly List<SolutionInterface> bootstrapSolutions;
        readonly bool[] offsetReady;
        readonly bool[] subtractedReady;
        public int BootstrapIterations { get; set; } = -1;

        public FloatWithError[] OffsetDataPoint { get; set; }
        public FloatWithError[] SubtractedDataPoint { get; set; }

        public BootstrappedEvaluationStorage(Model model)
        {
            heatMethod = model.HeatMethod;
            processingRevision = model.Data.ProcessingRevision;
            solution = model.Solution;
            bootstrapSolutions = solution.BootstrapSolutions;
            OffsetDataPoint = new FloatWithError[model.Data.InjectionCount];
            SubtractedDataPoint = new FloatWithError[model.Data.InjectionCount];
            offsetReady = new bool[model.Data.InjectionCount];
            subtractedReady = new bool[model.Data.InjectionCount];

            BootstrapIterations = model.Solution.BootstrapSolutions.Count;
        }

        public bool IsValid(Model model, int inj, bool withoffset)
        {
            if (!Matches(model)) return false;
            return withoffset ? OffsetDataPoint != null && offsetReady[inj]
                : SubtractedDataPoint != null && subtractedReady[inj];
        }

        internal bool Matches(Model model) => heatMethod == model.HeatMethod
            && processingRevision == model.Data.ProcessingRevision
            && OffsetDataPoint.Length == model.Data.InjectionCount
            && ReferenceEquals(solution, model.Solution)
            && ReferenceEquals(bootstrapSolutions, model.Solution?.BootstrapSolutions)
            && model.Solution?.BootstrapSolutions.Count == BootstrapIterations;

        public void Evaluate(Model model)
        {

        }

        public void SetDataPoint(int inj, bool withoffset, FloatWithError dp)
        {
            if (!withoffset)
            {
                SubtractedDataPoint[inj] = dp;
                subtractedReady[inj] = true;
            }
            else
            {
                OffsetDataPoint[inj] = dp;
                offsetReady[inj] = true;
            }
        }

        public FloatWithError GetDataPoint(int inj, bool withoffset)
        {
            if (!withoffset) return SubtractedDataPoint[inj];
            else return OffsetDataPoint[inj];

        }
    }
}
