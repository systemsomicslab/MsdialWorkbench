using CompMs.App.Msdial.Model.DataObj;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Windows.Data;

namespace CompMs.App.Msdial.Model.Search.Tests;

/// <summary>
/// The navigator's peak height slider runs from 0 to 1, the scale of the spots' relative amplitude. Showing spots must
/// leave the amplitude filter over that whole range, whatever the spots' lowest amplitude, so the slider's thumbs stay at
/// its ends. The value filters (m/z, retention time) still take the range of the spots shown.
/// </summary>
[TestClass]
public class AmplitudeFilterRangeTests
{
    private sealed class Evaluator : IMatchResultEvaluator<AlignmentSpotPropertyModel>
    {
        public List<AlignmentSpotPropertyModel> FilterByThreshold(IEnumerable<AlignmentSpotPropertyModel> results) => results.ToList();
        public bool IsAnnotationSuggested(AlignmentSpotPropertyModel result) => false;
        public bool IsReferenceMatched(AlignmentSpotPropertyModel result) => false;
        public List<AlignmentSpotPropertyModel> SelectReferenceMatchResults(IEnumerable<AlignmentSpotPropertyModel> results) => results.ToList();
        public AlignmentSpotPropertyModel SelectTopHit(IEnumerable<AlignmentSpotPropertyModel> results) => results.First();
    }

    // The lowest amplitude, 0.24, is that of the GC-MS demo alignment whose slider moved in when it was shown.
    private static (PeakSpotFiltering<AlignmentSpotPropertyModel>, ListCollectionView) ShowSpots() {
        var spots = new ObservableCollection<AlignmentSpotPropertyModel>(new[] { .24f, .6f, 1f }.Select((amplitude, i) =>
            new AlignmentSpotPropertyModel(new AlignmentSpotProperty
            {
                AlignmentID = i,
                MasterAlignmentID = i,
                MassCenter = 100d + i,
                TimesCenter = new CompMs.Common.Components.ChromXs(1d + i),
                RelativeAmplitudeValue = amplitude,
            })));
        var filtering = new PeakSpotFiltering<AlignmentSpotPropertyModel>(FilterEnableStatus.All);
        var view = new ListCollectionView(spots);
        filtering.AttachFilter(view, new PeakFilterModel(DisplayFilter.All), new Evaluator(), FilterEnableStatus.All);
        // Past the 50 ms throttle after which the value filters take the range of the spots.
        Thread.Sleep(500);
        return (filtering, view);
    }

    [TestMethod]
    public void ShowingSpotsLeavesTheAmplitudeFilterOverTheWholeSlider() {
        var (filtering, view) = ShowSpots();

        var amplitude = filtering.AmplitudeFilterModel;
        Assert.AreEqual(0d, amplitude.Minimum);
        Assert.AreEqual(1d, amplitude.Maximum);
        Assert.AreEqual(0d, amplitude.Lower);
        Assert.AreEqual(1d, amplitude.Upper);
        Assert.IsFalse(amplitude.IsEnabled);
        Assert.AreEqual(3, view.Cast<object>().Count());
    }

    [TestMethod]
    public void ResettingTheFiltersReturnsTheAmplitudeFilterToTheWholeSlider() {
        var (filtering, _) = ShowSpots();
        var amplitude = filtering.AmplitudeFilterModel;
        amplitude.Lower = .5d;

        amplitude.Reset();

        Assert.AreEqual(0d, amplitude.Lower);
        Assert.AreEqual(1d, amplitude.Upper);
    }

    [TestMethod]
    public void TheMzFilterStillTakesTheRangeOfTheSpots() {
        var (filtering, _) = ShowSpots();

        var mz = filtering.ValueFilterManagers.Select(manager => manager.Filter).Single(filter => filter.Label == "m/z range");
        Assert.AreEqual(100d, mz.Minimum);
        Assert.AreEqual(102d, mz.Maximum);
    }

    [TestMethod]
    public void TheAmplitudeFilterStillHidesSpotsBelowItsLowerValue() {
        var (filtering, view) = ShowSpots();

        filtering.AmplitudeFilterModel.Lower = .5d;
        view.Refresh();

        CollectionAssert.AreEqual(new[] { .6f, 1f }, view.Cast<AlignmentSpotPropertyModel>().Select(spot => spot.innerModel.RelativeAmplitudeValue).ToArray());
    }
}
