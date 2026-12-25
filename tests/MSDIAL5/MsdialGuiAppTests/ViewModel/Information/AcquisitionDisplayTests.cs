using CompMs.MsdialCore.Acquisition;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.App.Msdial.ViewModel.Information.Tests;

[TestClass]
public class AcquisitionDisplayTests
{
    // MS1 0.2 s and three MS/MS of 0.1 s; the full cycle takes 0.8 s, so 0.3 s go to precursor selection and switching.
    private static MsAcquisitionCycle Cycle() {
        var events = new[]
        {
            new MsAcquisitionEvent(1, 1, "MS", 50, 950, false, null, 0.2, 300),
            new MsAcquisitionEvent(2, 2, "MS/MS", 50, 950, false, "20", 0.1, 200),
            new MsAcquisitionEvent(3, 2, "MS/MS", 50, 950, false, "20", 0.1, 200),
            new MsAcquisitionEvent(4, 2, "MS/MS", 50, 950, false, "20", 0.1, 200, isTimeEstimated: true),
        };
        return new MsAcquisitionCycle(events, 0.8, 0.8, 0.2, 3, 2, 300, 600);
    }

    [TestMethod]
    public void CycleBlocks_AreAsWideAsTheTimeEachPartTakes() {
        var blocks = AcquisitionDisplay.CycleBlocks(Cycle());

        Assert.AreEqual(5, blocks.Count);
        Assert.AreEqual(AcquisitionDisplay.CycleWidth * 0.25, blocks[1].X, 1e-6);
        Assert.AreEqual(AcquisitionDisplay.CycleWidth * 0.125, blocks[2].X - blocks[1].X, 1e-6);
        Assert.AreSame(AcquisitionDisplay.GapBrush, blocks[4].Fill);
        Assert.AreEqual("MS1", blocks[0].Label);
        Assert.AreEqual("2", blocks[1].Label);
    }

    [TestMethod]
    public void DescribeCycle_SumsTheScansAndTheTimeBetweenThem() {
        Assert.AreEqual("MS1 200 ms + 3 × MS/MS 100 ms + 300 ms between scans ≈ 800 ms", AcquisitionDisplay.DescribeCycle(Cycle()));
    }

    [TestMethod]
    public void EventRows_MarkAnEstimatedTime() {
        var rows = AcquisitionDisplay.EventRows(Cycle());

        Assert.AreEqual("m/z 50–950", rows[0].Range);
        Assert.AreEqual("–", rows[0].CollisionEnergy);
        Assert.AreEqual("20 eV", rows[1].CollisionEnergy);
        Assert.AreEqual("100 ms", rows[1].TimePerScan);
        Assert.AreEqual("100 ms *", rows[3].TimePerScan);
    }

    [TestMethod]
    public void RangeBars_JoinConsecutiveEventsWithTheSameRange() {
        var bars = AcquisitionDisplay.RangeBars(Cycle(), out var start, out var end);

        CollectionAssert.AreEqual(new[] { "MS1 · event 1", "MS/MS · events 2–4" }, bars.Select(b => b.Label).ToArray());
        Assert.AreEqual(0d, start);
        Assert.AreEqual(1000d, end);
        Assert.AreEqual(AcquisitionDisplay.RangeWidth * 0.05, bars[0].X, 1e-6);
    }

    [TestMethod]
    public void Ticks_UseRoundSteps() {
        var ticks = AcquisitionDisplay.Ticks(0, 27, 360);

        CollectionAssert.AreEqual(new[] { "0", "5", "10", "15", "20", "25" }, ticks.Select(t => t.Label).ToArray());
        Assert.AreEqual(360 * 5 / 27d, ticks[1].X, 1e-6);
    }

    [TestMethod]
    public void BuildHighlights_AddWhatTheRawDataShowAfterTheMethodFiles() {
        var conditions = new AcquisitionConditions("test", @"D:\m\Lipid.m", new ConditionSection[0], highlights: new[] { new ConditionItem("Method file", "Lipid.m", detail: @"D:\m\Lipid.m") });
        var summary = new ConditionSection("Summary", new[] { new ConditionItem("Model", "ZenoTOF 7600+ System") });
        var rawData = new RawDataConditions(summary, null, Cycle(), "DDA", "Positive", new string[0]);

        var tiles = AcquisitionConditionsViewModel.BuildHighlights(conditions, rawData).ToDictionary(t => t.Label, t => t.Value);

        Assert.AreEqual("Lipid.m", tiles["Method file"]);
        Assert.AreEqual("ZenoTOF 7600+ System", tiles["Instrument"]);
        Assert.AreEqual("DDA, up to 3 MS/MS per cycle", tiles["Acquisition"]);
        Assert.AreEqual("800 ms", tiles["Cycle time"]);
        Assert.AreEqual("m/z 50–950", tiles["MS1 range"]);
        Assert.AreEqual("20 eV", tiles["Collision energy"]);
    }
}
