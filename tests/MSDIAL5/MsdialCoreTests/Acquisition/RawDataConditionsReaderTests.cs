using CompMs.Common.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Acquisition.Tests;

[TestClass]
public class RawDataConditionsReaderTests
{
    [TestMethod]
    public void EventSettings_ReadTheEventsShimadzusReaderLists() {
        var metadata = new RawDataMetadata();
        metadata.Experiments.Add(Experiment("1", "QtflMs", ("parent_event", "0"), ("start_mz", "75"), ("end_mz", "1250"), ("collision_energy", "0")));
        metadata.Experiments.Add(Experiment("2", "QtflMsMs", ("parent_event", "1"), ("start_mz", "75"), ("end_mz", "1250"), ("collision_energy", "27")));

        var settings = RawDataConditionsReader.EventSettings(metadata);

        Assert.AreEqual(2, settings.Count);
        Assert.AreEqual(1, settings[0].Id);
        Assert.AreEqual(1, settings[0].MsLevel);
        Assert.IsNull(settings[0].CollisionEnergy);
        Assert.AreEqual(2, settings[1].MsLevel);
        Assert.AreEqual(75d, settings[1].LowMz);
        Assert.AreEqual(1250d, settings[1].HighMz);
        Assert.AreEqual("27", settings[1].CollisionEnergy);
    }

    [TestMethod]
    public void EventSettings_ReadTheScanTypesSciexsReaderLists() {
        var metadata = new RawDataMetadata();
        metadata.Experiments.Add(Experiment("0", "TOFMS", ("ms_level", "1"), ("scan_type", "TOFMS")));
        metadata.Experiments.Add(Experiment("1", "TOFMSMS", ("ms_level", "2"), ("scan_type", "TOFMSMS")));

        var settings = RawDataConditionsReader.EventSettings(metadata);

        CollectionAssert.AreEqual(new int?[] { 0, 1 }, settings.Select(s => s.Id).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2 }, settings.Select(s => s.MsLevel).ToArray());
        Assert.IsTrue(settings.All(s => s.LowMz is null));
    }

    [TestMethod]
    public void IonSource_ShowsOnlyTheFieldsItKnowsWithTheirUnits() {
        var fields = new Dictionary<string, string>
        {
            ["ion_source_nebulizing_gas_flow"] = "3",
            ["ion_source_interface_temperature"] = "300",
            ["ion_source_dl_temparature"] = "2.5",
        };

        var section = RawDataConditionsReader.IonSource(fields)!;

        CollectionAssert.AreEqual(new[] { "3 L/min", "300 °C" }, section.Items.Select(i => i.ValueWithUnit).ToArray());
    }

    private static RawExperimentMetadata Experiment(string id, string name, params (string Key, string Value)[] fields) {
        var experiment = new RawExperimentMetadata { Id = id, Name = name };
        foreach (var (key, value) in fields) {
            experiment.VendorFields[key] = value;
        }
        return experiment;
    }
}
