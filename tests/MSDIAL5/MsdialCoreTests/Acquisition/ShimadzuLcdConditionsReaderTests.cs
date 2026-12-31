using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.Acquisition.Tests;

[TestClass]
public class ShimadzuLcdConditionsReaderTests
{
    // Type 4 values are little-endian float32 in hex: 9A99993E = 0.3, CDCCCC3D = 0.1, 00003442 = 45, 00008040 = 4,
    // 0000A040 = 5, 00002042 = 40, 0000D841 = 27, 0AD7233C = 0.01.
    private static readonly string Method =
        "<GUD Type=\"SystemParameter\">" +
        "<UP Name=\"PUMP\" UI=\"1\" LI=\"1\"><UPD ID=\"PUMPpumpMode\"><Val>1</Val><Type>3</Type></UPD>" +
        "<UPD ID=\"BGE$tflow\"><Val>9A99993E</Val><Type>4</Type></UPD><UPD ID=\"BGE$bconc\"><Val>CDCCCC3D</Val><Type>4</Type></UPD></UP>" +
        "<UP Name=\"PUMP\" UI=\"2\" LI=\"1\"><UPD ID=\"BGE$tflow\"><Val>0000803F</Val><Type>4</Type></UPD></UP>" +
        "<UP Name=\"OVEN\" UI=\"1\" LI=\"1\"><UPD ID=\"OVEN$ovent\"><Val>00003442</Val><Type>4</Type></UPD></UP>" +
        "<UP Name=\"SIL\" UI=\"1\" LI=\"1\"><UPD ID=\"SIL$cltemp\"><Val>00008040</Val><Type>4</Type></UPD></UP>" +
        "<UP Name=\"MOBILEPHASE\" UI=\"1\" LI=\"1\"><UPD ID=\"mphaseA#1\"><Val>Water 0.1% FA</Val><Type>8</Type></UPD><UPD ID=\"mphaseB#1\"><Val></Val><Type>8</Type></UPD></UP>" +
        "<TP Name=\"LC\" UI=\"1\" LI=\"1\" UN=\"SCL\" PgN=\"SCL$TIMEPROG\">" +
        Row("0AD7233C", 5, "CDCCCC3D") +
        Row("0000A040", 5, "00002042") +
        Row("0000A040", 4, "9A99993E") +
        Row("0000A040", 12, "0000803F") +
        Row("0000D841", 97, "00000000") +
        "</TP>" +
        "<TP Name=\"LC\" UI=\"1\" LI=\"1\" UN=\"SCL\" PgN=\"SCL$TIMEPROG#2\">" + Row("0AD7233C", 97, "00000000") + "</TP>" +
        "</GUD>";

    private static string Row(string time, int code, string data) {
        return $"<TPLD Time=\"{time}\" Cmt=\"\"><TPD ID=\"TMPGtime\"><Val>{time}</Val><Type>4</Type></TPD>" +
            $"<TPD ID=\"TMPGcode\"><Val>{code}</Val><Type>18</Type></TPD><TPD ID=\"TMPGdata\"><Val>{data}</Val><Type>4</Type></TPD></TPLD>";
    }

    [TestMethod]
    public void ParseLcMethod_BuildsGradientFromTheTimeProgram() {
        var method = ShimadzuLcdConditionsReader.ParseLcMethod(Method);

        var gradient = method.Gradient;
        Assert.AreEqual(3, gradient.Count);
        Assert.AreEqual(0d, gradient[0].TimeMinutes);
        Assert.AreEqual(0.3, gradient[0].FlowMlPerMin!.Value, 1e-6);
        Assert.AreEqual(0.1, gradient[0].PercentB!.Value, 1e-6);
        Assert.AreEqual(0.01, gradient[1].TimeMinutes, 1e-6);
        Assert.IsNull(gradient[1].FlowMlPerMin);
        Assert.AreEqual(5d, gradient[2].TimeMinutes, 1e-6);
        Assert.AreEqual(40d, gradient[2].PercentB!.Value, 1e-6);
        Assert.AreEqual(60d, gradient[2].PercentA!.Value, 1e-6);
        Assert.AreEqual(0.3, gradient[2].FlowMlPerMin!.Value, 1e-6);
    }

    [TestMethod]
    public void ParseLcMethod_ReadsOvenAutosamplerSolventsStopTimeAndOtherEvents() {
        var method = ShimadzuLcdConditionsReader.ParseLcMethod(Method);

        Assert.AreEqual("45 °C", Item(method, "Column oven", "Temperature"));
        Assert.AreEqual("4 °C", Item(method, "Autosampler", "Cooler temperature"));
        Assert.AreEqual("27 min", Item(method, "Pump", "Stop time"));
        Assert.AreEqual("0.3 mL/min", Item(method, "Pump", "Initial total flow"));
        Assert.AreEqual("Water 0.1% FA", Item(method, "Mobile phase", "Solvent A 1"));
        Assert.AreEqual(1, method.Sections.Single(s => s.Name == "Mobile phase").Items.Count);
        Assert.AreEqual("event 12: 1", Item(method, "Other time-program events", "5 min"));
    }

    [TestMethod]
    public void ParseFileProperty_DecodesHexTextAndBothNumberForms() {
        var text = "<?xml version=\"1.0\"?><FileProperty><dwCodePage>932</dwCodePage></FileProperty>" +
            "<?xml version=\"1.0\"?><SampleInfo><smpl_name>@StoX@4F433132</smpl_name><inj_vol>@FtoX@41200000</inj_vol><smpl_amount>@FtoX@1</smpl_amount>" +
            "<methodfile>@StoX@443A5C6D2E6C636D</methodfile></SampleInfo>";
        var bytes = new byte[] { 0x1F, 0, 0, 4 }.Concat(Encoding.ASCII.GetBytes(text)).ToArray();

        var values = ShimadzuLcdConditionsReader.ParseFileProperty(bytes);

        Assert.AreEqual("OC12", values["smpl_name"]);
        Assert.AreEqual("10", values["inj_vol"]);
        Assert.AreEqual("1", values["smpl_amount"]);
        Assert.AreEqual(@"D:\m.lcm", values["methodfile"]);
    }

    [TestMethod]
    public void Read_ReadsLcAndMsConditionsFromAnLcdFile() {
        var property = new byte[] { 0x1F, 0, 0, 4 }.Concat(Encoding.ASCII.GetBytes(
            "<?xml version=\"1.0\"?><SampleInfo><methodfile>@StoX@4D2E6C636D</methodfile><tunefile>@StoX@542E6C6374</tunefile><inj_vol>@FtoX@40000000</inj_vol></SampleInfo>")).ToArray();
        var bytes = new CompoundFileBuilder()
            .Add(ShimadzuLcdConditionsReader.LcMethodStream, Method, Encoding.Unicode)
            .Add(ShimadzuLcdConditionsReader.LcConfigurationStream, "<UnitList><Unit><ModelName>CBM-20A</ModelName></Unit></UnitList>", Encoding.Unicode)
            .Add(ShimadzuLcdConditionsReader.FilePropertyStream, property)
            .Build();

        using var file = CompoundFile.Open(new MemoryStream(bytes));
        var (lc, ms) = ShimadzuLcdConditionsReader.Read(file);

        Assert.AreEqual("M.lcm", lc.MethodName);
        Assert.AreEqual(3, lc.Gradient.Count);
        Assert.AreEqual("CBM-20A", lc.Sections.Single(s => s.Name == "LC configuration").Items.Single().Value);
        Assert.AreEqual("2 µL", lc.Sections.Single(s => s.Name == "Sample (batch)").Items.Single(i => i.Name == "Injection volume").ValueWithUnit);
        Assert.AreEqual("T.lct", ms.Sections.Single().Items.Single(i => i.Name == "Tuning file").Value);
        Assert.AreEqual(0, ms.Notes.Count);
        Assert.AreEqual("M.lcm", lc.Highlights.Single(h => h.Name == "Method file").Value);
        Assert.AreEqual("2 µL", lc.Highlights.Single(h => h.Name == "Injection volume").ValueWithUnit);
        CollectionAssert.AreEqual(new[] { "Method file", "Tuning file" }, ms.Highlights.Select(h => h.Name).ToArray());
    }

    [TestMethod]
    public void Read_ExplainsWhenTheFileHasNoLcMethod() {
        var bytes = new CompoundFileBuilder().Add("Other", new byte[] { 1 }).Build();

        using var file = CompoundFile.Open(new MemoryStream(bytes));
        var (lc, _) = ShimadzuLcdConditionsReader.Read(file);

        Assert.AreEqual(0, lc.Gradient.Count);
        Assert.IsTrue(lc.Notes.Any(n => n.Contains("no LC method")));
    }

    private static string Item(ShimadzuLcdConditionsReader.LcMethod method, string section, string name) {
        return method.Sections.Single(s => s.Name == section).Items.Single(i => i.Name == name).ValueWithUnit;
    }
}
