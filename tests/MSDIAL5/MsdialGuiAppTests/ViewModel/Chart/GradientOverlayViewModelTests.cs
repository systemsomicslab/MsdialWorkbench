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
        vm.IsVisible.Value = true;
        // Without a gradient neither the line nor its axis is drawn, even when it is switched on.
        Assert.IsFalse(vm.IsShown.Value);
    }

    [TestMethod]
    public void TheLineAndItsAxisAreShownOnlyWithAGradientThatIsNotHidden() {
        using var vm = new GradientOverlayViewModel(null);

        vm.Points.Value = new[] { new CompMs.MsdialCore.Acquisition.GradientPoint(0, 10), new CompMs.MsdialCore.Acquisition.GradientPoint(10, 90) };
        Assert.IsTrue(vm.HasGradient.Value);
        Assert.IsFalse(vm.IsChecked.Value, "The gradient is off until it is checked.");
        Assert.IsFalse(vm.IsShown.Value);

        vm.IsVisible.Value = true;
        Assert.IsTrue(vm.IsShown.Value);
        vm.IsVisible.Value = false;
        Assert.IsFalse(vm.IsShown.Value);
        Assert.IsTrue(vm.HasGradient.Value, "The check box stays so the gradient can be shown again.");
    }

    [TestMethod]
    public void LikeTicTheCheckBoxTakesEffectOnApply() {
        using var vm = new GradientOverlayViewModel(null);
        vm.Points.Value = new[] { new CompMs.MsdialCore.Acquisition.GradientPoint(0, 10), new CompMs.MsdialCore.Acquisition.GradientPoint(10, 90) };

        vm.IsChecked.Value = true;
        Assert.IsFalse(vm.IsShown.Value, "Checking alone does not show the gradient.");
        vm.Apply();
        Assert.IsTrue(vm.IsShown.Value);

        vm.IsChecked.Value = false;
        Assert.IsTrue(vm.IsShown.Value);
        vm.Apply();
        Assert.IsFalse(vm.IsShown.Value);
    }

    [TestMethod]
    public void TheAxisTicksAreSolidAndTheLineIsDashed() {
        using var vm = new GradientOverlayViewModel(null);

        Assert.AreEqual(System.Windows.Media.DashStyles.Solid, vm.AxisPen.DashStyle);
        Assert.AreNotEqual(System.Windows.Media.DashStyles.Solid, vm.LinePen.DashStyle);
        Assert.AreSame(vm.LinePen.Brush, vm.Brush);
    }

    [TestMethod]
    public void TheScaleRunsFrom0To100Percent() {
        using var vm = new GradientOverlayViewModel(null);

        Assert.AreEqual(0d, vm.VerticalAxis.Range.Minimum.Value, 1e-9);
        Assert.IsTrue(vm.VerticalAxis.Range.Maximum.Value >= 100);
        Assert.IsNotNull(vm.LinePen);
    }
}
