using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Security;

namespace CompMs.MsdialCore.Acquisition.Tests;

[TestClass]
public class AgilentConditionsReaderTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void CreateDataFolder() {
        _folder = Path.Combine(Path.GetTempPath(), "AgilentConditionsReaderTests_" + Guid.NewGuid().ToString("N"), "Sample.d");
        var method = Path.Combine(_folder, "AcqData", "Lipid.m");
        Directory.CreateDirectory(method);

        var lcReport =
            "<?xml version=\"1.0\" standalone=\"yes\"?><DSRdlReport xmlns=\"http://tempuri.org/DSRdlReport.xsd\">" +
            "<Section><ModuleDisplayName>Column Comp.</ModuleDisplayName><ParentSectionName>Left Temperature Control</ParentSectionName><SectionType>SectionParameter</SectionType>" +
            "<ParameterName>Temperature</ParameterName><ParameterUnit>°C</ParameterUnit><ParameterValue>45.0</ParameterValue></Section>" +
            "<Section><ModuleDisplayName>Binary Pump</ModuleDisplayName><SectionType>Parameter</SectionType><ParameterName>Flow</ParameterName><ParameterUnit>mL/min</ParameterUnit><ParameterValue>0.300</ParameterValue></Section>" +
            "<Section><ModuleDisplayName>Binary Pump</ModuleDisplayName><SectionType>Section</SectionType><ParameterName>Stoptime</ParameterName><ParameterValue></ParameterValue></Section>" +
            "</DSRdlReport>";
        var msReport =
            "<?xml version=\"1.0\" standalone=\"yes\"?><NewDataSet>" +
            "<SectionInfo><ParentName>Acquisition Mode MS1</ParentName><SectionType>Parameter</SectionType><Name>Min Range (m/z)</Name><Value>50</Value></SectionInfo>" +
            "<SectionInfo><ParentName>QTOF</ParentName><SectionType>Table</SectionType><Name>Instrument Parameters</Name><ID>Source_1</ID></SectionInfo>" +
            "<SectionInfo><ParentID>Source_1</ParentID><SectionType>Column</SectionType><RowIndex>0</RowIndex><ColumnIndex>1</ColumnIndex><Name>Parameter</Name><Value>Gas Temp (°C)</Value></SectionInfo>" +
            "<SectionInfo><ParentID>Source_1</ParentID><SectionType>Column</SectionType><RowIndex>0</RowIndex><ColumnIndex>2</ColumnIndex><Name>Value</Name><Value>225</Value></SectionInfo>" +
            "</NewDataSet>";
        File.WriteAllText(Path.Combine(_folder, "AcqData", "AcqMethod.xml"),
            "<DataFileMethodReport xmlns=\"http://tempuri.org/DataFileReport.xsd\"><MethodReport><MethodName>Lipid.m</MethodName>" +
            $"<RCDevicesXml>{SecurityElement.Escape(lcReport)}</RCDevicesXml><SCICDevicesXml>{SecurityElement.Escape(msReport)}</SCICDevicesXml>" +
            "</MethodReport></DataFileMethodReport>");

        File.WriteAllText(Path.Combine(method, "BinPump_1.xml"),
            "<PumpMethod xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" ModuleType=\"G7120A\"><Timetable>" +
            "<TimetableEntry xsi:type=\"ChangeFlowType\"><Time>0.5</Time><Flow>0.3</Flow></TimetableEntry>" +
            "<TimetableEntry xsi:type=\"ChangeSolventCompositionType\"><Time>0.5</Time><PercentA>99.9</PercentA><PercentB>0.1</PercentB><PercentC>0</PercentC><PercentD>0</PercentD></TimetableEntry>" +
            "<TimetableEntry xsi:type=\"ChangeSolventCompositionType\"><Time>2</Time><PercentA>40</PercentA><PercentB>60</PercentB><PercentC>0</PercentC><PercentD>0</PercentD></TimetableEntry>" +
            "</Timetable><Flow>0.3</Flow><SolventComposition>" +
            "<SolventElement><Channel>Channel_A</Channel><Channel1UserName>Water + 0.1% FA</Channel1UserName><SelectedSolventChannel>Channel1</SelectedSolventChannel><Used>true</Used><Percentage>99.9</Percentage></SolventElement>" +
            "<SolventElement><Channel>Channel_B</Channel><Channel2UserName></Channel2UserName><SelectedSolventChannel>Channel2</SelectedSolventChannel><Used>true</Used><Percentage>0.1</Percentage>" +
            "<Channel2ExtendedSolventType><SolventDescription><Definition><Name>Methanol V.03</Name></Definition></SolventDescription></Channel2ExtendedSolventType></SolventElement>" +
            "</SolventComposition></PumpMethod>");
    }

    [TestCleanup]
    public void DeleteDataFolder() {
        var parent = Path.GetDirectoryName(_folder);
        if (parent is not null && Directory.Exists(parent)) {
            Directory.Delete(parent, recursive: true);
        }
    }

    [TestMethod]
    public void Read_ReadsTheGradientAndMobilePhaseFromThePumpMethod() {
        Assert.IsTrue(AgilentConditionsReader.CanRead(_folder));

        var (lc, _) = AgilentConditionsReader.Read(_folder);

        Assert.AreEqual("Lipid.m", lc.MethodName);
        Assert.AreEqual(3, lc.Gradient.Count);
        Assert.AreEqual(0d, lc.Gradient[0].TimeMinutes);
        Assert.AreEqual(99.9, lc.Gradient[0].PercentA!.Value, 1e-9);
        Assert.AreEqual(0.3, lc.Gradient[1].FlowMlPerMin!.Value, 1e-9);
        Assert.AreEqual(60d, lc.Gradient[2].PercentB!.Value, 1e-9);
        Assert.IsNull(lc.Gradient[2].PercentC);
        var solvents = lc.Sections.Single(s => s.Name == "Mobile phase").Items;
        Assert.AreEqual("Water + 0.1% FA", solvents[0].Value);
        Assert.AreEqual("Methanol V.03", solvents[1].Value);
    }

    [TestMethod]
    public void Read_ReadsLcModulesAndMsParametersFromTheMethodReport() {
        var (lc, ms) = AgilentConditionsReader.Read(_folder);

        Assert.AreEqual("45.0 °C", lc.Sections.Single(s => s.Name == "Column Comp. – Left Temperature Control").Items.Single().ValueWithUnit);
        Assert.AreEqual("0.300 mL/min", lc.Sections.Single(s => s.Name == "Binary Pump").Items.Single().ValueWithUnit);
        Assert.AreEqual("50", ms.Sections.Single(s => s.Name == "Acquisition Mode MS1").Items.Single().Value);
        var source = ms.Sections.Single(s => s.Name == "Instrument Parameters").Items.Single();
        Assert.AreEqual("Gas Temp (°C)", source.Name);
        Assert.AreEqual("225", source.Value);
    }

    [TestMethod]
    public void CanRead_IsFalseForFoldersWithoutAMethodReport() {
        Assert.IsFalse(AgilentConditionsReader.CanRead(Path.GetDirectoryName(_folder)!));
    }
    [TestMethod]
    public void EventSettings_TakeTheRangesAndEnergyOfAutoMsMs() {
        var sections = new[]
        {
            new ConditionSection("Acquisition Mode AutoMS2", new[]
            {
                new ConditionItem("MS Min Range (m/z)", "50"),
                new ConditionItem("MS Max Range (m/z)", "950"),
                new ConditionItem("MS/MS Min Range (m/z)", "40"),
                new ConditionItem("MS/MS Max Range (m/z)", "1000"),
                new ConditionItem("Use Fixed Collision Energies", "20.00"),
            }),
        };

        var settings = AgilentConditionsReader.EventSettings(sections);

        Assert.AreEqual(2, settings.Count);
        Assert.IsNull(settings[0].Id);
        Assert.AreEqual(1, settings[0].MsLevel);
        Assert.AreEqual(50d, settings[0].LowMz);
        Assert.AreEqual(950d, settings[0].HighMz);
        Assert.AreEqual(2, settings[1].MsLevel);
        Assert.AreEqual(40d, settings[1].LowMz);
        Assert.AreEqual(1000d, settings[1].HighMz);
        Assert.AreEqual("20", settings[1].CollisionEnergy);
    }
}
