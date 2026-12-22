using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

/// <summary>
/// The shifts measured at the clear peaks of two files, and what they say about a correction that
/// was drawn through a few anchors only.
/// </summary>
[TestClass]
public class AutomaticRtCorrectionPeakShiftsTests {
    // One MS1 scan every 0.01 min.
    private static readonly Ms1CycleProfile Cycles = new Ms1CycleProfile(Enumerable.Range(0, 2001).Select(scan => scan * 0.01d));

    [TestMethod]
    public void AClearPeakGivesTheShiftToItsPeakInTheReference() {
        var shift = Shifts(new[] { Peak(500d, 5d) }, new[] { Peak(500.004d, 5.12d) }).Single();

        Assert.AreEqual(3, shift.FileId);
        Assert.AreEqual(5d, shift.OriginalRt);
        Assert.AreEqual(0.12d, shift.Shift, 1e-9);
        Assert.AreEqual(0.01d, shift.Ms1CycleTime, 1e-9);
    }

    [TestMethod]
    [DataRow("another m/z")]
    [DataRow("beyond the RT tolerance")]
    [DataRow("an isotope peak")]
    [DataRow("cut off at an edge")]
    [DataRow("a second peak of the m/z near it")]
    [DataRow("a lower peak nearer to its partner")]
    [DataRow("among the lowest peaks of the file")]
    public void APeakThatCouldBeMistakenGivesNone(string why) {
        var reference = new List<ChromatogramPeakFeature> { Peak(500d, 5.12d) };
        var file = why switch {
            "another m/z" => new[] { Peak(500.02d, 5d) },
            "beyond the RT tolerance" => new[] { Peak(500d, 4.6d) },
            "an isotope peak" => new[] { Peak(500d, 5d, isotope: 1) },
            "cut off at an edge" => new[] { Peak(500d, 5d, edge: 4000d) },
            "a second peak of the m/z near it" => new[] { Peak(500d, 5d), Peak(500.002d, 4.8d, height: 5000d) },
            "a lower peak nearer to its partner" => new[] { Peak(500d, 5d), Peak(500.002d, 5.1d, height: 2000d) },
            _ => new[] { Peak(500d, 5d, height: 900d), Peak(600d, 7d), Peak(610d, 8d), Peak(620d, 9d), Peak(630d, 10d) },
        };

        Assert.AreEqual(0, Shifts(file, reference).Count);
    }

    [TestMethod]
    public void IonsThatCoEluteInBothFilesAreOneCompound() {
        var file = new[] { Peak(500d, 5d), Peak(522d, 5.01d), Peak(700d, 5d), Peak(800d, 5.3d) };
        // 700 co-elutes with the first two in the file only.
        var reference = new[] { Peak(500d, 5.1d), Peak(522d, 5.11d), Peak(700d, 5.05d), Peak(800d, 5.4d) };

        var shifts = Shifts(file, reference);

        CollectionAssert.AreEqual(new[] { 0.05d, 0.1d, 0.1d }, shifts.Select(shift => Math.Round(shift.Shift, 6)).OrderBy(shift => shift).ToArray());
    }

    // The map rises from 0 at 2 min to 0.1 at 6 and falls back to 0 at 11; the peaks follow it to 6
    // min and lie where they were measured after that.
    [TestMethod]
    public void AStretchTheCorrectionMovesAwayIsFound() {
        var misfit = Check(rt => rt <= 6d ? Applied(rt) : 0d).Misfits.Single();

        Assert.AreEqual(3, misfit.FileId);
        // The first peak after 6 min lies between the two halves of its neighbours and is left out.
        Assert.AreEqual(6.3d, misfit.Start, 1e-9);
        // The last nine peaks with a median more than two fifths of the tolerance off end here.
        Assert.AreEqual(9.7d, misfit.End, 1e-9);
        Assert.AreEqual(-0.06d, misfit.Off, 1e-9);
        Assert.AreEqual(0d, misfit.Uncorrected, 1e-9);
    }

    // Before the first anchor the map keeps its shift, and after the last one that anchor's. The
    // peak next to where the measured shift changes is left out here too.
    [TestMethod]
    [DataRow(5.1d, 7.9d, 2.1d, 4.7d)]
    [DataRow(2.1d, 6.1d, 6.5d, 10.9d)]
    public void AStretchBeyondTheOutermostAnchorIsFoundToo(double firstAnchor, double lastAnchor, double start, double end) {
        var model = new PiecewiseLinearAlignmentRetentionTimeCorrectionModel(new[] {
            new AlignmentRetentionTimeCorrectionControlPoint(1, 200d, firstAnchor, firstAnchor + 0.1d, 1d),
            new AlignmentRetentionTimeCorrectionControlPoint(2, 300d, lastAnchor, lastAnchor + 0.1d, 1d),
        });

        var misfit = Check(rt => rt < firstAnchor - 0.01d || rt > lastAnchor + 0.01d ? 0d : 0.1d, model: model).Misfits.First();

        Assert.AreEqual(start, misfit.Start, 1e-9);
        Assert.AreEqual(end, misfit.End, 1e-9);
        Assert.AreEqual(-0.1d, misfit.Off, 1e-9);
    }

    [TestMethod]
    [DataRow("the peaks follow the correction")]
    [DataRow("a few peaks only")]
    [DataRow("peaks without a common shift")]
    [DataRow("less than without the correction")]
    [DataRow("less than two fifths of the alignment tolerance")]
    [DataRow("hardly more than without the correction")]
    [DataRow("less than rounding to whole scans")]
    [DataRow("unknown MS1 cycle")]
    [DataRow("a file that was not corrected")]
    public void AnythingElseIsNot(string why) {
        var check = why switch {
            "the peaks follow the correction" => Check(Applied),
            "a few peaks only" => Check(rt => rt is > 6d and < 6.9d ? 0d : Applied(rt)),
            "peaks without a common shift" => Check(rt => (int)Math.Round(rt * 5d) % 2 == 0 ? 0.15d : -0.15d),
            "less than without the correction" => Check(rt => 0.6d * Applied(rt)),
            // At most 0.094 min off, 0.078 in the median of the nine farthest.
            "less than two fifths of the alignment tolerance" => Check(rt => rt <= 6d ? Applied(rt) : 0d, alignmentRtTolerance: 0.2d),
            // Off by 0.06 min before; the map moves the nine it moves most another 0.0195 min away.
            "hardly more than without the correction" => Check(rt => rt <= 6d ? 0.25d * Applied(rt) : -0.06d, scale: 0.25d),
            "less than rounding to whole scans" => Check(rt => rt <= 6d ? Applied(rt) : 0d, cycle: 0.05d),
            "unknown MS1 cycle" => Check(rt => rt <= 6d ? Applied(rt) : 0d, cycle: 0d),
            _ => Check(rt => rt <= 6d ? Applied(rt) : 0d, correctedFile: 4),
        };

        Assert.AreEqual(0, check.Misfits.Count);
    }

    // Another compound of the same m/z, wherever it lies, is not evidence of the file's shift.
    [TestMethod]
    public void SinglePeaksFarFromTheirNeighboursAreLeftOut() {
        var check = Check(rt => Math.Abs(rt - 7.5d) < 0.01d || Math.Abs(rt - 8.1d) < 0.01d ? 0.4d : rt <= 6d ? Applied(rt) : 0d);

        Assert.AreEqual(0, check.ShiftsOf(3).Count(shift => shift.Shift > 0.3d));
        Assert.AreEqual(1, check.Misfits.Count);
    }

    [TestMethod]
    [DataRow(8d, 0d, true)]
    [DataRow(8d, 0.02d, true)]
    [DataRow(8d, 0.04d, true)]
    [DataRow(8d, 0.05d, false)]
    // Fewer than five peaks within 0.5 min: those within 1 min may confirm, but not contradict.
    [DataRow(11.05d, 0d, true)]
    [DataRow(11.05d, 0.05d, null)]
    [DataRow(16d, 0d, null)]
    public void AShiftIsHeldAgainstThePeaksNearIt(double rt, double shift, bool? agrees) {
        Assert.AreEqual(agrees, Check(_ => 0d).Agrees(3, rt, shift));
    }

    // One peak every 0.2 min from 2.1 to 10.9 min.
    private static AutomaticRtCorrectionFitCheck Check(Func<double, double> measured, double alignmentRtTolerance = 0.1d, double cycle = 0.01d, int correctedFile = 3, double scale = 1d, IAlignmentRetentionTimeCorrectionModel? model = null) {
        model ??= new PiecewiseLinearAlignmentRetentionTimeCorrectionModel(new[] {
            new AlignmentRetentionTimeCorrectionControlPoint(1, 200d, 2d, 2d, 1d),
            new AlignmentRetentionTimeCorrectionControlPoint(2, 300d, 6d, 6d + 0.1d * scale, 1d),
            new AlignmentRetentionTimeCorrectionControlPoint(3, 400d, 11d, 11d, 1d),
        });
        return new AutomaticRtCorrectionFitCheck(
            Enumerable.Range(0, 45).Select(index => 2.1d + 0.2d * index).Select(rt => new AutomaticRtCorrectionPeakShift(3, rt, measured(rt), cycle)),
            new AlignmentRetentionTimeCorrectionCollection(1, new Dictionary<int, IAlignmentRetentionTimeCorrectionModel> { [correctedFile] = model }),
            alignmentRtTolerance);
    }

    private static double Applied(double rt) => rt <= 6d ? 0.1d * (rt - 2d) / 4d : 0.1d * (11d - rt) / 5d;

    private static List<AutomaticRtCorrectionPeakShift> Shifts(IReadOnlyList<ChromatogramPeakFeature> file, IReadOnlyList<ChromatogramPeakFeature> reference) {
        return new AutomaticRtCorrectionClearPeaks(file, 0.01d, 0.5d).ShiftsFrom(new AutomaticRtCorrectionClearPeaks(reference, 0.01d, 0.5d), 3, Cycles, Cycles);
    }

    private static ChromatogramPeakFeature Peak(double mz, double rt, double height = 10000d, double edge = 0d, int isotope = 0) {
        return new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
            ChromXsLeft = new ChromXs(rt - 0.05d, ChromXType.RT, ChromXUnit.Min),
            ChromXsTop = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
            ChromXsRight = new ChromXs(rt + 0.05d, ChromXType.RT, ChromXUnit.Min),
            PeakHeightTop = height,
            PeakHeightRight = edge,
            Mass = mz,
        }) {
            PrecursorMz = mz,
            PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = isotope },
        };
    }
}
