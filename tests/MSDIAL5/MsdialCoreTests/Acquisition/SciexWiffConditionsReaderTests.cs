using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.Acquisition.Tests;

[TestClass]
public class SciexWiffConditionsReaderTests
{
    private static byte[] Log(params string[] records) {
        var output = new List<byte>();
        uint id = 1;
        foreach (var record in records) {
            var text = Encoding.Unicode.GetBytes(record + "\r\n");
            output.AddRange(BitConverter.GetBytes(id++));
            output.AddRange(BitConverter.GetBytes(8u));
            output.AddRange(BitConverter.GetBytes((ushort)text.Length));
            output.AddRange(text);
        }
        return output.ToArray();
    }

    private static readonly string Gradient =
        "Binary Gradient - Method - Gradient - Gradient - Table-: ," +
        "Time (min)          \tFlow (mL/min)       \tB.Conc (%)          \tB.Curve             \t," +
        "0.00                \t0.6000              \t0.1                 \t0                   \t," +
        "1.10                \t0.6000              \t30.0                \t0                   \t," +
        "8.60                \t0.6000              \t0.1                 \t0                   \t,";

    private static byte[] IonSourceParameter(string name, float start, float stop) {
        var output = new List<byte>(new byte[32]);
        output.AddRange(BitConverter.GetBytes((ushort)1));
        var text = Encoding.Unicode.GetBytes(name);
        output.AddRange(BitConverter.GetBytes((ushort)text.Length));
        output.AddRange(text);
        output.AddRange(BitConverter.GetBytes(start));
        output.AddRange(BitConverter.GetBytes(stop));
        output.AddRange(new byte[2]);
        return output.ToArray();
    }

    [TestMethod]
    public void ParseLog_SplitsRecordsIntoTitlesItemsAndTables() {
        var records = SciexWiffConditionsReader.ParseLog(Log(
            "Mass Spectrometer: ZenoTOF 7600+ system,Firmware Version: 1.0,",
            "Column Oven - Method - General: ,Use Column Oven : Yes,Oven temperature (°C) : 65,",
            "Column Oven AC Column Oven  - Start of Acquisition: ,Oven Temperature (°C): 64.99,",
            Gradient));

        Assert.AreEqual(4, records.Count);
        Assert.IsTrue(records[0].IsDeviceIdentity);
        Assert.AreEqual("Mass Spectrometer", records[0].Title);
        Assert.AreEqual("ZenoTOF 7600+ system", records[0].Items[0].Value);
        Assert.AreEqual("Column Oven - Method - General", records[1].Title);
        Assert.AreEqual("Oven temperature", records[1].Items[1].Name);
        Assert.AreEqual("65", records[1].Items[1].Value);
        Assert.AreEqual("°C", records[1].Items[1].Unit);
        Assert.AreEqual("64.99", records[2].Items.Single().Value);
        Assert.AreEqual(4, records[3].Table!.Count);
        Assert.AreEqual("B.Conc (%)", records[3].Table![0][2]);
    }

    [TestMethod]
    public void ToGradient_ReadsTimeFlowAndComposition() {
        var record = SciexWiffConditionsReader.ParseRecord(Gradient)!;

        var gradient = SciexWiffConditionsReader.ToGradient(record.Table!);

        Assert.AreEqual(3, gradient.Count);
        Assert.AreEqual(1.1, gradient[1].TimeMinutes, 1e-9);
        Assert.AreEqual(0.6, gradient[1].FlowMlPerMin!.Value, 1e-9);
        Assert.AreEqual(30d, gradient[1].PercentB!.Value, 1e-9);
        Assert.AreEqual(70d, gradient[1].PercentA!.Value, 1e-9);
    }

    [TestMethod]
    public void ParseIonSourceParameter_ReadsNameAndValues() {
        var parameter = SciexWiffConditionsReader.ParseIonSourceParameter(IonSourceParameter("GS1", 40f, 40f))!;

        Assert.AreEqual("GS1", parameter.Name);
        Assert.AreEqual(40d, parameter.Start);
        Assert.AreEqual(40d, parameter.Stop);
    }

    [TestMethod]
    public void Read_ReadsLcAndMsConditionsFromAWiffFile() {
        var methodInfo = new List<byte>(new byte[36]);
        var path = Encoding.Unicode.GetBytes(@"D:\Methods\IDA_POS");
        methodInfo.AddRange(BitConverter.GetBytes((ushort)path.Length));
        methodInfo.AddRange(path);
        var bytes = new CompoundFileBuilder()
            .Add(SciexWiffConditionsReader.LogStream, Log(
                "Mass Spectrometer: ZenoTOF 7600+ system,Firmware Version: 1.0,",
                "LCPump: Binary Gradient - Pump B AD Pump      ,Firmware Version: 3.21,",
                "Binary Gradient - Config - General: ,Type : Binary gradient,",
                "Autosampler - Method - Rinse settings: ,Rinse type : External only,",
                "Binary Gradient - Method - General: ,Stop time (min) : 8.60,Flow (mL/min) : 0.6000,",
                "Injection Volume: ,Injection Volume : 1,",
                Gradient))
            .Add(SciexWiffConditionsReader.MethodFileInfoStream, methodInfo.ToArray())
            .Add("MethodSubtree/Method1/DeviceMethod0/Period0/Experiment0/IonSourceParamsTable/Parameter0/ParameterData", IonSourceParameter("CUR", 30f, 30f))
            .Add("MethodSubtree/Method1/DeviceMethod0/Period0/Experiment0/IonSourceParamsTable/Parameter1/ParameterData", IonSourceParameter("TEM", 250f, 250f))
            .Add("MethodSubtree/Method1/DeviceMethod0/Period0/Experiment1/IonSourceParamsTable/Parameter0/ParameterData", IonSourceParameter("CUR", 35f, 35f))
            .Build();

        using var file = CompoundFile.Open(new MemoryStream(bytes));
        var (lc, ms) = SciexWiffConditionsReader.Read(file);

        Assert.AreEqual(@"D:\Methods\IDA_POS", lc.MethodName);
        Assert.AreEqual(3, lc.Gradient.Count);
        Assert.IsFalse(lc.Sections.Any(s => s.Name.Contains("Config")));
        CollectionAssert.AreEqual(new[] { "Binary Gradient - Method - General", "Injection Volume", "Autosampler - Method - Rinse settings", "LC devices" }, lc.Sections.Select(s => s.Name).ToArray());
        Assert.AreEqual("1 µL", lc.Sections.Single(s => s.Name == "Injection Volume").Items.Single().ValueWithUnit);
        var highlights = lc.Highlights.ToDictionary(h => h.Name, h => h);
        Assert.AreEqual("IDA_POS", highlights["Method file"].Value);
        Assert.AreEqual(@"D:\Methods\IDA_POS", highlights["Method file"].Detail);
        Assert.AreEqual("8.60 min", highlights["Run time"].ValueWithUnit);
        Assert.AreEqual("0.6000 mL/min", highlights["Flow"].ValueWithUnit);
        Assert.AreEqual("1 µL", highlights["Injection volume"].ValueWithUnit);
        Assert.AreEqual("8.60 min", lc.Sections.Single(s => s.Name == "Binary Gradient - Method - General").Items[0].ValueWithUnit);
        Assert.AreEqual("Binary Gradient - Pump B AD Pump", lc.Sections.Single(s => s.Name == "LC devices").Items.Single().Value);
        Assert.AreEqual("ZenoTOF 7600+ system", ms.Sections.Single(s => s.Name == "Instrument").Items[0].Value);
        var source = ms.Sections.Single(s => s.Name == "Ion source").Items;
        Assert.AreEqual(2, source.Count);
        Assert.AreEqual("Curtain gas (CUR)", source[0].Name);
        Assert.AreEqual("30 psi", source[0].ValueWithUnit);
        Assert.AreEqual("250 °C", source[1].ValueWithUnit);
    }

    [TestMethod]
    public void Read_ExplainsWhenTheWiffHasNoLog() {
        var bytes = new CompoundFileBuilder().Add("Other", new byte[] { 1 }).Build();

        using var file = CompoundFile.Open(new MemoryStream(bytes));
        var (lc, _) = SciexWiffConditionsReader.Read(file);

        Assert.IsTrue(lc.Notes.Any(n => n.Contains("no acquisition log")));
    }
}
