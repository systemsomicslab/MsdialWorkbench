using CompMs.App.Msdial.ViewModel.Chart;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;

namespace CompMs.App.Msdial.ViewModel.Chart.Tests;

[TestClass]
public class GradientOverlayViewModelTests
{
    [TestMethod]
    public void AFormatWithoutAnLcMethodHasNoGradient() {
        var path = Path.Combine(Path.GetTempPath(), "sample.mzML");

        using var vm = new GradientOverlayViewModel(path);

        Assert.IsFalse(vm.HasGradient.Value);
        Assert.AreEqual(0, vm.Points.Value.Count);
        Assert.IsTrue(vm.IsVisible.Value);
    }

    [TestMethod]
    public void TheScaleRunsFrom0To100Percent() {
        using var vm = new GradientOverlayViewModel(null);

        Assert.AreEqual(0d, vm.VerticalAxis.Range.Minimum.Value, 1e-9);
        Assert.IsTrue(vm.VerticalAxis.Range.Maximum.Value >= 100);
        Assert.IsNotNull(vm.LinePen);
    }
}
