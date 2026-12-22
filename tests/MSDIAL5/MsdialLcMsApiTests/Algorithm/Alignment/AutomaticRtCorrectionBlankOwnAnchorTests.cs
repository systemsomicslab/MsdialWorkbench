using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

/// <summary>
/// A Blank that carries the user anchors (internal standards spiked into it) is corrected with
/// them, as a sample is; one that does not is treated as before, by analytical order.
/// </summary>
[TestClass]
public class AutomaticRtCorrectionBlankOwnAnchorTests {
    private const double SampleHeight = 1e6d;

    private static readonly MoleculeMsReference[] Library = {
        Anchor(0, "Std 1", 200.1d, 6d),
        Anchor(1, "Std 2", 300.2d, 15d),
    };

    // S1 is the reference: the files' anchors lie at the library's RTs plus the file's shift.
    private static AnalysisFileBean[] Files(int blankOrder) => new[] {
        File(0, "B1", AnalysisFileType.Blank, blankOrder),
        File(1, "S1", AnalysisFileType.Sample, 2),
        File(2, "S2", AnalysisFileType.Sample, 3),
    };

    [TestMethod]
    [DataRow(AutomaticRtCorrectionAnchorMode.UserOnly, true)]
    [DataRow(AutomaticRtCorrectionAnchorMode.UserOnly, false)]
    [DataRow(AutomaticRtCorrectionAnchorMode.Hybrid, true)]
    public void ABlankWithTheUserAnchors_IsCorrectedWithThem_InterpolatedOrNot(AutomaticRtCorrectionAnchorMode mode, bool interpolate) {
        var blank = new (double Rt, double Height)?[] { (6.1d, 2 * SampleHeight), (15.05d, SampleHeight) };

        var result = Build(blank, mode, interpolate);

        Assert.AreEqual(1, result.Correction.ReferenceFileId, "a Blank is never the reference");
        var audit = result.Files.Single(file => file.FileId == 0);
        Assert.AreEqual(AutomaticRtCorrectionModelSource.DetectedAnchors, audit.ModelSource);
        Assert.AreEqual(2, audit.UsedAnchorCount);
        Assert.AreEqual("Corrected with its own user anchors: 2 detected, 2 used.", audit.Note);
        Assert.AreEqual(6d, result.Correction.Correct(0, 6.1d), 1e-9);
        Assert.AreEqual(15d, result.Correction.Correct(0, 15.05d), 1e-9);
        Assert.IsTrue(result.Anchors.Where(anchor => anchor.FileId == 0 && anchor.Source == AutomaticRtCorrectionAnchorSource.User)
            .All(anchor => anchor.Used && anchor.Status == "Used"));
        Assert.AreEqual(0, result.Warnings.Count);
    }

    [TestMethod]
    public void ABlankWithoutTheUserAnchors_TakesItsNeighboursMap() {
        var result = Build(new (double, double)?[] { null, null }, AutomaticRtCorrectionAnchorMode.UserOnly);

        var audit = result.Files.Single(file => file.FileId == 0);
        Assert.AreEqual(AutomaticRtCorrectionModelSource.NearestBlank, audit.ModelSource);
        Assert.AreEqual("Used nearest non-Blank model from file ID 1 (analysis batch 1). Its own user anchors were not used: 0 of 2 detected; 0 usable, and a map needs 2.", audit.Note);
        Assert.AreEqual(6.1d, result.Correction.Correct(0, 6.1d), 1e-9, "S1's map, the identity");
    }

    [TestMethod]
    public void ABlankWithOneUserAnchor_TakesItsNeighboursMap_AndTheAnchorSaysSo() {
        var result = Build(new (double, double)?[] { (6.1d, SampleHeight), null }, AutomaticRtCorrectionAnchorMode.UserOnly);

        var audit = result.Files.Single(file => file.FileId == 0);
        Assert.AreEqual(AutomaticRtCorrectionModelSource.NearestBlank, audit.ModelSource);
        StringAssert.Contains(audit.Note, "1 of 2 detected; 1 usable, and a map needs 2.");
        Assert.AreEqual("BlankInterpolateByOrder", result.Anchors.Single(anchor => anchor.FileId == 0 && anchor.AnchorName == "Std 1").Status);
        Assert.AreEqual("Missing", result.Anchors.Single(anchor => anchor.FileId == 0 && anchor.AnchorName == "Std 2").Status);
    }

    // A solvent Blank: a minimum height of 0, which an approved anchor library writes, lets the
    // noise in the window through, at whatever RT it happens to have.
    [TestMethod]
    public void NoiseOrCarryOverInABlank_CorrectsNothing() {
        var result = Build(new (double, double)?[] { (5.85d, 0.09d * SampleHeight), (15.15d, 1e3d) }, AutomaticRtCorrectionAnchorMode.UserOnly);

        var audit = result.Files.Single(file => file.FileId == 0);
        Assert.AreEqual(AutomaticRtCorrectionModelSource.NearestBlank, audit.ModelSource);
        StringAssert.Contains(audit.Note, "2 of 2 detected, 2 of them lower than a tenth of the anchor's median height in the non-Blank files");
        Assert.AreEqual(5.85d, result.Correction.Correct(0, 5.85d), 1e-9);
        var anchors = result.Anchors.Where(anchor => anchor.FileId == 0).ToList();
        Assert.IsTrue(anchors.All(anchor => anchor.Status == "BlankAnchorTooLow" && !anchor.Used));
        Assert.IsTrue(anchors.All(anchor => anchor.OriginalRt is not null), "what was detected is still recorded");
    }

    [TestMethod]
    public void WithoutInterpolation_ABlankWithoutTheUserAnchorsKeepsItsOriginalRt() {
        var result = Build(new (double, double)?[] { (6.1d, SampleHeight), null }, AutomaticRtCorrectionAnchorMode.UserOnly, interpolate: false);

        var audit = result.Files.Single(file => file.FileId == 0);
        Assert.AreEqual(AutomaticRtCorrectionModelSource.Uncorrected, audit.ModelSource);
        Assert.IsFalse(result.Correction.Models.ContainsKey(0));
        Assert.AreEqual("BlankNotCorrected", result.Anchors.Single(anchor => anchor.FileId == 0 && anchor.AnchorName == "Std 1").Status);
    }

    // An order of 0 places the Blank between no two injections, so it takes nobody's map.
    [TestMethod]
    [DataRow(AutomaticRtCorrectionAnchorMode.UserOnly)]
    [DataRow(AutomaticRtCorrectionAnchorMode.Automatic)]
    public void ABlankThatCannotBePlaced_KeepsItsOriginalRt_AndItsAnchorsSaySo(AutomaticRtCorrectionAnchorMode mode) {
        var result = Build(new (double, double)?[] { (6.1d, SampleHeight), null }, mode, blankOrder: 0);

        var audit = result.Files.Single(file => file.FileId == 0);
        Assert.AreEqual(AutomaticRtCorrectionModelSource.Uncorrected, audit.ModelSource);
        Assert.IsFalse(result.Correction.Models.ContainsKey(0));
        StringAssert.Contains(result.Warnings.Single(), "Blank B1 (file ID 0) is not interpolated");
        var detected = result.Anchors.Where(anchor => anchor.FileId == 0 && anchor.OriginalRt is not null).ToList();
        Assert.AreNotEqual(0, detected.Count);
        Assert.IsTrue(detected.All(anchor => anchor.Status == "BlankNotCorrected" && !anchor.Used));
    }

    [TestMethod]
    public void ABlankThatCannotBePlaced_IsStillCorrectedWithItsOwnAnchors() {
        var result = Build(new (double, double)?[] { (6.1d, SampleHeight), (15.05d, SampleHeight) }, AutomaticRtCorrectionAnchorMode.UserOnly, blankOrder: 0);

        Assert.AreEqual(AutomaticRtCorrectionModelSource.DetectedAnchors, result.Files.Single(file => file.FileId == 0).ModelSource);
        Assert.AreEqual(6d, result.Correction.Correct(0, 6.1d), 1e-9);
        Assert.AreEqual(0, result.Warnings.Count);
    }

    [TestMethod]
    public void AutomaticAnchorsInABlank_AreNotUsed() {
        var blank = new (double Rt, double Height)?[] { (6.1d, SampleHeight), (15.05d, SampleHeight) };

        var result = Build(blank, AutomaticRtCorrectionAnchorMode.Hybrid);

        var automatic = result.Anchors.Where(anchor => anchor.FileId == 0 && anchor.Source == AutomaticRtCorrectionAnchorSource.Automatic).ToList();
        Assert.AreEqual(2, automatic.Count);
        Assert.IsTrue(automatic.All(anchor => anchor.Status == "BlankAutomaticNotUsed" && !anchor.Used));
        Assert.AreEqual(15d + (20.3d - 15.05d), result.Correction.Correct(0, 20.3d), 1e-9, "the last user anchor's offset is held, whatever the automatic anchor at 20.3 says");
    }

    [TestMethod]
    public void AutomaticMode_LeavesABlankToItsNeighbours() {
        var result = Build(new (double, double)?[] { null, null }, AutomaticRtCorrectionAnchorMode.Automatic);

        var audit = result.Files.Single(file => file.FileId == 0);
        Assert.AreEqual(AutomaticRtCorrectionModelSource.NearestBlank, audit.ModelSource);
        Assert.AreEqual("Used nearest non-Blank model from file ID 1 (analysis batch 1).", audit.Note);
        Assert.IsTrue(result.Anchors.Where(anchor => anchor.FileId == 0 && anchor.OriginalRt is not null).All(anchor => anchor.Status == "BlankInterpolateByOrder"));
    }

    [TestMethod]
    public void TheRunSaysWhichBlanksWereCorrectedWithTheirOwnAnchors() {
        var corrected = new CollectingAutomaticRtCorrectionReporter();
        AutomaticAlignmentRtCorrectionWorkflow.Report(Build(new (double, double)?[] { (6.1d, SampleHeight), (15.05d, SampleHeight) }, AutomaticRtCorrectionAnchorMode.UserOnly), corrected);
        var tooLow = new CollectingAutomaticRtCorrectionReporter();
        AutomaticAlignmentRtCorrectionWorkflow.Report(Build(new (double, double)?[] { (6.1d, 1d), (15.05d, 1d) }, AutomaticRtCorrectionAnchorMode.UserOnly), tooLow);

        Assert.IsTrue(corrected.Lines.Any(line => line.Line == "Blank files corrected with their own user anchors: 1 of 1."));
        Assert.IsTrue(tooLow.Lines.Any(line => line.Line == "Blank files corrected with their own user anchors: 0 of 1."));
        Assert.IsTrue(tooLow.Lines.Any(line => line.Line.StartsWith("Blank B1: Used nearest non-Blank model from file ID 1", StringComparison.Ordinal)));
    }

    private static AutomaticAlignmentRetentionTimeCorrectionResult Build((double Rt, double Height)?[] blank, AutomaticRtCorrectionAnchorMode mode, bool interpolate = true, int blankOrder = 1) {
        var parameter = new AutomaticAlignmentRetentionTimeCorrectionParameter {
            Execute = true,
            AnchorMode = mode,
            MinimumAnchorCount = 2,
            MaximumAnchorCount = 12,
            RtBinWidth = 0.5f,
            IntensityQuantile = 0f,
            MaximumPeakWidthQuantile = 1f,
            MinimumSignalToNoise = 0f,
            InterpolateBlankByAnalyticalOrder = interpolate,
        };
        return AutomaticAlignmentRetentionTimeCorrection.Build(
            Files(blankOrder),
            parameter,
            0.01d,
            file => new List<ChromatogramPeakFeature> { Peak(500d, 2d), Peak(600d, 20d + 0.3d * file.AnalysisFileId) },
            mode == AutomaticRtCorrectionAnchorMode.Automatic ? Array.Empty<MoleculeMsReference>() : Library,
            (file, anchors) => new AutomaticRtCorrectionRawFileReading(
                EveryHundredthMinute,
                anchors.Select((anchor, index) => file.AnalysisFileType == AnalysisFileType.Blank
                    ? blank[index] is { } peak ? new AutomaticRtCorrectionUserAnchorObservation(peak.Rt, anchor.PrecursorMz, peak.Height) : null
                    : new AutomaticRtCorrectionUserAnchorObservation(anchor.ChromXs.RT.Value + (file.AnalysisFileId - 1) * 0.1d, anchor.PrecursorMz, SampleHeight)).ToArray()));
    }

    private static readonly Ms1CycleProfile EveryHundredthMinute = new Ms1CycleProfile(Enumerable.Range(0, 3001).Select(scan => scan * 0.01d));

    private static ChromatogramPeakFeature Peak(double mz, double rt) {
        return new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
            ChromXsLeft = new ChromXs(rt - 0.05d, ChromXType.RT, ChromXUnit.Min),
            ChromXsTop = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
            ChromXsRight = new ChromXs(rt + 0.05d, ChromXType.RT, ChromXUnit.Min),
            PeakHeightTop = 10000d,
            Mass = mz,
        }) {
            PrecursorMz = mz,
            PeakShape = new ChromatogramPeakShape { SignalToNoise = 50f, GaussianSimilarityValue = 0.9f, IdealSlopeValue = 0.9f, SymmetryValue = 0.9f },
        };
    }

    private static MoleculeMsReference Anchor(int id, string name, double mz, double rt) {
        return new MoleculeMsReference {
            ScanID = id,
            Name = name,
            PrecursorMz = mz,
            ChromXs = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
            RetentionTimeTolerance = 0.2f,
            MassTolerance = 0.005f,
            MinimumPeakHeight = 0f,
            IsTargetMolecule = true,
        };
    }

    private static AnalysisFileBean File(int id, string name, AnalysisFileType type, int order) {
        return new AnalysisFileBean {
            AnalysisFileId = id,
            AnalysisFileName = name,
            AnalysisFileType = type,
            AnalysisBatch = 1,
            AnalysisFileAnalyticalOrder = order,
        };
    }
}
