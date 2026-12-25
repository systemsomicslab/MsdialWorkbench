using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace CompMs.MsdialCore.Acquisition.Tests;

[TestClass]
public class AcquisitionConditionsReaderTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void CreateFolder() {
        _folder = Path.Combine(Path.GetTempPath(), "AcquisitionConditionsReaderTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TestCleanup]
    public void DeleteFolder() {
        if (Directory.Exists(_folder)) {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [TestMethod]
    public void Read_SaysWhichFormatsAreSupportedForOtherFiles() {
        var path = Path.Combine(_folder, "sample.mzML");
        File.WriteAllText(path, "<mzML/>");

        var result = new AcquisitionConditionsReader().Read(path);

        Assert.IsTrue(result.Lc.IsEmpty);
        StringAssert.Contains(result.Lc.Notes.Single(), "not read from");
        Assert.AreEqual(0, result.Ms.Notes.Count);
        Assert.IsNull(result.LcMethod);
        Assert.IsFalse(AcquisitionConditionsReader.CanReadMethod(path));
        Assert.IsNull(new AcquisitionConditionsReader().ReadLcMethod(path));
    }

    [TestMethod]
    public void CanReadMethod_LooksAtTheFormatOfTheName() {
        Assert.IsTrue(AcquisitionConditionsReader.CanReadMethod(@"C:\data\a.lcd"));
        Assert.IsTrue(AcquisitionConditionsReader.CanReadMethod(@"C:\data\a.WIFF2"));
        Assert.IsTrue(AcquisitionConditionsReader.CanReadMethod(@"C:\data\a.d\"));
        Assert.IsFalse(AcquisitionConditionsReader.CanReadMethod(@"C:\data\a.abf"));
        Assert.IsFalse(AcquisitionConditionsReader.CanReadMethod(null));
    }

    [TestMethod]
    public void Read_LooksForTheWiffBesideAWiff2() {
        var path = Path.Combine(_folder, "sample.wiff2");
        File.WriteAllBytes(path, new byte[16]);

        var missing = new AcquisitionConditionsReader().Read(path);
        StringAssert.Contains(missing.Lc.Notes.Single(), "sample.wiff");

        var log = Encoding.Unicode.GetBytes("Column Oven - Method - General: ,Oven temperature (°C) : 65,\r\n");
        var record = BitConverter.GetBytes(1u).Concat(BitConverter.GetBytes(8u)).Concat(BitConverter.GetBytes((ushort)log.Length)).Concat(log).ToArray();
        File.WriteAllBytes(Path.ChangeExtension(path, ".wiff"), new CompoundFileBuilder().Add(SciexWiffConditionsReader.LogStream, record).Build());

        var found = new AcquisitionConditionsReader().Read(path);
        Assert.AreEqual("65 °C", found.Lc.Sections.Single().Items.Single().ValueWithUnit);
    }

    [TestMethod]
    public void Read_ReportsAFileThatCannotBeParsedInsteadOfThrowing() {
        var path = Path.Combine(_folder, "broken.lcd");
        File.WriteAllBytes(path, new byte[600]);

        var result = new AcquisitionConditionsReader().Read(path);

        StringAssert.Contains(result.Lc.Notes.Single(), "could not be read");
    }

    [TestMethod]
    public void Read_ReusesTheResultUntilTheFileChanges() {
        var path = Path.Combine(_folder, "sample.mzML");
        File.WriteAllText(path, "<mzML/>");
        var reader = new AcquisitionConditionsReader();

        var first = reader.Read(path);
        var second = reader.Read(path);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        var third = reader.Read(path);

        Assert.AreSame(first, second);
        Assert.AreNotSame(first, third);
    }

    [TestMethod]
    public void FormatGradient_WritesTabSeparatedRows() {
        var text = AcquisitionConditionsReader.FormatGradient(new[] { new GradientStep(0, 0.3, 99.9, 0.1), new GradientStep(5, null, 60, 40) });

        var lines = text.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
        Assert.AreEqual(3, lines.Length);
        Assert.AreEqual("0\t0.3\t99.9\t0.1\t\t", lines[1]);
        Assert.AreEqual("5\t\t60\t40\t\t", lines[2]);
    }
}
