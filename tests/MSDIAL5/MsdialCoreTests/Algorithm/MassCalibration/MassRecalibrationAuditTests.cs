using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.MassCalibration.Tests;

[TestClass]
public class MassRecalibrationAuditTests
{
    // A library of adenosine records, [M+H]+, each with its precursor ion as its one fragment, measured shiftPpm off.
    private static CalibrationLibrary Library(string id, double shiftPpm, int count) {
        var formula = FormulaStringParcer.OrganicElementsReader("C10H13N5O4");
        var adduct = AdductIon.GetAdductIon("[M+H]+");
        var precursorMz = adduct.ConvertToMz(formula.Mass);
        var records = Enumerable.Range(0, count).Select(i => new MoleculeMsReference
        {
            ScanID = i,
            Name = $"Adenosine {i}",
            Formula = formula,
            AdductType = adduct,
            PrecursorMz = precursorMz,
            Spectrum = new List<SpectrumPeak> { new SpectrumPeak(precursorMz * (1d + shiftPpm * 1e-6), 100d) },
        }).ToList();
        return new CalibrationLibrary(new NoCandidates(id), new MsRefSearchParameterBase(), TargetOmics.Metabolomics, DataBaseSource.Msp, records);
    }

    private const double SoundShift = 1d;
    private static readonly double OffShift = Math.Max(AnnotationCalibrantCollector.LibraryOffsetPpm, AnnotationCalibrantCollector.LibraryPrecursorOffsetPpm) + 1d;
    private static readonly string Offset = AnnotationCalibrantCollector.LibraryOffsetPpm.ToString("0.0", CultureInfo.InvariantCulture);
    private static readonly string PrecursorOffset = AnnotationCalibrantCollector.LibraryPrecursorOffsetPpm.ToString("0.0", CultureInfo.InvariantCulture);

    // Each record's one fragment is its precursor ion, so the subformula pool and the precursor-ion peaks read alike.
    private static readonly string Refusal = $"median more than {Offset} ppm from zero and precursor-ion peaks more than {PrecursorOffset} ppm from zero";

    private static string Ppm(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    private static readonly int RecordCount = AnnotationCalibrantCollector.MinimumLibraryRecords + 5;

    private static MassRecalibrationProcess Process(params CalibrationLibrary[] libraries) => new MassRecalibrationProcess(new AnnotationCalibrantCollector(libraries));

    // As the Console runs it: every library judged before the files are read.
    private static MassRecalibrationProcess Judged(params CalibrationLibrary[] libraries) {
        var process = Process(libraries);
        process.JudgeAcquiredLibraries();
        return process;
    }

    [TestMethod]
    public void Summarize_NamesEachRefusedAcquiredLibrary() {
        var process = Judged(Library("sound", SoundShift, RecordCount), Library("off", OffShift, RecordCount));

        var summary = MassRecalibrationAudit.Summarize(Array.Empty<AnalysisFileBean>(), process);

        Assert.AreEqual(
            $"0 of 0 file(s) recalibrated (MS1 in 0, MS2 in 0); acquired library off gave no product ions ({Refusal}: its fragments lie {Ppm(OffShift)} ppm from their subformulas and its precursor-ion peaks {Ppm(OffShift)} ppm from their ions' m/z)",
            summary);
        Assert.IsFalse(summary.Contains("sound"), summary);
        Assert.AreEqual("0 of 0 file(s) recalibrated (MS1 in 0, MS2 in 0)", MassRecalibrationAudit.Summarize(Array.Empty<AnalysisFileBean>(), Judged(Library("sound", SoundShift, RecordCount))));
    }

    [TestMethod]
    public void SummarizeAndWrite_JudgeNoLibraryAndReportTheOnesNoFileNeeded() {
        // The GUI writes the audit after its run: a library no file needed is reported as such, and judging it there
        // would hold the window while it is judged.
        var collector = new AnnotationCalibrantCollector(new[] { Library("sound", SoundShift, RecordCount), Library("off", OffShift, RecordCount) });
        var process = new MassRecalibrationProcess(collector);
        var parent = Path.Combine(Path.GetTempPath(), "msdial-recalibration-audit-" + Guid.NewGuid().ToString("N"));
        try {
            var summary = MassRecalibrationAudit.Summarize(Array.Empty<AnalysisFileBean>(), process);
            MassRecalibrationAudit.Write(parent, process);

            Assert.AreEqual("0 of 0 file(s) recalibrated (MS1 in 0, MS2 in 0)", summary, "the library that is off was never judged");
            Assert.AreEqual(0, collector.AssessmentCount, "no library is judged");
            var lines = File.ReadAllLines(Path.Combine(parent, MassRecalibrationAudit.FolderName, AnnotationMassAccuracyReport.AcquiredLibrariesFileName));
            Assert.AreEqual(3, lines.Length);
            var count = RecordCount.ToString(CultureInfo.InvariantCulture);
            CollectionAssert.AreEqual(new[] { "sound", "Msp", count, "0", "0", "0", "0", "", "", "0", "", "Not judged", AcquiredLibraryAccuracy.NotNeededReason }, lines[1].Split('\t'));
            Assert.AreEqual(AcquiredLibraryAccuracy.NotNeededReason, lines[2].Split('\t')[12]);
        }
        finally {
            if (Directory.Exists(parent)) {
                Directory.Delete(parent, recursive: true);
            }
        }
    }

    [TestMethod]
    public void Summarize_NamesALibraryWhoseJudgingFailed() {
        var broken = new CalibrationLibrary(new NoCandidates("broken"), new MsRefSearchParameterBase(), TargetOmics.Metabolomics, DataBaseSource.Msp, new BrokenRecords());

        var summary = MassRecalibrationAudit.Summarize(Array.Empty<AnalysisFileBean>(), Judged(broken));

        Assert.AreEqual(
            "0 of 0 file(s) recalibrated (MS1 in 0, MS2 in 0); acquired library broken was not judged (judging it failed (InvalidOperationException: unreadable); its records are taken or refused on their own accuracy alone)",
            summary);
    }

    [TestMethod]
    public void DescribeLibraries_GivesOneLinePerAcquiredLibraryWithItsVerdict() {
        var lines = Process(Library("sound", SoundShift, RecordCount), Library("off", OffShift, RecordCount), Library("small", OffShift, 3)).DescribeLibraries();

        Assert.AreEqual(3, lines.Count);
        Assert.AreEqual(
            $"acquired library sound: {RecordCount} of its {RecordCount} records sampled, {RecordCount} of them accurate; fragments {Ppm(SoundShift)} ppm from their subformulas (median; robust SD 0.00 ppm, {RecordCount} fragments of {RecordCount} records), "
            + $"precursor-ion peaks {Ppm(SoundShift)} ppm from their ions' m/z (median of {RecordCount} records): kept (median within {Offset} ppm of zero; precursor-ion peaks within {PrecursorOffset} ppm of zero).",
            lines[0]);
        StringAssert.EndsWith(lines[1], $": refused, its records give no product ions ({Refusal}).");
        StringAssert.EndsWith(lines[2], $": not judged (3 sampled record(s) with a fragment assigned a subformula, fewer than {AnnotationCalibrantCollector.MinimumLibraryRecords}, and 3 with a precursor-ion peak, fewer than {AnnotationCalibrantCollector.MinimumPrecursorPeakRecords}).");
    }

    [TestMethod]
    public void Write_RecordsTheVerdictOnEachAcquiredLibraryAndRemoveEarlierRemovesIt() {
        var parent = Path.Combine(Path.GetTempPath(), "msdial-recalibration-audit-" + Guid.NewGuid().ToString("N"));
        try {
            MassRecalibrationAudit.Write(parent, Judged(Library("sound", SoundShift, RecordCount), Library("off", OffShift, RecordCount)));

            var path = Path.Combine(parent, MassRecalibrationAudit.FolderName, AnnotationMassAccuracyReport.AcquiredLibrariesFileName);
            var lines = File.ReadAllLines(path);
            Assert.AreEqual(
                "Library\tLibrary kind\tLibrary records\tRecords sampled\tRecords assigned\tRecords accurate\tFragments assigned\tMedian (ppm)\tRobust SD (ppm)\tRecords with precursor peak\tPrecursor peak median (ppm)\tVerdict\tReason",
                lines[0]);
            Assert.AreEqual(3, lines.Length);
            var sound = lines[1].Split('\t');
            var off = lines[2].Split('\t');
            var count = RecordCount.ToString(CultureInfo.InvariantCulture);
            CollectionAssert.AreEqual(new[] { "sound", "Msp", count, count, count, count, count, Ppm(SoundShift), "0.00", count, Ppm(SoundShift), "Kept" }, sound.Take(12).ToArray());
            Assert.AreEqual("off", off[0]);
            Assert.AreEqual(Ppm(OffShift), off[7]);
            Assert.AreEqual(Ppm(OffShift), off[10]);
            Assert.AreEqual("Refused", off[11]);
            Assert.AreEqual(Refusal, off[12]);
            Assert.IsTrue(File.ReadAllBytes(path).All(b => b < 0x80), "ASCII only: a UTF-8 file without a BOM is read as another code page by Excel");

            Assert.AreEqual(2, MassRecalibrationAudit.RemoveEarlier(parent), "the models and the libraries");
            Assert.IsFalse(File.Exists(path));
        }
        finally {
            if (Directory.Exists(parent)) {
                Directory.Delete(parent, recursive: true);
            }
        }
    }

    // Records that cannot be read.
    private sealed class BrokenRecords : IReadOnlyList<MoleculeMsReference>
    {
        public MoleculeMsReference this[int index] => throw new InvalidOperationException("unreadable");

        public int Count => 1;

        public IEnumerator<MoleculeMsReference> GetEnumerator() => throw new InvalidOperationException("unreadable");

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class NoCandidates : IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult>
    {
        public NoCandidates(string id) {
            Id = id;
        }

        public string Id { get; }

        public int Priority => 1;

        public string Key => Id;

        public List<MsScanMatchResult> FindCandidates(IAnnotationQuery<MsScanMatchResult> query) => new List<MsScanMatchResult>();

        public MoleculeMsReference Refer(MsScanMatchResult result) => throw new NotSupportedException();

        public MsScanMatchResult SelectTopHit(IEnumerable<MsScanMatchResult> results) => throw new NotSupportedException();

        public List<MsScanMatchResult> FilterByThreshold(IEnumerable<MsScanMatchResult> results) => throw new NotSupportedException();

        public List<MsScanMatchResult> SelectReferenceMatchResults(IEnumerable<MsScanMatchResult> results) => throw new NotSupportedException();

        public bool IsReferenceMatched(MsScanMatchResult result) => throw new NotSupportedException();

        public bool IsAnnotationSuggested(MsScanMatchResult result) => throw new NotSupportedException();
    }
}
