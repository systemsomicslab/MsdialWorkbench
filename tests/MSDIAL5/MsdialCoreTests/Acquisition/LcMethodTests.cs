using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.MsdialCore.Acquisition.Tests;

[TestClass]
public class LcMethodTests
{
    // As LabSolutions records it: B set at some times, the flow once at the start.
    private static readonly GradientStep[] Steps =
    {
        new GradientStep(0, flowMlPerMin: 0.3, percentB: 10),
        new GradientStep(1, percentB: 10),
        new GradientStep(11, percentB: 90),
        new GradientStep(12, flowMlPerMin: 0.4),
        new GradientStep(15, percentB: 10),
    };

    [TestMethod]
    public void PercentBChangesLinearlyBetweenTheRowsThatSetIt() {
        var gradient = new LcGradient(Steps);

        Assert.AreEqual(10d, gradient.PercentBAt(0));
        Assert.AreEqual(10d, gradient.PercentBAt(-1));
        Assert.AreEqual(50d, gradient.PercentBAt(6)!.Value, 1e-9);
        Assert.AreEqual(90d - 80d / 4, gradient.PercentBAt(12)!.Value, 1e-9);
        Assert.AreEqual(10d, gradient.PercentBAt(20));
        Assert.AreEqual(15d, gradient.EndTimeMinutes);
        CollectionAssert.AreEqual(new[] { 0d, 1, 11, 15 }, gradient.PercentB.Select(p => p.TimeMinutes).ToArray());
    }

    [TestMethod]
    public void InABinaryGradientAIsTheRest() {
        var gradient = new LcGradient(Steps);

        Assert.AreEqual(50d, gradient.PercentAAt(6)!.Value, 1e-9);
        Assert.IsNull(gradient.PercentCAt(6));
    }

    [TestMethod]
    public void TheFlowHoldsToTheEndOfTheTable() {
        var gradient = new LcGradient(Steps);

        Assert.AreEqual(0.35, gradient.FlowAt(6)!.Value, 1e-9);
        Assert.AreEqual(0.4, gradient.FlowAt(14)!.Value, 1e-9);
        Assert.AreEqual(15d, gradient.Flow.Last().TimeMinutes);
    }

    [TestMethod]
    public void FromTakesTheValuesOfTheHighlights() {
        var lc = new AcquisitionConditions("test", "M.lcm", new ConditionSection[0], Steps, highlights: new[]
        {
            new ConditionItem("Method file", "M.lcm", detail: @"D:\methods\M.lcm"),
            new ConditionItem("Run time", "15", "min"),
            new ConditionItem("Flow", "300", "µL/min"),
            new ConditionItem("Column oven", "45", "°C"),
            new ConditionItem("Injection volume", "2", "µL"),
            new ConditionItem("Solvent B", "Acetonitrile"),
        });

        var method = LcMethod.From(lc)!;

        Assert.AreEqual(0.3, method.FlowMlPerMin!.Value, 1e-9);
        Assert.AreEqual(45d, method.ColumnTemperatureCelsius);
        Assert.AreEqual(15d, method.RunTimeMinutes);
        Assert.AreEqual(2d, method.InjectionVolumeMicroliters);
        Assert.AreEqual("Acetonitrile", method.SolventB);
        Assert.IsNull(method.SolventA);
        Assert.AreEqual(@"D:\methods\M.lcm", method.MethodFile);
        Assert.AreEqual(5, method.Gradient.Steps.Count);
    }

    [TestMethod]
    public void FromGivesNothingForEmptyConditions() {
        Assert.IsNull(LcMethod.From(AcquisitionConditions.None));
        Assert.IsNull(LcMethod.From(null));
    }
}
