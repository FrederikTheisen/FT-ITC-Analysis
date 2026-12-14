// WARNING
//
// This file has been generated automatically by Visual Studio to store outlets and
// actions made in the UI designer. If it is removed, they will be lost.
// Manual changes to this file may not be handled correctly.
//
using Foundation;
using System.CodeDom.Compiler;

using AnalysisITC.Core.Application;
using AnalysisITC.Core.Analysis;
using AnalysisITC.Core.Analysis.Models;
using AnalysisITC.Core.Data;
using AnalysisITC.Core.DataReaders;
using AnalysisITC.Core.Export;
using AnalysisITC.Core.Numerics;
using AnalysisITC.Core.Presentation;
using AnalysisITC.Core.Processing;
using AnalysisITC.Core.Units;
using AnalysisITC.Core.Utilities;

namespace AnalysisITC
{
	[Register ("FinalFigureViewController")]
	partial class FinalFigureViewController
	{
        [Outlet]
        AppKit.NSStepper EmbeddedFitLineWidthControl { get; set; }
        [Outlet]
        AppKit.NSTextField EmbeddedFitLineWidthLabel { get; set; }

		[Outlet]
		AppKit.NSView BoxView { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedAddGapToResidualPlot { get; set; }

		[Outlet]
		AppKit.NSMenu EmbeddedAttributeDisplayOptionsControl { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedBadDataErrorBars { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedIncludeBadDataInAutoYScaling { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedBaselineLayerControl { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedBaselineStyleControl { get; set; }

		[Outlet]
		AppKit.NSStepper EmbeddedBaselineThicknessControl { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedBaselineThicknessLabel { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedCellNameField { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedConcentrationDetailControl { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedDataXMaxField { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedDataXMinField { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedDataXTickLabel { get; set; }

		[Outlet]
		AppKit.NSStepper EmbeddedDataXTickStepper { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedDataYMaxField { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedDataYMinField { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedDataYTickLabel { get; set; }

		[Outlet]
		AppKit.NSStepper EmbeddedDataYTickStepper { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedDrawBaseline { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedDrawConfidence { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedPlottedModelControl { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedModelAssessmentLabel { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedDrawCorrected { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedDrawErrorBars { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedDrawOffsetCorrected { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedDrawParameterGuides { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedDrawZeroLine { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedEnergyUnitControl { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedEnthalpyAxisTitleLabel { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedExportSelectionControl { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedFitXMaxField { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedFitXMinField { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedFitXTickLabel { get; set; }

		[Outlet]
		AppKit.NSStepper EmbeddedFitXTickStepper { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedFitYMaxField { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedFitYMinField { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedFitYTickLabel { get; set; }

		[Outlet]
		AppKit.NSStepper EmbeddedFitYTickStepper { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedHeightLabel { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedHideBadData { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedInformationBoxPositionControl { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedIntegrationRegionStyleControl { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedModelInfoControl { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedFitParametersControl { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedMolarRatioAxisTitleLabel { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedNameDisplayModeControl { get; set; }

		[Outlet]
		AppKit.NSMenu EmbeddedParameterDisplayOptionsControl { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedPowerAxisTitleLabel { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedSanitizeTicks { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedShowAxisTitles { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedShowDataGraphControl { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedShowIntegrationRegions { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedShowParametersControl { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedShowTextUncertaintiesControl { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedShowResiduals { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedSplineInterpolationControl { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedSymbolControl { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedSymbolSizeLabel { get; set; }

		[Outlet]
		AppKit.NSStepper EmbeddedSymbolSizeStepper { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedSyringeNameField { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedTemperatureDetailControl { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedTimeAxisTitleLabel { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedTextUncertaintyStyleControl { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl EmbeddedTimeUnitControl { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedUnifiedHeatAxis { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedUnifiedMolarRatioAxis { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedUnifiedPowerAxis { get; set; }

		[Outlet]
		AppKit.NSSwitch EmbeddedUseNameAttributes { get; set; }

		[Outlet]
		AppKit.NSTextField EmbeddedWidthLabel { get; set; }

		[Outlet]
		AnalysisITC.FinalFigureGraphView FinalFigureGraph { get; set; }

		[Outlet]
		AppKit.NSSegmentedControl PublishOptionsTabControl { get; set; }

		[Outlet]
		AppKit.NSTabView PublishOptionsTabView { get; set; }

		[Outlet]
		AppKit.NSTextField PublishSummaryLabel { get; set; }

        [Outlet]
        AppKit.NSTextField PublishFitWarningLabel { get; set; }

		[Action ("AttributeOptionAction:")]
		partial void AttributeOptionAction (Foundation.NSObject sender);

		[Action ("ControlChanged:")]
		partial void ControlChanged (Foundation.NSObject sender);

		[Action ("ControlClicked:")]
		partial void ControlClicked (Foundation.NSObject sender);

		[Action ("ExportGraphButtonClick:")]
		partial void ExportGraphButtonClick (Foundation.NSObject sender);

		[Action ("ExportSelectionChanged:")]
		partial void ExportSelectionChanged (Foundation.NSObject sender);

		[Action ("ParameterOptionAction:")]
		partial void ParameterOptionAction (Foundation.NSObject sender);

		[Action ("PublishOptionsTabControlChanged:")]
		partial void PublishOptionsTabControlChanged (Foundation.NSObject sender);
		
		void ReleaseDesignerOutlets ()
		{
            if (EmbeddedFitLineWidthControl != null) { EmbeddedFitLineWidthControl.Dispose(); EmbeddedFitLineWidthControl = null; }
            if (EmbeddedFitLineWidthLabel != null) { EmbeddedFitLineWidthLabel.Dispose(); EmbeddedFitLineWidthLabel = null; }

			if (BoxView != null) {
				BoxView.Dispose ();
				BoxView = null;
			}

			if (EmbeddedAddGapToResidualPlot != null) {
				EmbeddedAddGapToResidualPlot.Dispose ();
				EmbeddedAddGapToResidualPlot = null;
			}

			if (EmbeddedBaselineLayerControl != null) {
				EmbeddedBaselineLayerControl.Dispose ();
				EmbeddedBaselineLayerControl = null;
			}

			if (EmbeddedBaselineStyleControl != null) {
				EmbeddedBaselineStyleControl.Dispose ();
				EmbeddedBaselineStyleControl = null;
			}

			if (EmbeddedAttributeDisplayOptionsControl != null) {
				EmbeddedAttributeDisplayOptionsControl.Dispose ();
				EmbeddedAttributeDisplayOptionsControl = null;
			}

			if (EmbeddedBaselineThicknessControl != null) {
				EmbeddedBaselineThicknessControl.Dispose ();
				EmbeddedBaselineThicknessControl = null;
			}

			if (EmbeddedBaselineThicknessLabel != null) {
				EmbeddedBaselineThicknessLabel.Dispose ();
				EmbeddedBaselineThicknessLabel = null;
			}

			if (EmbeddedBadDataErrorBars != null) {
				EmbeddedBadDataErrorBars.Dispose ();
				EmbeddedBadDataErrorBars = null;
			}

			if (EmbeddedIncludeBadDataInAutoYScaling != null) {
				EmbeddedIncludeBadDataInAutoYScaling.Dispose ();
				EmbeddedIncludeBadDataInAutoYScaling = null;
			}

			if (EmbeddedConcentrationDetailControl != null) {
				EmbeddedConcentrationDetailControl.Dispose ();
				EmbeddedConcentrationDetailControl = null;
			}

			if (EmbeddedCellNameField != null) {
				EmbeddedCellNameField.Dispose ();
				EmbeddedCellNameField = null;
			}

			if (EmbeddedDataXMaxField != null) {
				EmbeddedDataXMaxField.Dispose ();
				EmbeddedDataXMaxField = null;
			}

			if (EmbeddedDataXMinField != null) {
				EmbeddedDataXMinField.Dispose ();
				EmbeddedDataXMinField = null;
			}

			if (EmbeddedDataXTickLabel != null) {
				EmbeddedDataXTickLabel.Dispose ();
				EmbeddedDataXTickLabel = null;
			}

			if (EmbeddedDataXTickStepper != null) {
				EmbeddedDataXTickStepper.Dispose ();
				EmbeddedDataXTickStepper = null;
			}

			if (EmbeddedDataYMaxField != null) {
				EmbeddedDataYMaxField.Dispose ();
				EmbeddedDataYMaxField = null;
			}

			if (EmbeddedDataYMinField != null) {
				EmbeddedDataYMinField.Dispose ();
				EmbeddedDataYMinField = null;
			}

			if (EmbeddedDataYTickLabel != null) {
				EmbeddedDataYTickLabel.Dispose ();
				EmbeddedDataYTickLabel = null;
			}

			if (EmbeddedDataYTickStepper != null) {
				EmbeddedDataYTickStepper.Dispose ();
				EmbeddedDataYTickStepper = null;
			}

			if (EmbeddedDrawBaseline != null) {
				EmbeddedDrawBaseline.Dispose ();
				EmbeddedDrawBaseline = null;
			}

			if (EmbeddedDrawConfidence != null) {
				EmbeddedDrawConfidence.Dispose ();
				EmbeddedDrawConfidence = null;
			}

			if (EmbeddedPlottedModelControl != null) {
				EmbeddedPlottedModelControl.Dispose ();
				EmbeddedPlottedModelControl = null;
			}

			if (EmbeddedModelAssessmentLabel != null) {
				EmbeddedModelAssessmentLabel.Dispose ();
				EmbeddedModelAssessmentLabel = null;
			}

			if (EmbeddedDrawCorrected != null) {
				EmbeddedDrawCorrected.Dispose ();
				EmbeddedDrawCorrected = null;
			}

			if (EmbeddedDrawErrorBars != null) {
				EmbeddedDrawErrorBars.Dispose ();
				EmbeddedDrawErrorBars = null;
			}

			if (EmbeddedDrawOffsetCorrected != null) {
				EmbeddedDrawOffsetCorrected.Dispose ();
				EmbeddedDrawOffsetCorrected = null;
			}

			if (EmbeddedDrawParameterGuides != null) {
				EmbeddedDrawParameterGuides.Dispose ();
				EmbeddedDrawParameterGuides = null;
			}

			if (EmbeddedDrawZeroLine != null) {
				EmbeddedDrawZeroLine.Dispose ();
				EmbeddedDrawZeroLine = null;
			}

			if (EmbeddedEnergyUnitControl != null) {
				EmbeddedEnergyUnitControl.Dispose ();
				EmbeddedEnergyUnitControl = null;
			}

			if (EmbeddedEnthalpyAxisTitleLabel != null) {
				EmbeddedEnthalpyAxisTitleLabel.Dispose ();
				EmbeddedEnthalpyAxisTitleLabel = null;
			}

			if (EmbeddedExportSelectionControl != null) {
				EmbeddedExportSelectionControl.Dispose ();
				EmbeddedExportSelectionControl = null;
			}

			if (EmbeddedFitXMaxField != null) {
				EmbeddedFitXMaxField.Dispose ();
				EmbeddedFitXMaxField = null;
			}

			if (EmbeddedFitXMinField != null) {
				EmbeddedFitXMinField.Dispose ();
				EmbeddedFitXMinField = null;
			}

			if (EmbeddedFitXTickLabel != null) {
				EmbeddedFitXTickLabel.Dispose ();
				EmbeddedFitXTickLabel = null;
			}

			if (EmbeddedFitXTickStepper != null) {
				EmbeddedFitXTickStepper.Dispose ();
				EmbeddedFitXTickStepper = null;
			}

			if (EmbeddedFitYMaxField != null) {
				EmbeddedFitYMaxField.Dispose ();
				EmbeddedFitYMaxField = null;
			}

			if (EmbeddedFitYMinField != null) {
				EmbeddedFitYMinField.Dispose ();
				EmbeddedFitYMinField = null;
			}

			if (EmbeddedFitYTickLabel != null) {
				EmbeddedFitYTickLabel.Dispose ();
				EmbeddedFitYTickLabel = null;
			}

			if (EmbeddedFitYTickStepper != null) {
				EmbeddedFitYTickStepper.Dispose ();
				EmbeddedFitYTickStepper = null;
			}

			if (EmbeddedHeightLabel != null) {
				EmbeddedHeightLabel.Dispose ();
				EmbeddedHeightLabel = null;
			}

			if (EmbeddedHideBadData != null) {
				EmbeddedHideBadData.Dispose ();
				EmbeddedHideBadData = null;
			}

			if (EmbeddedInformationBoxPositionControl != null) {
				EmbeddedInformationBoxPositionControl.Dispose ();
				EmbeddedInformationBoxPositionControl = null;
			}

			if (EmbeddedIntegrationRegionStyleControl != null) {
				EmbeddedIntegrationRegionStyleControl.Dispose ();
				EmbeddedIntegrationRegionStyleControl = null;
			}

			if (EmbeddedModelInfoControl != null) {
				EmbeddedModelInfoControl.Dispose ();
				EmbeddedModelInfoControl = null;
			}

			if (EmbeddedFitParametersControl != null) {
				EmbeddedFitParametersControl.Dispose ();
				EmbeddedFitParametersControl = null;
			}

			if (EmbeddedMolarRatioAxisTitleLabel != null) {
				EmbeddedMolarRatioAxisTitleLabel.Dispose ();
				EmbeddedMolarRatioAxisTitleLabel = null;
			}

			if (EmbeddedNameDisplayModeControl != null) {
				EmbeddedNameDisplayModeControl.Dispose ();
				EmbeddedNameDisplayModeControl = null;
			}

			if (EmbeddedParameterDisplayOptionsControl != null) {
				EmbeddedParameterDisplayOptionsControl.Dispose ();
				EmbeddedParameterDisplayOptionsControl = null;
			}

			if (EmbeddedPowerAxisTitleLabel != null) {
				EmbeddedPowerAxisTitleLabel.Dispose ();
				EmbeddedPowerAxisTitleLabel = null;
			}

			if (EmbeddedSanitizeTicks != null) {
				EmbeddedSanitizeTicks.Dispose ();
				EmbeddedSanitizeTicks = null;
			}

			if (EmbeddedShowDataGraphControl != null) {
				EmbeddedShowDataGraphControl.Dispose ();
				EmbeddedShowDataGraphControl = null;
			}

			if (EmbeddedShowIntegrationRegions != null) {
				EmbeddedShowIntegrationRegions.Dispose ();
				EmbeddedShowIntegrationRegions = null;
			}

			if (EmbeddedShowParametersControl != null) {
				EmbeddedShowParametersControl.Dispose ();
				EmbeddedShowParametersControl = null;
			}

			if (EmbeddedShowTextUncertaintiesControl != null) {
				EmbeddedShowTextUncertaintiesControl.Dispose ();
				EmbeddedShowTextUncertaintiesControl = null;
			}

			if (EmbeddedShowResiduals != null) {
				EmbeddedShowResiduals.Dispose ();
				EmbeddedShowResiduals = null;
			}

			if (EmbeddedShowAxisTitles != null) {
				EmbeddedShowAxisTitles.Dispose ();
				EmbeddedShowAxisTitles = null;
			}

			if (EmbeddedSplineInterpolationControl != null) {
				EmbeddedSplineInterpolationControl.Dispose ();
				EmbeddedSplineInterpolationControl = null;
			}

			if (EmbeddedSymbolControl != null) {
				EmbeddedSymbolControl.Dispose ();
				EmbeddedSymbolControl = null;
			}

			if (EmbeddedSymbolSizeLabel != null) {
				EmbeddedSymbolSizeLabel.Dispose ();
				EmbeddedSymbolSizeLabel = null;
			}

			if (EmbeddedSymbolSizeStepper != null) {
				EmbeddedSymbolSizeStepper.Dispose ();
				EmbeddedSymbolSizeStepper = null;
			}

			if (EmbeddedSyringeNameField != null) {
				EmbeddedSyringeNameField.Dispose ();
				EmbeddedSyringeNameField = null;
			}

			if (EmbeddedTemperatureDetailControl != null) {
				EmbeddedTemperatureDetailControl.Dispose ();
				EmbeddedTemperatureDetailControl = null;
			}

			if (EmbeddedTimeAxisTitleLabel != null) {
				EmbeddedTimeAxisTitleLabel.Dispose ();
				EmbeddedTimeAxisTitleLabel = null;
			}

			if (EmbeddedTextUncertaintyStyleControl != null) {
				EmbeddedTextUncertaintyStyleControl.Dispose ();
				EmbeddedTextUncertaintyStyleControl = null;
			}

			if (EmbeddedTimeUnitControl != null) {
				EmbeddedTimeUnitControl.Dispose ();
				EmbeddedTimeUnitControl = null;
			}

			if (EmbeddedUnifiedHeatAxis != null) {
				EmbeddedUnifiedHeatAxis.Dispose ();
				EmbeddedUnifiedHeatAxis = null;
			}

			if (EmbeddedUnifiedMolarRatioAxis != null) {
				EmbeddedUnifiedMolarRatioAxis.Dispose ();
				EmbeddedUnifiedMolarRatioAxis = null;
			}

			if (EmbeddedUnifiedPowerAxis != null) {
				EmbeddedUnifiedPowerAxis.Dispose ();
				EmbeddedUnifiedPowerAxis = null;
			}

			if (EmbeddedUseNameAttributes != null) {
				EmbeddedUseNameAttributes.Dispose ();
				EmbeddedUseNameAttributes = null;
			}

			if (EmbeddedWidthLabel != null) {
				EmbeddedWidthLabel.Dispose ();
				EmbeddedWidthLabel = null;
			}

			if (FinalFigureGraph != null) {
				FinalFigureGraph.Dispose ();
				FinalFigureGraph = null;
			}

			if (PublishOptionsTabControl != null) {
				PublishOptionsTabControl.Dispose ();
				PublishOptionsTabControl = null;
			}

			if (PublishOptionsTabView != null) {
				PublishOptionsTabView.Dispose ();
				PublishOptionsTabView = null;
			}

			if (PublishSummaryLabel != null) {
				PublishSummaryLabel.Dispose ();
				PublishSummaryLabel = null;
			}

			if (PublishFitWarningLabel != null) {
				PublishFitWarningLabel.Dispose ();
				PublishFitWarningLabel = null;
			}
		}
	}
}
