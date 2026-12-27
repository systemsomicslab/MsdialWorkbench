using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using CompMs.Common.Enum;
using CompMs.Common.DataObj.Property;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialGcMsApi.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialImmsCore.DataObj;
using CompMs.MsdialImmsCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.App.Msdial.Model.Setting.Tests;

[TestClass]
public class MethodFileImportTests
{
    [TestMethod]
    public void ExportedTextRestoresCheckedAdductsAndAddsNewOnes() {
        var proton = AdductIon.GetAdductIon("[M+H]+");
        var sodium = AdductIon.GetAdductIon("[M+Na]+");
        var ammonium = AdductIon.GetAdductIon("[M+NH4]+");
        var original = new[] { proton.IsIncluded, sodium.IsIncluded, ammonium.IsIncluded };
        try {
            var model = CreateModel(new MessageBroker());
            var adducts = model.AdductIonSettingModel!;
            proton.IsIncluded = true;
            sodium.IsIncluded = true;
            ammonium.IsIncluded = false;
            var saved = new MsdialLcmsParameter { SearchedAdductIons = new List<AdductIon> { proton, sodium, ammonium } };
            var line = saved.ParametersAsText().Single(value => value.StartsWith("Searched adduct ions:", StringComparison.Ordinal));
            StringAssert.Contains(line, "[M+Na]+");
            Assert.IsFalse(line.Contains("[M+NH4]+"));
            adducts.AdductIons.Remove(sodium);
            sodium.IsIncluded = false;
            ammonium.IsIncluded = true;

            WithTextFile(new[] { line }, model.LoadParameterFile);

            Assert.IsTrue(proton.IsIncluded);
            Assert.IsTrue(sodium.IsIncluded);
            Assert.IsFalse(ammonium.IsIncluded);
            Assert.AreSame(sodium, adducts.AdductIons.Single(ion => ion.AdductIonName == sodium.AdductIonName));
        }
        finally {
            proton.IsIncluded = original[0];
            sodium.IsIncluded = original[1];
            ammonium.IsIncluded = original[2];
        }
    }

    [TestMethod]
    public void EmptyAdductListClearsAllChecks() {
        var model = CreateModel(new MessageBroker());
        var adducts = model.AdductIonSettingModel!;
        var previous = adducts.AdductIons.Select(ion => (Ion: ion, ion.IsIncluded)).ToArray();
        try {
            WithTextFile(new[] { "Searched adduct ions:" }, model.LoadParameterFile);
            Assert.IsTrue(adducts.AdductIons.All(ion => !ion.IsIncluded));
        }
        finally {
            foreach (var entry in previous) {
                entry.Ion.IsIncluded = entry.IsIncluded;
            }
        }
    }

    [TestMethod]
    public void BinaryImportRestoresSavedAdductFlagsAndAddsNewOnes() {
        var proton = AdductIon.GetAdductIon("[M+H]+");
        var sodium = AdductIon.GetAdductIon("[M+Na]+");
        var ammonium = AdductIon.GetAdductIon("[M+NH4]+");
        var original = new[] { proton.IsIncluded, sodium.IsIncluded, ammonium.IsIncluded };
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mdparameter");
        try {
            var model = CreateModel(new MessageBroker());
            var adducts = model.AdductIonSettingModel!;
            proton.IsIncluded = true;
            sodium.IsIncluded = true;
            ammonium.IsIncluded = false;
            var saved = new MsdialLcmsParameter { SearchedAdductIons = new List<AdductIon> { proton, sodium, ammonium } };
            using (var stream = File.Create(path)) {
                new MsdialLcmsDataStorage { MsdialLcmsParameter = saved }.SaveParameterAsync(stream).GetAwaiter().GetResult();
            }
            adducts.AdductIons.Remove(sodium);
            sodium.IsIncluded = false;
            ammonium.IsIncluded = true;

            model.LoadParameterFile(path);

            Assert.IsTrue(proton.IsIncluded);
            Assert.IsTrue(sodium.IsIncluded);
            Assert.IsFalse(ammonium.IsIncluded);
            Assert.AreSame(sodium, adducts.AdductIons.Single(ion => ion.AdductIonName == sodium.AdductIonName));
        }
        finally {
            proton.IsIncluded = original[0];
            sodium.IsIncluded = original[1];
            ammonium.IsIncluded = original[2];
            File.Delete(path);
        }
    }

    [TestMethod]
    public void TextImportUsesCachedAdductsAndUpdatesTheirSelection() {
        var broker = new MessageBroker();
        var model = CreateModel(broker);
        var adducts = model.AdductIonSettingModel!;
        var proton = AdductIon.GetAdductIon("[M+H]+");
        var sodium = AdductIon.GetAdductIon("[M+Na]+");
        var ammonium = AdductIon.GetAdductIon("[M+NH4]+");
        var previous = adducts.AdductIons.Select(ion => (Ion: ion, ion.IsIncluded)).ToArray();
        var sodiumIncluded = sodium.IsIncluded;
        var ammoniumIncluded = ammonium.IsIncluded;
        try {
            using var subscription = broker.Subscribe<MessageRequest>(request => Assert.Fail(request.Content + request.Details));
            WithTextFile(new[] { "Searched adduct ions: [M+H]+,[M+Na]+" }, model.LoadParameterFile);

            Assert.AreSame(proton, adducts.AdductIons.Single(ion => ion.AdductIonName == "[M+H]+"));
            Assert.AreSame(sodium, adducts.AdductIons.Single(ion => ion.AdductIonName == "[M+Na]+"));
            Assert.IsTrue(proton.IsIncluded);
            Assert.IsTrue(sodium.IsIncluded);
            Assert.IsFalse(ammonium.IsIncluded);
            Assert.IsTrue(adducts.TryCommit());
            Assert.AreSame(sodium, model.Storage.Parameter.SearchedAdductIons.Single(ion => ion.AdductIonName == "[M+Na]+"));
        }
        finally {
            foreach (var entry in previous) {
                entry.Ion.IsIncluded = entry.IsIncluded;
            }
            sodium.IsIncluded = sodiumIncluded;
            ammonium.IsIncluded = ammoniumIncluded;
        }
    }

    [TestMethod]
    public void TextImportAppliesReferenceMatchedOnlyAlignment() {
        var broker = new MessageBroker();
        var model = CreateModel(broker);
        var alignment = (AlignmentParameterSettingModel)model.AlignmentParameterSettingModel!;
        using var subscription = broker.Subscribe<MessageRequest>(request => Assert.Fail(request.Content + request.Details));

        WithTextFile(new[] { "Use reference matched peaks only for alignment: True" }, model.LoadParameterFile);

        Assert.IsTrue(alignment.UseRefMatchedPeaksOnly);
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void TextImportAppliesTheTailCleanupWithItsNumbers(bool strengthFirst) {
        var broker = new MessageBroker();
        var model = CreateModel(broker);
        var peak = ((PeakDetectionSettingModel)model.PeakDetectionSettingModel!).PeakPickSettingModel;
        peak.TailingPeakMaxWidthPercent = 77;
        using var subscription = broker.Subscribe<MessageRequest>(request => Assert.Fail(request.Content + request.Details));
        var limits = new[] { "Tailing peak cleanup strength: Strong", "Tailing peak maximum height: 35.5" };

        WithTextFile((strengthFirst ? limits : limits.Reverse()).Append("Remove tailing peak artifacts: True").ToArray(), model.LoadParameterFile);

        Assert.IsTrue(peak.RemoveTailingPeakArtifacts);
        Assert.AreEqual(35.5, peak.TailingPeakMaxHeightPercent);
        Assert.AreEqual(150d, peak.TailingPeakMaxWidthPercent, "The strength of the file replaces the numbers on the screen.");
    }

    [TestMethod]
    public void TextImportAppliesTheLadderCleanupKeysItHasOnly() {
        var broker = new MessageBroker();
        var model = CreateModel(broker);
        var peak = ((PeakDetectionSettingModel)model.PeakDetectionSettingModel!).PeakPickSettingModel;
        using var subscription = broker.Subscribe<MessageRequest>(request => Assert.Fail(request.Content + request.Details));
        peak.LadderNoiseRippleWindow = 60;

        WithTextFile(new[] {
            "Remove ladder noise: True", "Ladder noise minimum ratio to ripples: 1.5", "Ladder noise maximum prominence: 30",
            "Ladder noise minimum ripples: 8", "Remove regular ladders: False", "Regular ladder minimum peaks: 12",
            "Regular ladder maximum spacing variation: 7.5",
        }, model.LoadParameterFile);

        Assert.IsTrue(peak.RemoveLadderNoise);
        Assert.AreEqual(1.5, peak.LadderNoiseMinRippleRatio);
        Assert.AreEqual(30d, peak.LadderNoiseMaxProminencePercent);
        Assert.AreEqual(60, peak.LadderNoiseRippleWindow, "Not in the file.");
        Assert.AreEqual(8, peak.LadderNoiseMinRipples);
        Assert.AreEqual(false, peak.RemoveRegularLadders);
        Assert.AreEqual(12, peak.RegularLadderMinPeaks);
        Assert.AreEqual(7.5, peak.RegularLadderMaxSpacingVariationPercent);
    }

    [TestMethod]
    public void TextImportAppliesTheLadderNoiseKeysOfTheAlignment() {
        var broker = new MessageBroker();
        var model = CreateModel(broker);
        var alignment = (AlignmentParameterSettingModel)model.AlignmentParameterSettingModel!;
        using var subscription = broker.Subscribe<MessageRequest>(request => Assert.Fail(request.Content + request.Details));

        WithTextFile(new[] {
            "Remove ladder noise at alignment: True", "Alignment ladder noise maximum rise: 32.5", "Alignment ladder noise maximum files: 3",
        }, model.LoadParameterFile);

        Assert.IsTrue(alignment.RemoveLadderNoise);
        Assert.AreEqual(32.5, alignment.LadderNoiseMaxRisePercent);
        Assert.AreEqual(3, alignment.LadderNoiseMaxFiles);
        Assert.AreEqual(10, alignment.LadderNoiseMinRows, "Not in the file.");
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void TextImportKeepsTheJoinOfDividedRowsAlthoughItHasNoControl(bool runAlignment) {
        var broker = new MessageBroker();
        var model = CreateModel(broker, includeSecondFile: true);
        model.Storage.Parameter.ProjectParam.ProjectFolderPath = Path.GetTempPath();
        var alignment = (AlignmentParameterSettingModel)model.AlignmentParameterSettingModel!;
        using var subscription = broker.Subscribe<MessageRequest>(request => Assert.Fail(request.Content + request.Details));
        Assert.IsFalse(alignment.JoinDividedRows);

        WithTextFile(new[] { "Join divided rows at alignment: True" }, model.LoadParameterFile);

        Assert.IsTrue(alignment.JoinDividedRows);
        alignment.ShouldRunAlignment = runAlignment;
        Assert.IsTrue(alignment.TryCommit());
        Assert.IsTrue(model.Storage.Parameter.AlignmentBaseParam.JoinDividedRows);
    }

    [TestMethod]
    public void TextImportUpdatesOnlyUsableExplicitSettingsAndReportsTheRest() {
        var broker = new MessageBroker();
        var model = CreateModel(broker);
        var peak = ((PeakDetectionSettingModel)model.PeakDetectionSettingModel!).PeakPickSettingModel;
        peak.MinimumAmplitude = 333;
        peak.SmoothingLevel = 4;
        MessageRequest? message = null;
        using var subscription = broker.Subscribe<MessageRequest>(request => message = request);

        WithTextFile(new[] {
            "Machine category: LCMS",
            "Minimum peak height: 600.0",
            "Minimum peak height: invalid",
            "Automatic RT correction preview only: True",
        }, model.LoadParameterFile);

        Assert.AreEqual(600d, peak.MinimumAmplitude);
        Assert.AreEqual(4, peak.SmoothingLevel);
        Assert.IsNotNull(message);
        Assert.AreEqual(MessageSeverity.Warning, message.Severity);
        StringAssert.Contains(message.Details, "Minimum peak height (line 3)");
        StringAssert.Contains(message.Details, "Automatic RT correction preview only");
    }

    [TestMethod]
    [DataRow("MS1 tolerance for centroid")]
    [DataRow("Mass accuracy")]
    public void CentroidTolerancesCanBeImportedThroughTheLoadCommand(string ms1Key) {
        var broker = new MessageBroker();
        var model = CreateModel(broker);
        var peak = ((PeakDetectionSettingModel)model.PeakDetectionSettingModel!).PeakPickSettingModel;
        using var subscription = broker.Subscribe<MessageRequest>(request => Assert.Fail(request.Content + request.Details));

        WithTextFile(new[] { $"{ms1Key}: 0.02", "MS2 tolerance for centroid: 0.04" }, path => {
            using var openFile = broker.Subscribe<OpenFileRequest>(request => request.Run(path));
            model.LoadParameter();
        });

        Assert.AreEqual(0.02f, peak.CentroidMs1Tolerance);
        Assert.AreEqual(0.04f, peak.CentroidMs2Tolerance);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(99)]
    [DataRow(-1)]
    public void BinaryImportKeepsCurrentAutomaticRtCorrectionReference(int savedReferenceId) {
        var broker = new MessageBroker();
        var model = CreateModel(broker, includeSecondFile: true);
        var alignment = (AlignmentParameterSettingModel)model.AlignmentParameterSettingModel!;
        var correction = alignment.AutomaticRtCorrection;
        correction.Reference = correction.ReferenceChoices.Single(choice => choice.FileId == 1);
        correction.RtBinWidth = 0.3f;
        var saved = new MsdialLcmsParameter();
        saved.AlignmentBaseParam.AutomaticRtCorrection.ReferenceFileId = savedReferenceId;
        saved.AlignmentBaseParam.AutomaticRtCorrection.RtBinWidth = 0.8f;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mdparameter");
        MessageRequest? message = null;
        using var subscription = broker.Subscribe<MessageRequest>(request => message = request);
        try {
            using (var stream = File.Create(path)) {
                new MsdialLcmsDataStorage { MsdialLcmsParameter = saved }.SaveParameterAsync(stream).GetAwaiter().GetResult();
            }
            model.LoadParameterFile(path);
            Assert.AreEqual(1, correction.Reference.FileId);
            Assert.AreEqual(0.8f, correction.RtBinWidth);
            Assert.IsNotNull(message);
            StringAssert.Contains(message.Details, "Automatic RT correction reference file");
            StringAssert.Contains(message.Details, "Isotope tracking settings and reference files");
        }
        finally {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void BinaryImportUpdatesMobilityTypeAndReportsDatasetSpecificSettings() {
        var broker = new MessageBroker();
        var files = new List<AnalysisFileBean> { new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "sample" } };
        var parameter = new MsdialImmsParameter();
        var storage = new MsdialImmsDataStorage { AnalysisFiles = files, MsdialImmsParameter = parameter };
        var model = new MethodSettingModel(ProcessOption.All,
            new AnalysisFileBeanModelCollection(files),
            new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files),
            storage, (_, _, _) => System.Threading.Tasks.Task.CompletedTask,
            new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), broker);
        var saved = new MsdialImmsParameter { IonMobilityType = IonMobilityType.Twims, IsAllCalibrantDataImported = true };
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mdparameter");
        MessageRequest? message = null;
        using var subscription = broker.Subscribe<MessageRequest>(request => message = request);
        try {
            using (var stream = File.Create(path)) {
                new MsdialImmsDataStorage { MsdialImmsParameter = saved }.SaveParameterAsync(stream).GetAwaiter().GetResult();
            }
            model.LoadParameterFile(path);
            Assert.AreEqual(IonMobilityType.Twims, model.MobilitySettingModel!.IonMobilityType);
            Assert.IsNotNull(message);
            StringAssert.Contains(message.Details, "CCS calibration coefficients");
            // Only LC-MS has the isotope label tracking step.
            Assert.IsNull(model.IsotopeTrackSettingModel);
            Assert.IsFalse(message.Details.Contains("Isotope tracking settings and reference files"));
        }
        finally {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void AGcmsMethodFileSetsTheEiSimilarityByTheGcmsKeysAndSkipsTheGenericOnes() {
        var broker = new MessageBroker();
        var model = CreateGcmsModel(broker);
        var ei = ((GcmsAlignmentParameterSettingModel)model.AlignmentParameterSettingModel!).EiEqualityParameter;
        MessageRequest? message = null;
        using var subscription = broker.Subscribe<MessageRequest>(request => message = request);

        // The generic factor follows the GC-MS lines, so a generic line that was read would win. The generic
        // tolerance precedes them, so its message names a value read later.
        WithTextFile(new[] {
            "Spectrum similarity tolerance for alignment: 0.8",
            "EI similarity tolerance for GC-MS alignment: 0.65",
            "EI similarity factor for GC-MS alignment: 0.4",
            "Spectrum similarity factor for alignment: 0.3",
        }, model.LoadParameterFile);

        Assert.AreEqual(0.65f, ei.Tolerance);
        Assert.AreEqual(0.4f, ei.Factor);
        Assert.IsNotNull(message);
        StringAssert.Contains(message.Details, "Spectrum similarity tolerance for alignment (line 1): written by MS-DIAL 5 releases without effect on GC-MS; this file's 'EI similarity tolerance for GC-MS alignment: 0.65' applies instead.");
        StringAssert.Contains(message.Details, "Spectrum similarity factor for alignment (line 4): written by MS-DIAL 5 releases without effect on GC-MS; this file's 'EI similarity factor for GC-MS alignment: 0.4' applies instead.");
        Assert.IsFalse(message.Details.Contains("(line 2)"), message.Details);
        Assert.IsFalse(message.Details.Contains("(line 3)"), message.Details);
    }

    [TestMethod]
    public void AReleasedGcmsParameterFileLeavesTheEiSimilarityAlone() {
        var broker = new MessageBroker();
        var model = CreateGcmsModel(broker);
        var ei = ((GcmsAlignmentParameterSettingModel)model.AlignmentParameterSettingModel!).EiEqualityParameter;
        MessageRequest? message = null;
        using var subscription = broker.Subscribe<MessageRequest>(request => message = request);

        // The alignment lines of a GC-MS parameter export of a release: the EI similarity the user chose is in the
        // MS1 lines.
        WithTextFile(new[] {
            "Spectrum similarity tolerance for alignment: 0.8",
            "Spectrum similarity factor for alignment: 0.3",
            "MS1 tolerance for alignment: 0.7",
            "MS1 factor for alignment: 0.6",
        }, model.LoadParameterFile);

        Assert.AreEqual(MsdialGcmsParameter.DefaultSpectrumSimilarityAlignmentTolerance, ei.Tolerance);
        Assert.AreEqual(new MsdialGcmsParameter().AlignmentBaseParam.SpectrumSimilarityAlignmentFactor, ei.Factor);
        Assert.IsNotNull(message);
        StringAssert.Contains(message.Details, "Spectrum similarity tolerance for alignment (line 1): written by MS-DIAL 5 releases without effect on GC-MS; set 'EI similarity tolerance for GC-MS alignment' instead.");
        StringAssert.Contains(message.Details, "Spectrum similarity factor for alignment (line 2): written by MS-DIAL 5 releases without effect on GC-MS; set 'EI similarity factor for GC-MS alignment' instead.");
        StringAssert.Contains(message.Details, "MS1 tolerance for alignment (line 3): MS-DIAL 5 releases used it as the GC-MS EI similarity threshold; set 'EI similarity tolerance for GC-MS alignment' instead.");
        StringAssert.Contains(message.Details, "MS1 factor for alignment (line 4): MS-DIAL 5 releases used it as the GC-MS EI similarity weight; set 'EI similarity factor for GC-MS alignment' instead.");
        Assert.IsFalse(message.Details.Contains("unavailable or read-only"), message.Details);
    }

    [TestMethod]
    public void AGcmsParameterExportSetsTheEiSimilarity() {
        var broker = new MessageBroker();
        var model = CreateGcmsModel(broker);
        var ei = ((GcmsAlignmentParameterSettingModel)model.AlignmentParameterSettingModel!).EiEqualityParameter;
        var saved = new MsdialGcmsParameter();
        saved.AlignmentBaseParam.SpectrumSimilarityAlignmentTolerance = 0.65f;
        saved.AlignmentBaseParam.SpectrumSimilarityAlignmentFactor = 0.4f;
        MessageRequest? message = null;
        using var subscription = broker.Subscribe<MessageRequest>(request => message = request);

        WithTextFile(saved.ParametersAsText().ToArray(), model.LoadParameterFile);

        Assert.AreEqual(0.65f, ei.Tolerance);
        Assert.AreEqual(0.4f, ei.Factor);
        var details = message?.Details ?? string.Empty;
        Assert.IsFalse(details.Contains("Spectrum similarity"), details);
        // The export also writes the MS1 alignment lines; their message names the GC-MS keys the file sets.
        Assert.IsFalse(details.Contains("set 'EI similarity"), details);
        StringAssert.Contains(details, "MS-DIAL 5 releases used it as the GC-MS EI similarity threshold; this file's 'EI similarity tolerance for GC-MS alignment: 0.65' applies instead.");
        StringAssert.Contains(details, "MS-DIAL 5 releases used it as the GC-MS EI similarity weight; this file's 'EI similarity factor for GC-MS alignment: 0.4' applies instead.");
    }

    /// <summary>The file has one factor for both alignment indexes, as the project does.</summary>
    [DataTestMethod]
    [DataRow("RT")]
    [DataRow("RI")]
    public void AGcmsMethodFileSetsTheRetentionFactorOfEitherAlignmentIndex(string index) {
        var model = CreateGcmsModel(new MessageBroker());
        var alignment = (GcmsAlignmentParameterSettingModel)model.AlignmentParameterSettingModel!;

        WithTextFile(new[] { "Alignment index type: " + index, "Retention time factor for alignment: 0.7" }, model.LoadParameterFile);

        Assert.AreEqual(index, alignment.IndexType.ToString());
        Assert.IsTrue(alignment.TryCommit());
        Assert.AreEqual(0.7f, model.Storage.Parameter.RetentionTimeAlignmentFactor);
    }

    [TestMethod]
    public void AMethodFileForAnotherModeDoesNotPartlyChangeTheScreen() {
        var broker = new MessageBroker();
        var model = CreateModel(broker);
        var peak = ((PeakDetectionSettingModel)model.PeakDetectionSettingModel!).PeakPickSettingModel;
        peak.MinimumAmplitude = 333;
        MessageRequest? message = null;
        using var subscription = broker.Subscribe<MessageRequest>(request => message = request);

        WithTextFile(new[] { "Minimum peak height: 600", "Machine category: GCMS" }, model.LoadParameterFile);

        Assert.AreEqual(333d, peak.MinimumAmplitude);
        Assert.IsNotNull(message);
        Assert.AreEqual(MessageSeverity.Error, message.Severity);
        StringAssert.Contains(message.Content, "GCMS");
    }

    /// <summary>
    /// A file that switches the correction on without a maximum runs with 6 anchors, as in the Console,
    /// whatever the box showed: 12 in a new project. Any other file changes the box only by naming it.
    /// </summary>
    [TestMethod]
    [DataRow(12, 6, "Execute automatic RT correction for alignment: True")]
    [DataRow(9, 6, "Execute automatic RT correction for alignment: True", "Automatic RT correction minimum anchors: 4")]
    [DataRow(12, 6, "Execute automatic RT correction for alignment: True", "Automatic RT correction maximum anchors:")]
    [DataRow(12, 6, "Execute automatic RT correction for alignment: True", "Automatic RT correction maximum anchors: many")]
    [DataRow(12, 9, "Execute automatic RT correction for alignment: True", "Automatic RT correction maximum anchors: 9")]
    [DataRow(12, 9, "Automatic RT correction maximum anchors: 9", "Execute automatic RT correction for alignment: True")]
    [DataRow(12, 9, "Automatic RT correction maximum anchors: 9")]
    [DataRow(12, 12, "Execute automatic RT correction for alignment: False")]
    [DataRow(12, 12, "Execute automatic RT correction for alignment: True", "Execute automatic RT correction for alignment: False")]
    [DataRow(12, 12, "Automatic RT correction minimum anchors: 4")]
    [DataRow(12, 12, "Minimum peak height: 600")]
    [DataRow(6, 6, "Execute automatic RT correction for alignment: True")]
    public void TextImportThatSwitchesTheCorrectionOnRunsAsInTheConsole(int shown, int expected, params string[] lines) {
        var broker = new MessageBroker();
        var details = string.Empty;
        using var subscription = broker.Subscribe<MessageRequest>(request => details += request.Details);
        var model = CreateModel(broker);
        var correction = ((AlignmentParameterSettingModel)model.AlignmentParameterSettingModel!).AutomaticRtCorrection;
        correction.MaximumAnchorCount = shown;
        var others = Others(correction);

        WithTextFile(lines, model.LoadParameterFile);

        Assert.AreEqual(expected, correction.MaximumAnchorCount);
        var isNumberNamed = lines.Any(line => line.EndsWith("anchors: 9", StringComparison.Ordinal));
        Assert.AreEqual(shown != expected && !isNumberNamed, details.Contains($"the {shown} shown was not kept"), details);
        if (!lines.Any(line => line.StartsWith("Automatic RT correction minimum", StringComparison.Ordinal))) {
            CollectionAssert.AreEqual(others, Others(correction), "no other setting of the correction changes");
        }

        static object?[] Others(AutomaticRtCorrectionSettingModel correction) {
            var values = correction.ToParameter();
            return values.GetType().GetProperties()
                .Where(property => property.Name is not (nameof(values.Execute) or nameof(values.MaximumAnchorCount)))
                .Select(property => property.GetValue(values)).ToArray();
        }
    }

    private static MethodSettingModel CreateModel(IMessageBroker broker, bool includeSecondFile = false) {
        var files = new List<AnalysisFileBean> { new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "sample" } };
        if (includeSecondFile) {
            files.Add(new AnalysisFileBean { AnalysisFileId = 1, AnalysisFileName = "second sample" });
        }
        var parameter = new MsdialLcmsParameter();
        var storage = new MsdialLcmsDataStorage { AnalysisFiles = files, MsdialLcmsParameter = parameter };
        return new MethodSettingModel(ProcessOption.All,
            new AnalysisFileBeanModelCollection(files),
            new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files),
            storage, (_, _, _) => System.Threading.Tasks.Task.CompletedTask,
            new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), broker);
    }

    private static MethodSettingModel CreateGcmsModel(IMessageBroker broker) {
        var files = new List<AnalysisFileBean> {
            new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "sample" },
            new AnalysisFileBean { AnalysisFileId = 1, AnalysisFileName = "second sample" },
        };
        var parameter = new MsdialGcmsParameter();
        parameter.ProjectParam.ProjectFolderPath = Path.GetTempPath();
        var storage = new MsdialGcmsDataStorage { AnalysisFiles = files, MsdialGcmsParameter = parameter };
        return new MethodSettingModel(ProcessOption.All,
            new AnalysisFileBeanModelCollection(files),
            new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files),
            storage, (_, _, _) => System.Threading.Tasks.Task.CompletedTask,
            new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), broker);
    }

    private static void WithTextFile(string[] lines, Action<string> use) {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".txt");
        try {
            File.WriteAllLines(path, lines);
            use(path);
        }
        finally {
            File.Delete(path);
        }
    }
}
