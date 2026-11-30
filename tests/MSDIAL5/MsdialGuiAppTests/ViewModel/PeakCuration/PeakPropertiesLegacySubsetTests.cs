using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.ViewModel.PeakCuration;
using CompMs.Common.Components;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcMsApi.Algorithm.Alignment;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Media;

namespace CompMs.App.Msdial.ViewModel.PeakCuration.Tests;

/// <summary>
/// Integrating a subset of the samples in the Aligned chromatogram modification window: Update writes
/// every sample in the subset and leaves the samples left out (Include off) as they were.
/// </summary>
[TestClass]
public class PeakPropertiesLegacySubsetTests
{
    private const double Apex = 5.00d;
    private const double StoredHeight = 1234d;
    private const double StoredArea = 5678d;

    // A Gaussian with its apex at 5.00 min, a point every 0.01 min.
    private static List<ChromatogramPeak> Chromatogram() {
        return Enumerable.Range(0, 61)
            .Select(i => 4.70d + i * 0.01d)
            .Select((rt, i) => new ChromatogramPeak(i, 300d, 10000d * Math.Exp(-Math.Pow((rt - Apex) / 0.03d, 2d)) + 10d, new RetentionTime(rt)))
            .ToList();
    }

    private static (AlignmentSpotPropertyModel Spot, AlignmentChromPeakFeatureModel[] Peaks) Spot(int files) {
        var peaks = Enumerable.Range(0, files).Select(id => {
            var peak = new AlignmentChromPeakFeature
            {
                FileID = id,
                FileName = $"F{id}",
                MasterPeakID = 3,
                PeakID = 3,
                Mass = 300d,
                ChromXsTop = new ChromXs(Apex),
                ChromXsLeft = new ChromXs(Apex - 0.05d),
                ChromXsRight = new ChromXs(Apex + 0.05d),
                PeakHeightTop = StoredHeight,
                PeakAreaAboveZero = StoredArea,
                PeakAreaAboveBaseline = StoredArea,
            };
            peak.PeakShape.EstimatedNoise = 10f;
            return peak;
        }).ToList();
        var spot = new AlignmentSpotProperty
        {
            MasterAlignmentID = 0,
            TimesCenter = new ChromXs(Apex),
            MassCenter = 300d,
            AlignedPeakProperties = peaks,
        };
        var model = new AlignmentSpotPropertyModel(spot);
        Assert.IsTrue(SpinWait.SpinUntil(() => model.AlignedPeakPropertiesModelProperty.Value is not null, TimeSpan.FromSeconds(10)), "the aligned peaks load");
        return (model, model.AlignedPeakPropertiesModelProperty.Value!.ToArray());
    }

    private static PeakPropertyLegacy[] Properties(AlignmentSpotPropertyModel spot, AlignmentChromPeakFeatureModel[] peaks) {
        // As AlignedChromatogramModificationModelLegacy.LoadPeakProperty builds them, without an RT correction.
        return peaks.Select(peak => {
            var property = new PeakPropertyLegacy(peak, Brushes.Blue, Chromatogram(), null) { RtAxis = AlignedPeakRtAxisMap.NotCorrected };
            property.SetAlignOffSet(peak.ChromXsTop.Value - spot.TimesCenter);
            property.AverageRt = spot.TimesCenter;
            return property;
        }).ToArray();
    }

    private static (double Top, double Left, double Right, double Height, double Area, bool Manual) State(AlignmentChromPeakFeatureModel peak)
        => (peak.ChromXsTop.RT.Value, peak.ChromXsLeft.RT.Value, peak.ChromXsRight.RT.Value, peak.PeakHeightTop, peak.PeakAreaAboveZero, peak.IsManuallyModifiedForQuant);

    // The person drags a range on the Aligned panel; every sample is offered it, as PeakModUCLegacy does.
    private static void Integrate(PeakPropertyLegacy[] properties, double left, double right) {
        foreach (var property in properties) {
            property.ModifyPeakEdge(left, right);
        }
    }

    [TestMethod]
    public void UpdateOnAFreshSpotWritesEverySampleInTheSubset() {
        var (spot, peaks) = Spot(3);
        var excludedBefore = State(peaks[1]);
        var properties = Properties(spot, peaks);
        properties[1].Include = false;

        Integrate(properties, 4.90d, 5.10d);
        new PeakPropertiesLegacy(spot, properties).UpdatePeakInfo();

        foreach (var i in new[] { 0, 2 }) {
            Assert.IsTrue(peaks[i].IsManuallyModifiedForQuant, $"F{i} is in the subset");
            Assert.AreEqual(Chromatogram().Max(p => p.Intensity), peaks[i].PeakHeightTop, 1e-6, $"F{i} is integrated");
            Assert.AreEqual(4.90d, peaks[i].ChromXsLeft.RT.Value, 1e-6);
            Assert.AreEqual(5.10d, peaks[i].ChromXsRight.RT.Value, 1e-6);
        }
        Assert.AreEqual(excludedBefore, State(peaks[1]), "F1 is left out of the subset");
        Assert.IsTrue(spot.IsManuallyModifiedForQuant);
    }

    [TestMethod]
    public void UpdateLeavesAnExcludedSampleWithAnEarlierRangeUntouched() {
        var (spot, peaks) = Spot(3);
        var properties = Properties(spot, peaks);

        // An earlier integration of all samples left a range on every one, then F1 is left out.
        Integrate(properties, 4.80d, 5.20d);
        var excludedBefore = State(peaks[1]);
        properties[1].Include = false;
        Integrate(properties, 4.95d, 5.05d);
        new PeakPropertiesLegacy(spot, properties).UpdatePeakInfo();

        Assert.AreEqual(excludedBefore, State(peaks[1]), "the earlier range is not written onto F1");
        Assert.AreEqual(4.95d, peaks[0].ChromXsLeft.RT.Value, 1e-6);
        Assert.AreEqual(5.05d, peaks[2].ChromXsRight.RT.Value, 1e-6);
        Assert.IsTrue(peaks[0].IsManuallyModifiedForQuant);
        Assert.IsTrue(peaks[2].IsManuallyModifiedForQuant);
    }

    [TestMethod]
    public void UpdateWithEverySampleLeftOutChangesNothing() {
        var (spot, peaks) = Spot(2);
        var before = peaks.Select(State).ToArray();
        var properties = Properties(spot, peaks);
        foreach (var property in properties) {
            property.Include = false;
        }

        Integrate(properties, 4.90d, 5.10d);
        new PeakPropertiesLegacy(spot, properties).UpdatePeakInfo();

        CollectionAssert.AreEqual(before, peaks.Select(State).ToArray());
        Assert.IsFalse(spot.IsManuallyModifiedForQuant);
    }
}
