using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Acquisition.Tests;

[TestClass]
public class MsAcquisitionCycleAnalyzerTests
{
    // A DDA run as Shimadzu's reader gives it: no experiment numbers, MS1 0.2 s, MS/MS 0.1 s,
    // a cycle with three MS/MS scans and then cycles without MS/MS.
    private static List<ScanRecord> DdaWithoutExperimentIds() {
        var scans = new List<ScanRecord>();
        var t = 0d;
        void Add(int level, double seconds, double ce = 0) {
            scans.Add(new ScanRecord(t / 60, level, 0, ce, level == 1 ? 120 : 80, level == 1 ? 1200 : 900));
            t += seconds;
        }
        for (var cycle = 0; cycle < 3; cycle++) {
            Add(1, 0.2);
            Add(2, 0.1, 27);
            Add(2, 0.1, 27);
            Add(2, 0.1, 27);
        }
        for (var cycle = 0; cycle < 3; cycle++) {
            Add(1, 0.2);
        }
        Add(1, 0.2);
        return scans;
    }

    [TestMethod]
    public void EventsArePlacesInTheCycleWhenScansCarryNoExperimentNumber() {
        var settings = new[]
        {
            new MsEventSetting(1, 1, "QtflMs", 75, 1250),
            new MsEventSetting(2, 2, "QtflMsMs", 75, 1250, "27"),
            new MsEventSetting(3, 2, "QtflMsMs", 75, 1250, "27"),
            new MsEventSetting(4, 2, "QtflMsMs", 75, 1250, "27"),
            new MsEventSetting(5, 2, "QtflMsMs", 75, 1250, "27"),
        };

        var cycle = MsAcquisitionCycleAnalyzer.Analyze(DdaWithoutExperimentIds(), settings)!;

        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, cycle.Events.Select(e => e.Number).ToArray());
        var ms1 = cycle.Events[0];
        Assert.AreEqual(1, ms1.MsLevel);
        Assert.AreEqual(75d, ms1.LowMz);
        Assert.AreEqual(1250d, ms1.HighMz);
        Assert.IsFalse(ms1.IsRangeObserved);
        Assert.AreEqual(7, ms1.ScanCount);
        Assert.AreEqual(0.2, ms1.SecondsPerScan!.Value, 1e-6);
        Assert.AreEqual("27", cycle.Events[1].CollisionEnergy);
        Assert.AreEqual(0.1, cycle.Events[1].SecondsPerScan!.Value, 1e-6);
        // Event 5 never ran: it is listed from the method with no scans.
        Assert.AreEqual(0, cycle.Events[4].ScanCount);
    }

    [TestMethod]
    public void TheLastMsMsEventTakesTheTimeOfTheOtherMsMsEvents() {
        var cycle = MsAcquisitionCycleAnalyzer.Analyze(DdaWithoutExperimentIds())!;

        var last = cycle.Events.Single(e => e.Number == 4);
        Assert.IsTrue(last.IsTimeEstimated);
        Assert.AreEqual(0.1, last.SecondsPerScan!.Value, 1e-6);
        Assert.IsFalse(cycle.Events.Single(e => e.Number == 2).IsTimeEstimated);
    }

    [TestMethod]
    public void CycleTimesCountFromOneMs1ScanToTheNext() {
        var cycle = MsAcquisitionCycleAnalyzer.Analyze(DdaWithoutExperimentIds())!;

        Assert.AreEqual(3, cycle.MaxMs2PerCycle);
        Assert.AreEqual(0.5, cycle.FullCycleSeconds!.Value, 1e-6);
        Assert.AreEqual(0.2, cycle.Ms1OnlyCycleSeconds!.Value, 1e-6);
        Assert.AreEqual(7, cycle.Ms1ScanCount);
        Assert.AreEqual(9, cycle.Ms2ScanCount);
        Assert.AreEqual(1.5, cycle.MeanMs2PerCycle, 1e-6);
    }

    [TestMethod]
    public void WithoutMethodRangesTheRangeSeenInTheSpectraIsUsed() {
        var cycle = MsAcquisitionCycleAnalyzer.Analyze(DdaWithoutExperimentIds())!;

        var ms2 = cycle.Events.Single(e => e.Number == 2);
        Assert.IsTrue(ms2.IsRangeObserved);
        Assert.AreEqual(80d, ms2.LowMz);
        Assert.AreEqual(900d, ms2.HighMz);
        Assert.AreEqual("27", ms2.CollisionEnergy);
    }

    [TestMethod]
    public void TheScanWindowOfTheSpectraIsTheMethodsRange() {
        // As a Thermo or mzML reader gives it: the scan window is set on every spectrum.
        var scans = DdaWithoutExperimentIds()
            .Select(s => new ScanRecord(s.TimeMinutes, s.MsLevel, s.ExperimentId, s.CollisionEnergy, s.LowestMz, s.HighestMz,
                s.MsLevel == 1 ? 100 : 50, s.MsLevel == 1 ? 1500 : 1000))
            .ToList();

        var cycle = MsAcquisitionCycleAnalyzer.Analyze(scans)!;

        var ms1 = cycle.Events.Single(e => e.Number == 1);
        Assert.IsFalse(ms1.IsRangeObserved);
        Assert.AreEqual(100d, ms1.LowMz);
        Assert.AreEqual(1500d, ms1.HighMz);
        var ms2 = cycle.Events.Single(e => e.Number == 2);
        Assert.AreEqual(50d, ms2.LowMz);
        Assert.AreEqual(1000d, ms2.HighMz);
    }

    [TestMethod]
    public void ExperimentNumbersAreUsedWhenScansCarryThem() {
        // SCIEX: experiment 0 is the survey scan, experiments 1 and 2 are MS/MS; numbered from 1 when shown.
        var scans = new List<ScanRecord>();
        var t = 0d;
        for (var n = 0; n < 4; n++) {
            scans.Add(new ScanRecord(t / 60, 1, 0)); t += 0.25;
            scans.Add(new ScanRecord(t / 60, 2, 1, 40)); t += 0.1;
            scans.Add(new ScanRecord(t / 60, 2, 2, 40)); t += 0.15;
        }
        var settings = new[] { new MsEventSetting(0, 1, "TOFMS"), new MsEventSetting(1, 2, "TOFMSMS"), new MsEventSetting(2, 2, "TOFMSMS") };

        var cycle = MsAcquisitionCycleAnalyzer.Analyze(scans, settings)!;

        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, cycle.Events.Select(e => e.Number).ToArray());
        CollectionAssert.AreEqual(new[] { "TOFMS", "TOFMSMS", "TOFMSMS" }, cycle.Events.Select(e => e.ScanType).ToArray());
        Assert.AreEqual("40", cycle.Events[1].CollisionEnergy);
        Assert.AreEqual(0.5, cycle.MedianCycleSeconds!.Value, 1e-6);
    }

    [TestMethod]
    public void ASettingWithoutANumberAppliesToEveryEventOfItsLevel() {
        var settings = new[] { new MsEventSetting(null, 1, "MS", 50, 950), new MsEventSetting(null, 2, "MS/MS", 50, 950, "20") };

        var cycle = MsAcquisitionCycleAnalyzer.Analyze(DdaWithoutExperimentIds(), settings)!;

        Assert.IsTrue(cycle.Events.All(e => e.LowMz == 50 && e.HighMz == 950 && !e.IsRangeObserved));
        Assert.IsTrue(cycle.Events.Where(e => e.MsLevel == 2).All(e => e.CollisionEnergy == "20"));
    }

    [TestMethod]
    public void NoScansGiveNoCycle() {
        Assert.IsNull(MsAcquisitionCycleAnalyzer.Analyze(new ScanRecord[0]));
    }
}
