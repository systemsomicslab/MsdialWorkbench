using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.MsdialCore.Export.MbPost.Tests
{
    [TestClass]
    public class MbPostSubmissionSheetBuilderTests
    {
        private string _folder = string.Empty;

        [TestInitialize]
        public void Setup() {
            _folder = Path.Combine(Path.GetTempPath(), "mbpost-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup]
        public void Cleanup() {
            if (Directory.Exists(_folder)) {
                Directory.Delete(_folder, recursive: true);
            }
        }

        private static ParameterBase LipidomicsParameter() {
            var parameter = new ParameterBase();
            parameter.ProjectParam.ProjectFileName = "Plasma_lipids.mdproject";
            parameter.ProjectParam.MachineCategory = MachineCategory.LCMS;
            parameter.ProjectParam.TargetOmics = TargetOmics.Lipidomics;
            parameter.ProjectParam.IonMode = IonMode.Negative;
            parameter.ProjectParam.Ionization = Ionization.ESI;
            parameter.ProjectParam.Instrument = "Thermo Q Exactive Plus";
            parameter.ProjectParam.InstrumentType = "LC-ESI-QFT";
            parameter.ProjectParam.MsdialVersionNumber = "5.5.0";
            return parameter;
        }

        private AnalysisFileBean File(int id, string name, string fileClass, AnalysisFileType type, bool included = true, string extension = ".wiff") {
            var path = Path.Combine(_folder, name + extension);
            System.IO.File.WriteAllText(path, string.Empty);
            return new AnalysisFileBean
            {
                AnalysisFileId = id,
                AnalysisFileName = name,
                AnalysisFilePath = path,
                AnalysisFileClass = fileClass,
                AnalysisFileType = type,
                AnalysisFileIncluded = included,
                AnalysisFileAnalyticalOrder = id + 1,
                AcquisitionType = AcquisitionType.DDA,
            };
        }

        private static MbPostField Field(IEnumerable<MbPostField> fields, string name) => fields.Single(f => f.Name == name);

        [TestMethod]
        public void FillsAnalyticalConditionFromProject() {
            var files = new[] { File(0, "s1", "WT", AnalysisFileType.Sample), };
            var sheet = MbPostSubmissionSheetBuilder.Build(LipidomicsParameter(), files, new MbPostDatabaseInfo[0]);

            var preset = sheet.Presets.Single(p => p.Category == MbPostPresetCategory.AnalyticalCondition);
            Assert.AreEqual("LC-MS", Field(preset.Fields, "methodType").Value);
            Assert.AreEqual("LC_Reversed phase", Field(preset.Fields, "chromatographyType").Value);
            Assert.AreEqual("ESI", Field(preset.Fields, "ionization").Value);
            Assert.AreEqual("Negative", Field(preset.Fields, "polarity").Value);
            Assert.AreEqual("No", Field(preset.Fields, "ionMobility").Value);
            Assert.AreEqual("DDA-high res.", Field(preset.Fields, "instrumentMode").Value);
            Assert.AreEqual("HCD", Field(preset.Fields, "fragmentationMethod").Value);
            Assert.AreEqual("Thermo Q Exactive Plus (LC-ESI-QFT)", Field(preset.Fields, "instrument").Value);
            Assert.AreEqual(MbPostFieldStatus.NeedsInput, Field(preset.Fields, "note").Status);
        }

        [TestMethod]
        public void EveryDropdownValueIsOneOfMbPostsChoices() {
            var files = new[]
            {
                File(0, "s1", "WT", AnalysisFileType.Sample),
                File(1, "qc1", "QC", AnalysisFileType.QC),
                File(2, "b1", "Blank", AnalysisFileType.Blank),
                File(3, "std1", "STD", AnalysisFileType.Standard),
            };
            foreach (var category in new[] { MachineCategory.LCMS, MachineCategory.GCMS, MachineCategory.IMMS, MachineCategory.LCIMMS, MachineCategory.IFMS }) {
                var parameter = LipidomicsParameter();
                parameter.ProjectParam.MachineCategory = category;
                parameter.ProjectParam.Ionization = category == MachineCategory.GCMS ? Ionization.EI : Ionization.ESI;
                var sheet = MbPostSubmissionSheetBuilder.Build(parameter, files, new MbPostDatabaseInfo[0]);
                foreach (var field in sheet.Project.Concat(sheet.Presets.SelectMany(p => p.Fields)).Where(f => f.Choices.Count > 0 && f.Value.Length > 0)) {
                    // "Blank" is found through MB-POST's taxonomy search, not in its short list.
                    if (field.Name == "species") {
                        continue;
                    }
                    CollectionAssert.Contains(field.Choices.ToList(), field.Value, $"{category}: {field.Name}");
                }
            }
        }

        [TestMethod]
        public void MakesOneSamplePresetPerClassAndMapsFileTypesToSampleCategories() {
            var files = new[]
            {
                File(0, "wt1", "WT", AnalysisFileType.Sample),
                File(1, "wt2", "WT", AnalysisFileType.Sample),
                File(2, "ko1", "KO", AnalysisFileType.Sample),
                File(3, "qc1", "QC", AnalysisFileType.QC),
                File(4, "blank1", "Blank", AnalysisFileType.Blank),
            };
            var sheet = MbPostSubmissionSheetBuilder.Build(LipidomicsParameter(), files, new MbPostDatabaseInfo[0]);

            var samples = sheet.Presets.Where(p => p.Category == MbPostPresetCategory.Sample).ToDictionary(p => p.PresetName);
            CollectionAssert.AreEquivalent(new[] { "WT", "KO", "QC", "Blank" }, samples.Keys.ToList());
            Assert.AreEqual("Organism", Field(samples["WT"].Fields, "sampleCategory").Value);
            Assert.AreEqual(MbPostFieldStatus.NeedsInput, Field(samples["WT"].Fields, "species").Status);
            Assert.AreEqual("QC", Field(samples["QC"].Fields, "sampleCategory").Value);
            Assert.AreEqual("Solvent Blank", Field(samples["Blank"].Fields, "sampleCategory").Value);
            Assert.AreEqual("Not applicable", Field(samples["Blank"].Fields, "organTissue").Value);
        }

        [TestMethod]
        public void NumbersSamplesAsBiologicalAndQcAsInjectionReplicates() {
            var files = new[]
            {
                File(0, "wt1", "WT", AnalysisFileType.Sample),
                File(1, "qc1", "QC", AnalysisFileType.QC),
                File(2, "wt2", "WT", AnalysisFileType.Sample),
                File(3, "qc2", "QC", AnalysisFileType.QC),
                File(4, "excluded", "WT", AnalysisFileType.Sample, included: false),
            };
            var sheet = MbPostSubmissionSheetBuilder.Build(LipidomicsParameter(), files, new MbPostDatabaseInfo[0]);

            var byName = sheet.RawFiles.ToDictionary(f => f.AnalysisFileName);
            Assert.AreEqual(4, sheet.RawFiles.Count);
            CollectionAssert.AreEqual(new[] { "excluded" }, sheet.ExcludedFiles.ToList());
            Assert.AreEqual((1, 1, 1), (byName["wt1"].BiologicalReplicate, byName["wt1"].TechnicalReplicate, byName["wt1"].InjectionReplicate));
            Assert.AreEqual((2, 1, 1), (byName["wt2"].BiologicalReplicate, byName["wt2"].TechnicalReplicate, byName["wt2"].InjectionReplicate));
            Assert.AreEqual((1, 1, 2), (byName["qc2"].BiologicalReplicate, byName["qc2"].TechnicalReplicate, byName["qc2"].InjectionReplicate));
        }

        [TestMethod]
        public void ListsWiffScanCompanionsAndWarnsAboutFoldersAndMissingFiles() {
            var wiff = File(0, "s1", "WT", AnalysisFileType.Sample);
            System.IO.File.WriteAllText(wiff.AnalysisFilePath + ".scan", string.Empty);
            var folderPath = Path.Combine(_folder, "s2.d");
            Directory.CreateDirectory(folderPath);
            var folder = new AnalysisFileBean { AnalysisFileId = 1, AnalysisFileName = "s2", AnalysisFilePath = folderPath, AnalysisFileClass = "WT", AnalysisFileIncluded = true, };
            var missing = new AnalysisFileBean { AnalysisFileId = 2, AnalysisFileName = "s3", AnalysisFilePath = Path.Combine(_folder, "nowhere.mzML"), AnalysisFileClass = "WT", AnalysisFileIncluded = true, };

            var sheet = MbPostSubmissionSheetBuilder.Build(LipidomicsParameter(), new[] { wiff, folder, missing }, new MbPostDatabaseInfo[0]);

            var byName = sheet.RawFiles.ToDictionary(f => f.AnalysisFileName);
            CollectionAssert.AreEqual(new[] { wiff.AnalysisFilePath + ".scan" }, byName["s1"].CompanionFiles.ToList());
            var wiff2 = File(3, "s4", "WT", AnalysisFileType.Sample, extension: ".wiff2");
            var wiff2Base = wiff2.AnalysisFilePath.Substring(0, wiff2.AnalysisFilePath.Length - 1);
            System.IO.File.WriteAllText(wiff2Base, string.Empty);
            System.IO.File.WriteAllText(wiff2Base + ".scan", string.Empty);
            var sciexOs = MbPostSubmissionSheetBuilder.Build(LipidomicsParameter(), new[] { wiff2 }, new MbPostDatabaseInfo[0]);
            CollectionAssert.AreEqual(new[] { wiff2Base, wiff2Base + ".scan" }, sciexOs.RawFiles[0].CompanionFiles.ToList());
            Assert.IsTrue(byName["s2"].IsDirectory);
            Assert.IsFalse(byName["s3"].Exists);
            Assert.IsTrue(sheet.Warnings.Any(w => w.Contains("zip")));
            Assert.IsTrue(sheet.Warnings.Any(w => w.Contains("not found")));
            StringAssert.Contains(MbPostSubmissionWriter.ToReplicateTable(sheet), "s2.d.zip");
        }

        [TestMethod]
        public void SoftwareSettingCarriesLibrariesAndTolerances() {
            var databases = new[] { new MbPostDatabaseInfo("MSDIAL_LipidDB", @"C:\lib\Msp20221205.msp", 0.01f, 0.05f), };
            var sheet = MbPostSubmissionSheetBuilder.Build(LipidomicsParameter(), new[] { File(0, "s1", "WT", AnalysisFileType.Sample) }, databases);

            var preset = sheet.Presets.Single(p => p.Category == MbPostPresetCategory.SoftwareSetting);
            Assert.AreEqual("MS-DIAL", Field(preset.Fields, "software").Value);
            Assert.AreEqual("5.5.0", Field(preset.Fields, "softwareVersion").Value);
            Assert.AreEqual("MSDIAL_LipidDB (Msp20221205.msp)", Field(preset.Fields, "database").Value);
            Assert.AreEqual("0.01 Da", Field(preset.Fields, "ms1Tolerance").Value);
            Assert.AreEqual("0.05 Da", Field(preset.Fields, "msmsTolerance").Value);
        }

        [TestMethod]
        public void GcmsUsesGcScanAndNoFragmentation() {
            var parameter = LipidomicsParameter();
            parameter.ProjectParam.MachineCategory = MachineCategory.GCMS;
            parameter.ProjectParam.Ionization = Ionization.EI;
            parameter.ProjectParam.TargetOmics = TargetOmics.Metabolomics;
            var sheet = MbPostSubmissionSheetBuilder.Build(parameter, new[] { File(0, "s1", "WT", AnalysisFileType.Sample) }, new MbPostDatabaseInfo[0]);

            var analytical = sheet.Presets.Single(p => p.Category == MbPostPresetCategory.AnalyticalCondition);
            Assert.AreEqual("GC-MS", Field(analytical.Fields, "methodType").Value);
            Assert.AreEqual("GC", Field(analytical.Fields, "chromatographyType").Value);
            Assert.AreEqual("EI", Field(analytical.Fields, "ionization").Value);
            Assert.AreEqual("Scan", Field(analytical.Fields, "instrumentMode").Value);
            Assert.AreEqual("Not applicable", Field(analytical.Fields, "fragmentationMethod").Value);
            var preparation = sheet.Presets.Single(p => p.Category == MbPostPresetCategory.Preparation);
            Assert.AreEqual(MbPostFieldStatus.NeedsInput, Field(preparation.Fields, "derivatization").Status);
        }

        [TestMethod]
        public void WritesThePageAndTablesWithEscapedValues() {
            var parameter = LipidomicsParameter();
            parameter.ProjectParam.Instrument = "Q<TOF> & co";
            var sheet = MbPostSubmissionSheetBuilder.Build(parameter, new[] { File(0, "s1", "WT", AnalysisFileType.Sample) }, new MbPostDatabaseInfo[0]);

            var html = MbPostSubmissionWriter.WriteAll(sheet, Path.Combine(_folder, "out"), new DateTime(2026, 12, 26, 12, 0, 0));

            var text = System.IO.File.ReadAllText(html);
            StringAssert.Contains(text, "Q&lt;TOF&gt; &amp; co");
            StringAssert.Contains(text, "https://repository.massbank.jp/submit");
            Assert.IsTrue(System.IO.File.Exists(Path.Combine(_folder, "out", MbPostSubmissionWriter.RawFilesFileName)));
            Assert.IsTrue(System.IO.File.Exists(Path.Combine(_folder, "out", MbPostSubmissionWriter.ReplicatesFileName)));
            Assert.IsTrue(System.IO.File.Exists(Path.Combine(_folder, "out", MbPostSubmissionWriter.UploadListFileName)));
        }
    }
}
