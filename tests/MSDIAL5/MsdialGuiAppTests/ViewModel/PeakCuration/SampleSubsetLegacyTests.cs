using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.View.PeakCuration;
using CompMs.Common.Components;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Windows.Media;

namespace CompMs.App.Msdial.ViewModel.PeakCuration.Tests;

/// <summary>
/// The samples ticked in the Aligned chromatogram modification window are the files', not the spot's:
/// picking another spot keeps them, and they can be ticked many at once by class, type or batch.
/// </summary>
[TestClass]
public class SampleSubsetLegacyTests
{
    private static AnalysisFileBean File(int id, string class_, AnalysisFileType type = AnalysisFileType.Sample, int batch = 1, bool included = true) {
        return new AnalysisFileBean
        {
            AnalysisFileId = id,
            AnalysisFileName = $"F{id}",
            AnalysisFileClass = class_,
            AnalysisFileType = type,
            AnalysisBatch = batch,
            AnalysisFileIncluded = included,
        };
    }

    private static List<AnalysisFileBean> Files() => new()
    {
        File(0, "Control", AnalysisFileType.Sample, 1),
        File(1, "Treated", AnalysisFileType.Sample, 1),
        File(2, "Pool", AnalysisFileType.QC, 1),
        File(3, "Control", AnalysisFileType.Sample, 2),
        File(4, "Treated", AnalysisFileType.Sample, 2),
        File(5, "Blank", AnalysisFileType.Blank, 2),
    };

    private static bool[] Ticks(SampleSubsetLegacy subset) => subset.Files.Select(subset.IsIncluded).ToArray();

    private static SampleGroup Group(SampleSubsetLegacy subset, string label) => subset.Groups(Array.Empty<string>()).Single(g => g.Label == label);

    [TestMethod]
    public void EverySampleStartsTicked() {
        var subset = new SampleSubsetLegacy(Files());
        CollectionAssert.AreEqual(Enumerable.Repeat(true, 6).ToArray(), Ticks(subset));
    }

    [TestMethod]
    public void GroupsOfferAllSamplesThenClassesInTheSettingsOrderThenTypesThenBatches() {
        var subset = new SampleSubsetLegacy(Files());

        var labels = subset.Groups(new[] { "Treated", "Unused", "Control", "Pool" }).Select(g => g.Label).ToArray();

        CollectionAssert.AreEqual(new[] {
            "All samples",
            "Class: Treated", "Class: Control", "Class: Pool", "Class: Blank",
            "Type: Sample", "Type: QC", "Type: Blank",
            "Batch: 1", "Batch: 2",
        }, labels);
    }

    [TestMethod]
    public void AKindWhereEveryFileSharesOneValueIsNotOffered() {
        var subset = new SampleSubsetLegacy(new[] { File(0, "A"), File(1, "B"), File(2, "C", AnalysisFileType.QC, included: false) });

        var labels = subset.Groups(Array.Empty<string>()).Select(g => g.Label).ToArray();

        CollectionAssert.AreEqual(new[] { "All samples", "Class: A", "Class: B" }, labels, "the file left out of the analysis does not add the QC type or class C");
    }

    [TestMethod]
    public void IncludeAndExcludeChangeOnlyTheGroup() {
        var subset = new SampleSubsetLegacy(Files());

        subset.Set(Group(subset, "Batch: 2"), false);
        CollectionAssert.AreEqual(new[] { true, true, true, false, false, false }, Ticks(subset));

        subset.Set(Group(subset, "Class: Treated"), true);
        CollectionAssert.AreEqual(new[] { true, true, true, false, true, false }, Ticks(subset));
    }

    [TestMethod]
    public void OnlyTicksTheGroupAndUnticksTheRest() {
        var subset = new SampleSubsetLegacy(Files());

        subset.Only(Group(subset, "Type: Sample"));
        CollectionAssert.AreEqual(new[] { true, true, false, true, true, false }, Ticks(subset));

        subset.Set(Group(subset, "All samples"), false);
        CollectionAssert.AreEqual(Enumerable.Repeat(false, 6).ToArray(), Ticks(subset), "clear");
        subset.Set(Group(subset, "All samples"), true);
        CollectionAssert.AreEqual(Enumerable.Repeat(true, 6).ToArray(), Ticks(subset), "select all");
    }

    [TestMethod]
    public void ABulkChangeNotifiesThePeakShownInTheTable() {
        var files = Files();
        var subset = new SampleSubsetLegacy(files);
        var property = new PeakPropertyLegacy(null!, Brushes.Blue, new List<ChromatogramPeak>(), null, subset.For(files[1]));
        var changed = new List<string?>();
        property.Inclusion.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        subset.Only(Group(subset, "Class: Control"));

        Assert.IsFalse(property.Include);
        CollectionAssert.Contains(changed, nameof(SampleInclusion.Include));
    }

    // A spot of the alignment with a peak in every file, apex at the given RT.
    private static AlignedChromatograms Spot(int spotId, double apex, IReadOnlyList<AnalysisFileBean> files) {
        var peaks = files.Select(f => {
            var peak = new AlignmentChromPeakFeature
            {
                FileID = f.AnalysisFileId,
                FileName = f.AnalysisFileName,
                MasterPeakID = spotId,
                PeakID = spotId,
                Mass = 300d,
                ChromXsTop = new ChromXs(apex),
                ChromXsLeft = new ChromXs(apex - 0.05d),
                ChromXsRight = new ChromXs(apex + 0.05d),
            };
            peak.PeakShape.EstimatedNoise = 10f;
            return peak;
        }).ToList();
        var spot = new AlignmentSpotPropertyModel(new AlignmentSpotProperty
        {
            MasterAlignmentID = spotId,
            AlignmentID = spotId,
            TimesCenter = new ChromXs(apex),
            MassCenter = 300d,
            AlignedPeakProperties = peaks,
        });
        Assert.IsTrue(SpinWait.SpinUntil(() => spot.AlignedPeakPropertiesModelProperty.Value is not null, TimeSpan.FromSeconds(10)), "the aligned peaks load");
        var chromatograms = files.Where(f => f.AnalysisFileIncluded).Select(f => {
            var points = Enumerable.Range(0, 41)
                .Select(i => apex - 0.2d + i * 0.01d)
                .Select((rt, i) => new ValuePeak(i, rt, 300d, 10000d * Math.Exp(-Math.Pow((rt - apex) / 0.03d, 2d)) + 10d))
                .ToArray();
            return new PeakChromatogram(new Chromatogram(points, ChromXType.RT, ChromXUnit.Min), null, f.AnalysisFileClass, Colors.Blue);
        }).ToList();
        return new AlignedChromatograms(spot, System.Reactive.Linq.Observable.Return(chromatograms));
    }

    private static PeakPropertyLegacy[] Shown(AlignedChromatogramModificationModelLegacy model, AlignedChromatograms spot) {
        Assert.IsTrue(SpinWait.SpinUntil(() => model.ObservablePeakProperties.Value?.Properties.FirstOrDefault()?.Model.ChromXsTop.Value == spot.Spot.TimesCenter, TimeSpan.FromSeconds(10)), "the spot's peaks are shown");
        return model.ObservablePeakProperties.Value!.Properties;
    }

    [TestMethod]
    public void PickingAnotherSpotKeepsTheTicks() {
        var files = Files();
        files.Add(File(6, "Control", included: false));
        var spots = new BehaviorSubject<AlignedChromatograms?>(null);
        using var filesModel = new FilePropertiesModel(new ProjectBaseParameter());
        using var model = new AlignedChromatogramModificationModelLegacy(spots, files, new MsdialLcmsParameter(), filesModel);

        var a = Spot(1, 5.0d, files);
        spots.OnNext(a);
        var shownA = Shown(model, a);
        Assert.AreEqual(6, shownA.Length, "the file left out of the analysis is not shown");
        shownA[1].Include = false;
        shownA[4].Include = false;

        var b = Spot(2, 7.0d, files);
        spots.OnNext(b);
        var shownB = Shown(model, b);
        CollectionAssert.AreEqual(new[] { true, false, true, true, false, true }, shownB.Select(p => p.Include).ToArray());

        // Back on the first spot, and a bulk change made there shows on the other spot's peaks.
        model.Subset.Only(model.GetSampleGroups().Single(g => g.Label == "Type: QC"));
        spots.OnNext(a);
        CollectionAssert.AreEqual(new[] { false, false, true, false, false, false }, Shown(model, a).Select(p => p.Include).ToArray());
    }
}
