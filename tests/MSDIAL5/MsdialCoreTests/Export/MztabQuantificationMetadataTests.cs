using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Export.Tests;

/// <summary>
/// What the metadata section says about the numbers in the abundance columns: the quantification unit, the
/// quantification method and the study variable average function.
/// </summary>
/// <remarks>
/// The unit is taken from the accessor that produced the values. It used to follow the project's export flags,
/// one line per flag, so a file could declare a height, an area and a normalized abundance while every value in
/// it was a height. mzTab-M takes one Parameter per table, and jmzTab-m reports a second line as a duplicate.
/// </remarks>
[TestClass]
public class MztabQuantificationMetadataTests
{
    private const string Height = "[MS, MS:1001843, MS1 feature maximum intensity, ]";
    private const string Area = "[MS, MS:1001844, MS1 feature area, ]";
    private const string Normalized = "[,,Normalised Abundance, ]";

    [DataTestMethod]
    [DataRow("Height", Height)]
    [DataRow("Area", Area)]
    [DataRow("Normalized height", Normalized)]
    [DataRow("Normalized area", Normalized)]
    [DataRow("RT", "[,, abundance (quantity not stated), ]")]
    [DataRow(null, "[,, abundance (quantity not stated), ]")]
    public void EachTableHasOneUnitForTheQuantityTheAccessorRead(string exportType, string expected) {
        // Every flag that used to add a line is on.
        var parameter = new ParameterBase {
            IsHeightMatrixExport = true,
            IsPeakAreaMatrixExport = true,
            IsNormalizedMatrixExport = true,
            IsNormalizeNone = false,
            IsNormalizeIS = true,
        };

        var lines = WriteMtd(parameter, exportType, IonAbundanceUnit.NormalizedByInternalStandardPeakHeight, IonAbundanceUnit.Intensity);

        CollectionAssert.AreEqual(new[] { expected }, Values(lines, "small_molecule-quantification_unit"));
        CollectionAssert.AreEqual(new[] { expected }, Values(lines, "small_molecule_feature-quantification_unit"));
    }

    [TestMethod]
    public void TheNormalizationCommentGoesOnlyWithNormalizedValues() {
        var parameter = new ParameterBase { IsNormalizedMatrixExport = true, IsNormalizeNone = false, IsNormalizeIS = true, };
        const string comment = "COM\tData is normalized by internal standerd SML ID(alighnment ID)";

        var raw = WriteMtd(parameter, "Height", IonAbundanceUnit.NormalizedByInternalStandardPeakHeight);
        var normalized = WriteMtd(parameter, "Normalized height", IonAbundanceUnit.NormalizedByInternalStandardPeakHeight);

        Assert.IsFalse(raw.Any(line => line.StartsWith("COM")), string.Join("\n", raw));
        CollectionAssert.AreEqual(new[] { comment }, normalized.Where(line => line.StartsWith("COM")).ToArray());
    }

    /// <summary>
    /// A SPLASH amount is an amount: pmol is UO:0000042 picomole, not UO:0000066 picomolar. It names the table when
    /// every row is in it, and UO is declared for it.
    /// </summary>
    [DataTestMethod]
    [DataRow(IonAbundanceUnit.pmol, "[UO, UO:0000042, picomole, ]", true)]
    [DataRow(IonAbundanceUnit.fmol, "[UO, UO:0000043, femtomole, ]", true)]
    [DataRow(IonAbundanceUnit.pg, "[UO,UO:0000025,picogram, ]", true)]
    [DataRow(IonAbundanceUnit.ng, "[UO,UO:0000024,nanogram, ]", true)]
    [DataRow(IonAbundanceUnit.pmol_per_microL_plasma, "[,, pmol/microliter plasma, ]", false)]
    [DataRow(IonAbundanceUnit.NormalizedByInternalStandardPeakHeight, Normalized, false)]
    public void ASplashUnitNamesTheTableWhenEveryRowIsInIt(IonAbundanceUnit unit, string expected, bool declaresUo) {
        var parameter = new ParameterBase { IsNormalizedMatrixExport = true, IsNormalizeNone = false, IsNormalizeSplash = true, };

        var normalized = WriteMtd(parameter, "Normalized height", unit, unit);
        var raw = WriteMtd(parameter, "Height", unit, unit);

        CollectionAssert.AreEqual(new[] { expected }, Values(normalized, "small_molecule-quantification_unit"));
        CollectionAssert.AreEqual(new[] { expected }, Values(normalized, "small_molecule_feature-quantification_unit"));
        CollectionAssert.AreEqual(declaresUo ? new[] { "MS", "UO" } : new[] { "MS" }, CvLabels(normalized));
        // The heights of the same project are heights, and need no UO.
        CollectionAssert.AreEqual(new[] { Height }, Values(raw, "small_molecule-quantification_unit"));
        CollectionAssert.AreEqual(new[] { "MS" }, CvLabels(raw));
    }

    /// <summary>
    /// A row that found no SPLASH standard keeps <see cref="IonAbundanceUnit.Intensity"/>, and its normalized values
    /// are its intensities. Naming the amount for the whole table would be false for that row, so the table is named
    /// as normalized abundance, and the comment says which units the rows hold.
    /// </summary>
    [DataTestMethod]
    [DataRow(IonAbundanceUnit.pmol, "pmol")]
    [DataRow(IonAbundanceUnit.ng, "ng")]
    [DataRow(IonAbundanceUnit.pmol_per_microL_plasma, "pmol/microliter plasma")]
    [DataRow(IonAbundanceUnit.NormalizedByInternalStandardPeakHeight, "peak area scaled by mean IS area / sample IS area")]
    public void ARowWithoutAStandardKeepsTheAmountFromNamingTheTable(IonAbundanceUnit unit, string label) {
        var parameter = new ParameterBase { IsNormalizedMatrixExport = true, IsNormalizeNone = false, IsNormalizeSplash = true, };

        var lines = WriteMtd(parameter, "Normalized area", unit, IonAbundanceUnit.Intensity);

        CollectionAssert.AreEqual(new[] { Normalized }, Values(lines, "small_molecule-quantification_unit"));
        CollectionAssert.AreEqual(new[] { Normalized }, Values(lines, "small_molecule_feature-quantification_unit"));
        CollectionAssert.AreEqual(new[] { "MS" }, CvLabels(lines));
        CollectionAssert.AreEqual(
            new[] { $"COM\tData is normalized by SPLASH internal standards ({label}); features without a standard retain their peak areas" },
            lines.Where(line => line.StartsWith("COM")).ToArray());
    }

    [TestMethod]
    public void TheSplashCommentDescribesHeightScaling() {
        var parameter = new ParameterBase { IsNormalizeNone = false, IsNormalizeSplash = true, };
        var lines = WriteMtd(parameter, "Normalized height", IonAbundanceUnit.NormalizedByInternalStandardPeakHeight);

        CollectionAssert.AreEqual(
            new[] { "COM\tData is normalized by SPLASH internal standards (peak height scaled by mean IS height / sample IS height)" },
            lines.Where(line => line.StartsWith("COM")).ToArray());
    }

    [TestMethod]
    public void TheSplashCommentNamesTheUnitWhenEveryRowIsInIt() {
        var parameter = new ParameterBase { IsNormalizedMatrixExport = true, IsNormalizeNone = false, IsNormalizeSplash = true, };

        var normalized = WriteMtd(parameter, "Normalized height", IonAbundanceUnit.fmol_per_microL_plasma);
        var raw = WriteMtd(parameter, "Height", IonAbundanceUnit.fmol_per_microL_plasma);

        CollectionAssert.AreEqual(
            new[] { "COM\tData is normalized by SPLASH internal standards (fmol/microliter plasma)" },
            normalized.Where(line => line.StartsWith("COM")).ToArray());
        Assert.IsFalse(raw.Any(line => line.StartsWith("COM")), string.Join("\n", raw));
    }

    /// <summary>
    /// The SML and SMF tables write a spot's drift-time rows after it, so their units count as much as the spot's.
    /// </summary>
    [TestMethod]
    public void ADriftTimeRowWithoutAStandardKeepsTheAmountFromNamingTheTable() {
        var parameter = new ParameterBase { IsNormalizedMatrixExport = true, IsNormalizeNone = false, IsNormalizeSplash = true, };
        var spot = new AlignmentSpotProperty {
            MasterAlignmentID = 0,
            IonAbundanceUnit = IonAbundanceUnit.pmol,
            AlignmentDriftSpotFeatures = [
                new AlignmentSpotProperty { MasterAlignmentID = 1, IonAbundanceUnit = IonAbundanceUnit.pmol, },
                new AlignmentSpotProperty { MasterAlignmentID = 2, IonAbundanceUnit = IonAbundanceUnit.Intensity, },
            ],
        };

        var lines = WriteMtd(parameter, "Normalized height", [StatsValue.Average, StatsValue.Stdev,], [spot]);

        CollectionAssert.AreEqual(new[] { Normalized }, Values(lines, "small_molecule-quantification_unit"));
        CollectionAssert.AreEqual(new[] { "MS" }, CvLabels(lines));
    }

    [TestMethod]
    public void TwoAmountUnitsInOneFileAreNotNamedAsEither() {
        var parameter = new ParameterBase { IsNormalizedMatrixExport = true, IsNormalizeNone = false, IsNormalizeSplash = true, };

        var lines = WriteMtd(parameter, "Normalized area", IonAbundanceUnit.pmol, IonAbundanceUnit.fmol);

        CollectionAssert.AreEqual(new[] { Normalized }, Values(lines, "small_molecule-quantification_unit"));
        CollectionAssert.AreEqual(new[] { "MS" }, CvLabels(lines));
    }

    [TestMethod]
    public void UoIsDeclaredOnceWhenIonMobilityHasDeclaredItAlready() {
        var parameter = new ParameterBase { IsNormalizedMatrixExport = true, IsNormalizeNone = false, IsNormalizeSplash = true, };
        parameter.MachineCategory = MachineCategory.IMMS;

        var lines = WriteMtd(parameter, "Normalized height", IonAbundanceUnit.pmol);

        CollectionAssert.AreEqual(new[] { "MS", "UO" }, CvLabels(lines));
    }

    [TestMethod]
    public void TheMethodIsNamedAsPsiMsNamesIt() {
        var lines = WriteMtd(new ParameterBase(), "Height", IonAbundanceUnit.Height);

        CollectionAssert.AreEqual(new[] { "[MS, MS:1002019, label-free raw feature quantitation, ]" }, Values(lines, "quantification_method"));
    }

    /// <summary>
    /// abundance_study_variable is the first statistic the exporter is given, so the mean is declared when that
    /// is the average, between assay_refs and description as the specification orders them. The variation column
    /// holds the standard deviation, for which PSI-MS has no study variable variation function, so none is
    /// declared.
    /// </summary>
    [TestMethod]
    public void EachStudyVariableDeclaresTheMeanAndNoVariationFunction() {
        var lines = WriteMtd(new ParameterBase(), "Height", IonAbundanceUnit.Height);

        var studyVariableLines = lines.Where(line => line.StartsWith("MTD\tstudy_variable[")).ToArray();
        CollectionAssert.AreEqual(new[] {
            "MTD\tstudy_variable[1]\tQC",
            "MTD\tstudy_variable[1]-assay_refs\tassay[1]",
            "MTD\tstudy_variable[1]-average_function\t[MS, MS:1002962, mean, ]",
            "MTD\tstudy_variable[1]-description\tQC",
            "MTD\tstudy_variable[2]\tSample",
            "MTD\tstudy_variable[2]-assay_refs\tassay[2]",
            "MTD\tstudy_variable[2]-average_function\t[MS, MS:1002962, mean, ]",
            "MTD\tstudy_variable[2]-description\tSample",
        }, studyVariableLines);

        var deviationFirst = WriteMtd(new ParameterBase(), "Height", [StatsValue.Stdev, StatsValue.Average], IonAbundanceUnit.Height);
        Assert.IsFalse(deviationFirst.Any(line => line.Contains("-average_function")), "the first column is not a mean");
    }

    [TestMethod]
    public void BothAccessorsSayWhichQuantityTheyRead() {
        var files = new[] { new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "a" } };
        using var store = AlignmentLightPeakStore.CreateTemp();
        store.Initialize(1, files);

        Assert.AreEqual("Area", ((IQuantValueExportType)new LegacyQuantValueAccessor("Area", new ParameterBase())).ExportType);
        Assert.AreEqual("Normalized height", ((IQuantValueExportType)new AlignmentLightQuantValueAccessor("Normalized height", new ParameterBase(), store)).ExportType);
    }

    /// <summary>
    /// Through the exporter, on both of its paths: the in-memory one the graphical application takes, and the
    /// spooled one the Console takes with a file-backed peak store. The project asks for area and normalized
    /// matrices, which used to add their lines to a file of heights.
    /// </summary>
    [DataTestMethod]
    [DataRow("Height", false, Height)]
    [DataRow("Area", false, Area)]
    [DataRow("Height", true, Height)]
    [DataRow("Area", true, Area)]
    [DeploymentItem(@"Resources\Export\Dataset_2025_07_31_12_31_11.mddata", @"Resources\Export")]
    [DeploymentItem(@"Resources\Export\Dataset_2025_07_31_12_31_11_Loaded.msp2", @"Resources\Export")]
    [DeploymentItem(@"Resources\Export\Dataset_2025_07_31_12_31_11_Loaded.msp2.dbs", @"Resources\Export")]
    [DeploymentItem(@"Resources\Export\AlignmentResult_2025_07_31_12_33_06.arf2", @"Resources\Export")]
    [DeploymentItem(@"Resources\Export\AlignmentResult_2025_07_31_12_33_06_PeakProperties.arf", @"Resources\Export")]
    [DeploymentItem(@"Resources\Export\AlignmentResult_2025_07_31_12_33_06.dcl", @"Resources\Export")]
    public async Task AnExportedFileNamesTheQuantityOfItsValuesWhateverTheFlagsSay(string exportType, bool lightStore, string expected) {
        IMsdialDataStorage<ParameterBase> storage;
        using (var streamManager = new DirectoryTreeStreamManager("./Resources/Export")) {
            storage = await MsdialDataStorage.Serializer.LoadAsync(streamManager, "Dataset_2025_07_31_12_31_11.mddata", "", "");
            storage.FixDatasetFolder("./Resources/Export");
        }
        var alignmentFile = storage.AlignmentFiles.Last();
        var container = AlignmentResultContainer.Load(alignmentFile);
        var msdecs = new MSDec.MSDecLoader(alignmentFile.SpectraFilePath, []).LoadMSDecResults();
        var spots = container.AlignmentSpotProperties.ToList();
        storage.Parameter.IsHeightMatrixExport = true;
        storage.Parameter.IsPeakAreaMatrixExport = true;
        storage.Parameter.IsNormalizedMatrixExport = true;

        using var store = lightStore ? AlignmentLightPeakStore.CreateTemp() : null;
        IQuantValueAccessor accessor = new LegacyQuantValueAccessor(exportType, storage.Parameter);
        if (store is not null) {
            store.Initialize(spots.Max(spot => spot.MasterAlignmentID) + 1, storage.AnalysisFiles);
            foreach (var spot in spots) {
                store.WriteSpotPeaks(spot.MasterAlignmentID, spot.AlignedPeakProperties);
            }
            accessor = new AlignmentLightQuantValueAccessor(exportType, storage.Parameter, store);
        }

        using var stream = new MemoryStream();
        new MztabFormatExporter(storage.DataBases, store).MztabFormatExporterCore(
            stream,
            spots,
            msdecs,
            storage.AnalysisFiles,
            new StubMetadataAccessor(storage.DataBaseMapper, storage.Parameter),
            accessor,
            [StatsValue.Average, StatsValue.Stdev,],
            "mztab_test");
        var lines = Encoding.ASCII.GetString(stream.ToArray()).Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

        CollectionAssert.AreEqual(new[] { expected }, Values(lines, "small_molecule-quantification_unit"));
        CollectionAssert.AreEqual(new[] { expected }, Values(lines, "small_molecule_feature-quantification_unit"));
        Assert.IsFalse(lines.Any(line => line.StartsWith("COM")), "no normalization comment on raw values");
        Assert.AreEqual(2, lines.Count(line => line == "MTD\tstudy_variable[1]-average_function\t[MS, MS:1002962, mean, ]"
            || line == "MTD\tstudy_variable[2]-average_function\t[MS, MS:1002962, mean, ]"));
    }

    private static string[] WriteMtd(ParameterBase parameter, string exportType, params IonAbundanceUnit[] spotUnits) {
        return WriteMtd(parameter, exportType, [StatsValue.Average, StatsValue.Stdev,], spotUnits);
    }

    private static string[] WriteMtd(ParameterBase parameter, string exportType, IReadOnlyList<StatsValue> stats, params IonAbundanceUnit[] spotUnits) {
        var spots = spotUnits.Select((unit, id) => new AlignmentSpotProperty { MasterAlignmentID = id, IonAbundanceUnit = unit, }).ToList();
        return WriteMtd(parameter, exportType, stats, spots);
    }

    private static string[] WriteMtd(ParameterBase parameter, string exportType, IReadOnlyList<StatsValue> stats, List<AlignmentSpotProperty> spots) {
        var rawFiles = new Dictionary<int, MztabFormatExporter.RawFileMetadata> {
            [1] = RawFile(1, "QC"),
            [2] = RawFile(2, "Sample"),
        };
        var classes = new Dictionary<int, string> { [1] = "QC", [2] = "Sample", };
        var idConfidence = new Dictionary<int, string> { [1] = "[,, MS-DIAL algorithm matching score, ]", };

        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, Encoding.ASCII, 1024, leaveOpen: true)) {
            new MztabFormatExporter(DataBaseStorage.CreateEmpty()).WriteMtdSection(
                writer, "mztab_test", parameter, spots, rawFiles, classes, idConfidence, [], exportType, stats);
        }
        return Encoding.ASCII.GetString(stream.ToArray()).Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
    }

    private static MztabFormatExporter.RawFileMetadata RawFile(int id, string fileClass) {
        return new MztabFormatExporter.RawFileMetadata {
            Id = id,
            Run = $"ms_run[{id}]",
            FileLocation = $"file://file{id}.mzML",
            Format_cv = "[MS, MS:1000584, mzML format, ]",
            Id_format_cv = "[,, MS-DIAL set Datapoint Number, ]",
            Scan_polarity_cv = "[MS, MS:1000130, positive scan, ]",
            Assay = $"assay[{id}]",
            Assay_ref = $"file{id}",
            AnalysisFileExtention = ".mzML",
            AnalysisClass = fileClass,
            AnalysisFileId = id - 1,
            AnalysisFileAnalyticalOrder = "[MS,MS:4000089,injection sequence label," + id + "]",
            AnalysisBatch = "[MS,MS:4000088,batch label,1]",
        };
    }

    private static string[] Values(string[] lines, string key) {
        return lines.Select(line => line.Split('\t'))
            .Where(fields => fields.Length == 3 && fields[0] == "MTD" && fields[1] == key)
            .Select(fields => fields[2])
            .ToArray();
    }

    private static string[] CvLabels(string[] lines) {
        return Values(lines, "cv[1]-label").Concat(Values(lines, "cv[2]-label")).Concat(Values(lines, "cv[3]-label")).ToArray();
    }
}
