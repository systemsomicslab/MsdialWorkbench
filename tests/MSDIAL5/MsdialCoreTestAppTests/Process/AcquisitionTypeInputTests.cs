using CompMs.App.MsdialConsole.Parser;
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The acquisition type is given where the files are listed: the acquisition_type column of an
/// analysis-files CSV, or --acquisitiontype for a raw-data folder. A method file does not set it,
/// and nothing falls back to DDA without a word, except GC-MS, which reads every file as DDA.
/// </summary>
[TestClass]
public sealed class AcquisitionTypeInputTests
{
    private const string Header = "file_path,file_name,file_type,class_id,acquisition_type,batch_order,analytical_order,factor";

    [DataTestMethod]
    [DataRow("DDA", AcquisitionType.DDA)]
    [DataRow("swath", AcquisitionType.SWATH)]
    [DataRow(" Aif ", AcquisitionType.AIF)]
    public void TryReadAcquisitionType_ReadsTheThreeTypesInAnyCase(string text, AcquisitionType expected)
    {
        Assert.IsTrue(AnalysisFilesParser.TryReadAcquisitionType(text, out var type));
        Assert.AreEqual(expected, type);
    }

    [DataTestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("DIA")]
    [DataRow("None")]
    [DataRow("1")]
    public void TryReadAcquisitionType_ReadsNothingElse(string? text)
    {
        Assert.IsFalse(AnalysisFilesParser.TryReadAcquisitionType(text, out var type));
        Assert.AreEqual(AcquisitionType.None, type);
    }

    [TestMethod]
    public void Csv_GivesEachFileItsOwnType()
    {
        using var directory = new TemporaryDirectory();
        var csv = directory.Csv(Header, "a,Sample,A,DDA,1,1,1", "b,Sample,B,SWATH,1,2,1", "c,Sample,C,AIF,1,3,1");

        var (result, files, _) = Load(new MsdialLcmsParameter(), csv, null);

        Assert.IsTrue(result);
        CollectionAssert.AreEqual(
            new[] { AcquisitionType.DDA, AcquisitionType.SWATH, AcquisitionType.AIF },
            files.Select(file => file.AcquisitionType).ToArray());
    }

    [TestMethod]
    public void Csv_WithoutTheColumn_IsRefused()
    {
        using var directory = new TemporaryDirectory();
        var csv = directory.Csv("file_path,file_name,file_type,class_id,batch_order,analytical_order,factor", "a,Sample,A,1,1,1");

        var (result, _, output) = Load(new MsdialLcmsParameter(), csv, null);

        Assert.IsFalse(result);
        StringAssert.Contains(output, "the analysis CSV has no acquisition_type column");
    }

    [TestMethod]
    public void Csv_WithABlankOrUnknownType_IsRefusedNamingTheLine()
    {
        using var directory = new TemporaryDirectory();
        var csv = directory.Csv(Header, "a,Sample,A,DDA,1,1,1", "b,Sample,B,,1,2,1", "c,Sample,C,DIA,1,3,1");

        var (result, _, output) = Load(new MsdialLcmsParameter(), csv, null);

        Assert.IsFalse(result);
        StringAssert.Contains(output, "line 3: b has no acquisition_type");
        StringAssert.Contains(output, "line 4: acquisition_type 'DIA' of c is not DDA, SWATH or AIF");
        StringAssert.Contains(output, "refused rather than processed as DDA");
    }

    [TestMethod]
    public void Csv_WithTheOption_IsRefused()
    {
        using var directory = new TemporaryDirectory();
        var csv = directory.Csv(Header, "a,Sample,A,SWATH,1,1,1");

        var (result, _, output) = Load(new MsdialLcmsParameter(), csv, AcquisitionType.DDA);

        Assert.IsFalse(result);
        StringAssert.Contains(output, "--acquisitiontype is for a raw-data folder or file");
    }

    [TestMethod]
    public void Folder_WithoutTheOption_IsRefused()
    {
        using var directory = new TemporaryDirectory();
        directory.File("first.mzML");

        var (result, _, output) = Load(new MsdialLcmsParameter(), directory.Path, null);

        Assert.IsFalse(result);
        StringAssert.Contains(output, "--acquisitiontype DDA, SWATH or AIF");
    }

    [TestMethod]
    public void Folder_WithTheOption_GivesEveryFileThatType()
    {
        using var directory = new TemporaryDirectory();
        directory.File("first.mzML");
        directory.File("second.mzML");

        var (result, files, _) = Load(new MsdialLcmsParameter(), directory.Path, AcquisitionType.AIF);

        Assert.IsTrue(result);
        Assert.AreEqual(2, files.Count);
        Assert.IsTrue(files.All(file => file.AcquisitionType == AcquisitionType.AIF));
    }

    [TestMethod]
    public void Gcms_DoesNotReadTheColumnAndReadsEveryFileAsDda()
    {
        using var directory = new TemporaryDirectory();
        var csv = directory.Csv(Header, "a,Sample,A,,1,1,1", "b,Sample,B,None,1,2,1", "c,Sample,C,SWATH,1,3,1");

        var (result, files, _) = Load(new MsdialGcmsParameter(), csv, null);

        Assert.IsTrue(result);
        Assert.AreEqual(3, files.Count);
        Assert.IsTrue(files.All(file => file.AcquisitionType == AcquisitionType.DDA));
    }

    [TestMethod]
    public void Gcms_FolderNeedsNoType()
    {
        using var directory = new TemporaryDirectory();
        directory.File("first.mzML");

        var (result, files, _) = Load(new MsdialGcmsParameter(), directory.Path, null);

        Assert.IsTrue(result);
        Assert.IsTrue(files.All(file => file.AcquisitionType == AcquisitionType.DDA));
    }

    [TestMethod]
    public void MethodFileLine_HasNoEffectAndIsReportedAsNotApplicable()
    {
        using var directory = new TemporaryDirectory();
        var method = directory.File("method.txt", "Acquisition type: SWATH\nIon mode: Positive\n");
        var record = new MethodFileKeyRecord(null);

        var output = Capture(() => ConfigParser.ReadForLcmsParameter(method, out _, out _, record), out var parameter);

#pragma warning disable CS0618 // Type or member is obsolete
        Assert.AreEqual(AcquisitionType.None, parameter.ProjectParam.AcquisitionType);
#pragma warning restore CS0618 // Type or member is obsolete
        CollectionAssert.Contains(record.NotApplicable.ToList(), "Acquisition type");
        CollectionAssert.DoesNotContain(record.Applied.ToList(), "Acquisition type");
        StringAssert.Contains(output, "A method file does not set the acquisition type");
    }

    [DataTestMethod]
    [DataRow("lcms", false, false)]
    [DataRow("lcms", false, true)]
    [DataRow("lcms", true, false)]
    [DataRow("lcms", true, true)]
    [DataRow("dims", false, false)]
    [DataRow("dims", false, true)]
    [DataRow("dims", true, false)]
    [DataRow("dims", true, true)]
    [DataRow("imms", false, false)]
    [DataRow("imms", false, true)]
    [DataRow("imms", true, false)]
    [DataRow("imms", true, true)]
    [DataRow("lcimms", false, false)]
    [DataRow("lcimms", false, true)]
    [DataRow("lcimms", true, false)]
    [DataRow("lcimms", true, true)]
    public void RejectedAcquisitionInput_DoesNotWriteMethodRecord(string mode, bool csvInput, bool existingRecord)
    {
        using var directory = new TemporaryDirectory();
        var method = directory.File("method.txt", "Ion mode: Positive\n");
        var record = System.IO.Path.Combine(directory.Path, "method.keys.json");
        if (existingRecord) System.IO.File.WriteAllText(record, "previous run");
        directory.File("sample.mzML");
        var input = csvInput ? directory.Csv(Header, "a,Sample,A,DIA,1,1,1") : directory.Path;

        var result = Run(mode, input, directory.Path, method, null);

        Assert.AreEqual(-1, result);
        Assert.AreEqual(existingRecord, System.IO.File.Exists(record));
        if (existingRecord) Assert.AreEqual("previous run", System.IO.File.ReadAllText(record));
    }

    [TestMethod]
    public void RunRecord_IsWrittenOnlyWhenTheCallerWritesIt()
    {
        using var directory = new TemporaryDirectory();
        var method = directory.File("method.txt", "Ion mode: Positive\n");
        var record = directory.File("method.keys.json", "previous run");
        var keyRecord = MethodFileKeyRecord.ForRun();
        ConfigParser.ReadForLcmsParameter(method, out _, out _, keyRecord);
        Assert.AreEqual("previous run", System.IO.File.ReadAllText(record), "reading writes nothing");

        var written = keyRecord.Write();

        Assert.AreEqual(record, written);
        Assert.AreEqual(written, keyRecord.WrittenTo);
        var json = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(record));
        Assert.AreEqual("msdial-method-file-keys.v1", (string?)json["schema"]);
        Assert.AreEqual("method.txt", (string?)json["method_file"]);
        CollectionAssert.Contains(json["applied"]!.Select(key => (string)key!).ToList(), "Ion mode");
    }

    [DataTestMethod]
    [TestCategory("Integration")]
    [DataRow("lcms")]
    [DataRow("dims")]
    [DataRow("imms")]
    [DataRow("lcimms")]
    public void AcceptedAcquisitionInput_WritesMethodRecordBesideTheMethodFile(string mode)
    {
        using var directory = new TemporaryDirectory();
        var method = directory.File("method.txt", "Ion mode: Positive\n");
        var record = directory.File("method.keys.json", "previous run");
        var input = directory.Csv(Header, "a,Sample,A,DDA,1,1,1");

        try {
            Run(mode, input, System.IO.Path.Combine(directory.Path, "output"), method, null);
        }
        catch (Exception) {
            // The sample is no raw data; the record is written once the input is accepted, before it is read.
        }

        StringAssert.Contains(System.IO.File.ReadAllText(record), "msdial-method-file-keys.v1");
    }

    private static int Run(string mode, string input, string output, string method, AcquisitionType? acquisitionType) => mode switch {
        "lcms" => new LcmsProcess().Run(input, output, method, false, -1, acquisitionType),
        "dims" => new DimsProcess().Run(input, output, method, false, -1, acquisitionType),
        "imms" => new ImmsProcess().Run(input, output, method, false, -1, acquisitionType),
        "lcimms" => new LcimmsProcess().Run(input, output, method, false, -1, acquisitionType),
        _ => throw new ArgumentException(mode),
    };

    private static (bool Result, List<AnalysisFileBean> Files, string Output) Load(ParameterBase parameter, string input, AcquisitionType? acquisitionType)
    {
        List<AnalysisFileBean> files = null!;
        var output = Capture(() => CommonProcess.SetProjectProperty(parameter, input, out files, out _, acquisitionType), out var result);
        return (result, files, output);
    }

    private static string Capture<T>(Func<T> action, out T result)
    {
        var original = Console.Out;
        var writer = new StringWriter();
        try {
            Console.SetOut(writer);
            result = action();
        }
        finally {
            Console.SetOut(original);
        }
        return writer.ToString();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MsdialCoreTestAppTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string File(string name, string content = "")
        {
            var path = System.IO.Path.Combine(Path, name);
            System.IO.File.WriteAllText(path, content);
            return path;
        }

        /// <summary>An analysis-files CSV whose rows each start with a raw file of that row's name.</summary>
        public string Csv(string header, params string[] rows)
        {
            var lines = rows.Select(row => File(row.Split(',')[0] + ".mzML") + "," + row);
            return File("analysis_files.csv", header + "\n" + string.Join("\n", lines) + "\n");
        }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
