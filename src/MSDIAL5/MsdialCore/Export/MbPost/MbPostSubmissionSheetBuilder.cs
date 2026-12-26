using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CompMs.MsdialCore.Export.MbPost
{
    /// <summary>
    /// Fills the MB-POST submission forms from an MS-DIAL project.
    /// </summary>
    /// <remarks>
    /// The names, labels, required marks and dropdown choices follow MB-POST's own form definition
    /// (GET https://repository.massbank.jp/api/input-items, read 2026-12-26). A dropdown value is the choice's label exactly as MB-POST shows it,
    /// so it can be picked as it is. MB-POST has no submission API for this, so the sheet is for a person to enter in the browser.
    /// </remarks>
    public static class MbPostSubmissionSheetBuilder
    {
        public const string RepositoryUrl = "https://repository.massbank.jp";
        public const string SubmitUrl = "https://repository.massbank.jp/submit";
        public const string DemoUrl = "https://rep-demo.massbank.jp";
        public const string ManualUrl = "https://mb-post.github.io/docs/manual_en.html";

        internal static readonly string[] SampleCategoryChoices = { "Organism", "Medium", "Food", "Environment", "Microbiome", "QC", "STD", "Solvent Blank", "Sample Preparation Blank", };
        internal static readonly string[] YesNoChoices = { "Yes", "No", };
        internal static readonly string[] SpeciesChoices = { "Arabidopsis thaliana (Mouse-ear cress)", "Caenorhabditis elegans", "Drosophila melanogaster (Fruit fly)", "Escherichia coli", "Homo sapiens (Human)", "Mus musculus (Mouse)", "Rattus rattus (Black rat)", "Saccharomyces cerevisiae (Baker's yeast)", "Schizosaccharomyces pombe (Fission yeast)", };
        internal static readonly string[] SampleTypeChoices = { "Tissue", "Cell line", "Primary cell", "Body fluid", "Not applicable", };
        internal static readonly string[] OrganTissueChoices = { "Plasma", "Serum", "Urine", "Saliva", "Feces", "Milk", "CSF", "Not applicable", };
        internal static readonly string[] CompoundsMeasuredChoices = { "Metabolome", "Lipidome", "Metabolome and Lipidome", "Volatilome", "Metallome", };
        internal static readonly string[] MethodTypeChoices = { "LC-MS", "GC-MS", "CE-MS", "IC-MS", "SFC-MS", "Infusion", "Flow injection", "NMR", "MALDI-MS", "MS-Imaging", };
        internal static readonly string[] ChromatographyTypeChoices = { "LC_Reversed phase", "LC_HILIC", "LC_Normal phase", "GC", "CE", "IC_Anion exchage mode", "IC_Cation exchage mode", "SFC_Reversed phase", "SFC_Normal phase", };
        internal static readonly string[] IonizationChoices = { "ESI", "APCI", "EI", "CI", "MALDI", };
        internal static readonly string[] PolarityChoices = { "Positive", "Negative", "Positive and Negative", };
        internal static readonly string[] InstrumentModeChoices = { "DDA-high res.", "DDA-low res.", "Scan", "DIA", "SIM", "SRM", };
        internal static readonly string[] FragmentationMethodChoices = { "CID", "HCD", "OAD", "EAD", "Not applicable", };
        internal static readonly string[] PurposeChoices = { "Qualification", "Absolute quantification", "Relative quantification", };
        internal static readonly string[] SoftwareChoices = { "MS-DIAL", "Compound Discoverer", };
        internal static readonly string[] AnnouncementChoices = { "Unfixed", "Now", };

        private const string PreparationPresetName = "Preparation";
        private const string SoftwarePresetName = "MS-DIAL";

        /// <summary>The libraries of the project's annotation settings, with the tolerances they search with.</summary>
        public static IReadOnlyList<MbPostDatabaseInfo> DatabasesOf(DataBaseStorage? storage) {
            var result = new List<MbPostDatabaseInfo>();
            if (storage is null) {
                return result;
            }
            foreach (var db in storage.MetabolomicsDataBases) {
                result.Add(Info(db.DataBaseID, db.DataBase.DataBaseSourceFilePath, db.Pairs.Select(p => p.AnnotationQueryFactory)));
            }
            foreach (var db in storage.EadLipidomicsDatabases) {
                result.Add(Info(db.DataBaseID, string.Empty, db.Pairs.Select(p => p.AnnotationQueryFactory)));
            }
            foreach (var db in storage.ProteomicsDataBases) {
                result.Add(Info(db.DataBaseID, string.Empty, db.Pairs.Select(p => p.AnnotationQueryFactory)));
            }
            return result;

            static MbPostDatabaseInfo Info(string id, string path, IEnumerable<Algorithm.Annotation.IAnnotationQueryFactory<Common.DataObj.Result.MsScanMatchResult>> factories) {
                var parameter = factories.Select(f => f.PrepareParameter()).FirstOrDefault();
                return new MbPostDatabaseInfo(id, path, parameter?.Ms1Tolerance, parameter?.Ms2Tolerance);
            }
        }

        public static MbPostSubmissionSheet Build(ParameterBase parameter, IReadOnlyList<AnalysisFileBean> files, IReadOnlyList<MbPostDatabaseInfo> databases) {
            if (parameter is null) {
                throw new ArgumentNullException(nameof(parameter));
            }
            files ??= new AnalysisFileBean[0];
            databases ??= new MbPostDatabaseInfo[0];
            var project = parameter.ProjectParam;
            var warnings = new List<string>();

            var included = files.Where(f => f.AnalysisFileIncluded).OrderBy(f => f.AnalysisFileAnalyticalOrder).ThenBy(f => f.AnalysisFileId).ToList();
            var excluded = files.Where(f => !f.AnalysisFileIncluded).Select(f => f.AnalysisFileName).ToList();
            if (included.Count == 0) {
                warnings.Add("No sample is included in the project, so no raw data file is listed. MB-POST needs at least one raw data file.");
            }

            var projectName = Path.GetFileNameWithoutExtension(project.ProjectFileName);
            if (string.IsNullOrEmpty(projectName)) {
                projectName = "MS-DIAL project";
            }

            // Sample presets: one per class and file type, which is how MS-DIAL groups samples.
            var sampleGroups = included
                .GroupBy(f => (Class: f.AnalysisFileClass ?? string.Empty, Type: f.AnalysisFileType))
                .ToList();
            var classesWithSeveralTypes = new HashSet<string>(sampleGroups.GroupBy(g => g.Key.Class).Where(g => g.Count() > 1).Select(g => g.Key));
            string SamplePresetName((string Class, AnalysisFileType Type) key) {
                var name = string.IsNullOrWhiteSpace(key.Class) ? key.Type.ToString() : key.Class;
                return classesWithSeveralTypes.Contains(key.Class) ? $"{name} ({key.Type})" : name;
            }

            // Analytical condition presets: one per acquisition type the files were measured with.
            var acquisitionGroups = included.Select(f => f.AcquisitionType).Distinct().OrderBy(a => a).ToList();
            if (acquisitionGroups.Count == 0) {
                acquisitionGroups.Add(AcquisitionType.None);
            }
            string AnalyticalPresetName(AcquisitionType acquisition) => AnalyticalConditionName(project, acquisition);

            var presets = new List<MbPostPreset>();
            foreach (var group in sampleGroups) {
                presets.Add(BuildSamplePreset(SamplePresetName(group.Key), group.Key.Type, group.Key.Class, group.Count()));
            }
            presets.Add(BuildPreparationPreset(project));
            foreach (var acquisition in acquisitionGroups) {
                presets.Add(BuildAnalyticalConditionPreset(parameter, acquisition, databases, AnalyticalPresetName(acquisition)));
            }
            presets.Add(BuildSoftwareSettingPreset(parameter, databases));

            var rawFiles = new List<MbPostRawFile>();
            var replicateCounters = new Dictionary<(string, AnalysisFileType), int>();
            foreach (var file in included) {
                var key = (file.AnalysisFileClass ?? string.Empty, file.AnalysisFileType);
                replicateCounters.TryGetValue(key, out var count);
                replicateCounters[key] = ++count;
                // Samples of a class are taken as different individuals (biological replicates);
                // a QC pool, a standard or a blank measured again and again is one container injected again (injection replicates).
                var isSample = file.AnalysisFileType == AnalysisFileType.Sample;
                var path = file.AnalysisFilePath ?? string.Empty;
                var isDirectory = !string.IsNullOrEmpty(path) && Directory.Exists(path);
                var exists = isDirectory || (!string.IsNullOrEmpty(path) && File.Exists(path));
                rawFiles.Add(new MbPostRawFile(
                    file.AnalysisFileName,
                    path,
                    exists,
                    isDirectory,
                    CompanionFilesOf(path),
                    file.AnalysisFileClass ?? string.Empty,
                    file.AnalysisFileType.ToString(),
                    file.AnalysisFileAnalyticalOrder,
                    SamplePresetName(key),
                    PreparationPresetName,
                    AnalyticalPresetName(file.AcquisitionType),
                    SoftwarePresetName,
                    isSample ? count : 1,
                    1,
                    isSample ? 1 : count));
            }

            var missing = rawFiles.Where(f => !f.Exists).ToList();
            if (missing.Count > 0) {
                warnings.Add($"{missing.Count} raw data file(s) are not found where the project expects them, e.g. {missing[0].Path}. Find them before uploading.");
            }
            var folders = rawFiles.Where(f => f.IsDirectory).ToList();
            if (folders.Count > 0) {
                warnings.Add($"{folders.Count} raw data file(s) are folders (e.g. {Path.GetFileName(folders[0].Path)}). MB-POST cannot upload a folder: zip each one and upload the zip file.");
            }
            if (rawFiles.Any(f => f.CompanionFiles.Count > 0)) {
                warnings.Add("Some raw data files need a companion file (e.g. SCIEX .wiff.scan). Upload the companion files with them; they are listed in the raw data table.");
            }
            if (rawFiles.Any(f => f.Path.EndsWith(".abf", StringComparison.OrdinalIgnoreCase) || f.Path.EndsWith(".ibf", StringComparison.OrdinalIgnoreCase))) {
                warnings.Add("Some files are in the ABF/IBF format converted for MS-DIAL. Upload the original vendor raw data files instead.");
            }

            var fields = BuildProjectFields(parameter, included, projectName);
            return new MbPostSubmissionSheet(projectName, fields, presets, rawFiles, excluded, warnings);
        }

        private static List<MbPostField> BuildProjectFields(ParameterBase parameter, IReadOnlyList<AnalysisFileBean> files, string projectName) {
            var project = parameter.ProjectParam;
            var classes = files.Select(f => f.AnalysisFileClass).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().ToList();
            var omics = project.TargetOmics switch
            {
                TargetOmics.Lipidomics => "lipidomics",
                TargetOmics.Proteomics => "proteomics",
                _ => "metabolomics",
            };
            var method = MethodTypeOf(project.MachineCategory);
            var sampleCount = files.Count(f => f.AnalysisFileType == AnalysisFileType.Sample);
            var description = $"Untargeted {omics} data acquired by {method} ({IonizationLabel(project)}, {PolarityLabel(project.IonMode).ToLowerInvariant()} ion mode)"
                + $": {files.Count} raw data files ({sampleCount} samples"
                + (classes.Count > 0 ? $" in {classes.Count} classes: {string.Join(", ", classes)}" : string.Empty)
                + $"), processed with MS-DIAL. [Describe the study design and samples here.]";
            var keywords = new List<string> { omics, method, "MS-DIAL" };
            if (!string.IsNullOrWhiteSpace(project.InstrumentType)) {
                keywords.Add(project.InstrumentType);
            }

            var authorsNote = string.IsNullOrWhiteSpace(project.Authors) ? "Name of the PI." : $"Name of the PI. Authors in the project properties: {project.Authors}";
            return new List<MbPostField>
            {
                new MbPostField("title", "Title", true, projectName, MbPostFieldStatus.Suggested, "The project file name; give a title that describes the dataset."),
                new MbPostField("description", "Description", true, description, MbPostFieldStatus.Suggested, "A draft from the project; complete the bracketed part."),
                new MbPostField("keywords", "Keywords", true, string.Join(", ", keywords), MbPostFieldStatus.Suggested, "Comma-separated; add the organism, tissue and topic."),
                new MbPostField("announcement", "Announcement", false, "Unfixed", MbPostFieldStatus.Suggested, "MB-POST recommends Unfixed for data of a paper under review; a published project can no longer be changed.", AnnouncementChoices),
                new MbPostField("principalInvestigator", "Principal investigator", true, string.Empty, MbPostFieldStatus.NeedsInput, authorsNote),
                new MbPostField("affiliation", "Affiliation", true, string.Empty, MbPostFieldStatus.NeedsInput, "Affiliation of the PI."),
                new MbPostField("pubmedId", "Publication", false, string.Empty, MbPostFieldStatus.Optional, "PubMed ID or DOI; can be added later from Mypage."),
                new MbPostField("note", "Note", false, string.Empty, MbPostFieldStatus.Optional),
            };
        }

        private static MbPostPreset BuildSamplePreset(string presetName, AnalysisFileType type, string fileClass, int fileCount) {
            var isOrganism = type == AnalysisFileType.Sample || type == AnalysisFileType.QC;
            var fields = new List<MbPostField>
            {
                new MbPostField("presetName", "Preset name", true, presetName, MbPostFieldStatus.FromProject, $"The class of {fileCount} file(s) in MS-DIAL ({type})."),
                new MbPostField("bioSample", "BioSample", false, string.Empty, MbPostFieldStatus.Optional, "BioSample accession (SAMD/SAMN/SAMEA), if registered."),
            };
            switch (type) {
                case AnalysisFileType.QC:
                    fields.Add(new MbPostField("sampleCategory", "Sample category", true, "QC", MbPostFieldStatus.FromProject, "The file type is QC.", SampleCategoryChoices));
                    break;
                case AnalysisFileType.Standard:
                    fields.Add(new MbPostField("sampleCategory", "Sample category", true, "STD", MbPostFieldStatus.FromProject, "The file type is Standard.", SampleCategoryChoices));
                    break;
                case AnalysisFileType.Blank:
                    fields.Add(new MbPostField("sampleCategory", "Sample category", true, "Solvent Blank", MbPostFieldStatus.Suggested, "The file type is Blank: Solvent Blank, or Sample Preparation Blank if it went through the extraction.", SampleCategoryChoices));
                    break;
                default:
                    fields.Add(new MbPostField("sampleCategory", "Sample category", true, "Organism", MbPostFieldStatus.Suggested, "Organism for biological samples; otherwise Medium, Food, Environment or Microbiome.", SampleCategoryChoices));
                    break;
            }
            fields.Add(new MbPostField("environmentalMicroorganism", "Is your sample an environmental microorganism?", true, "No", MbPostFieldStatus.Suggested, string.Empty, YesNoChoices));
            if (isOrganism) {
                fields.Add(new MbPostField("species", "Species", true, string.Empty, MbPostFieldStatus.NeedsInput, "MB-POST needs the organism to accept the project. Pick from the list or search the whole taxonomy with \"Looking for more items\".", SpeciesChoices));
                fields.Add(new MbPostField("sampleType", "Sample type", true, string.Empty, MbPostFieldStatus.NeedsInput, "Required when the sample category is Organism.", SampleTypeChoices));
                fields.Add(new MbPostField("organTissue", "Organ / Tissue", true, string.Empty, MbPostFieldStatus.NeedsInput, "A body fluid from the list (Plasma, Serum, ...), an organ such as Liver, or Not applicable.", OrganTissueChoices));
                fields.Add(new MbPostField("cellType", "Cell type", false, string.Empty, MbPostFieldStatus.Optional, "e.g. Epithelial cell"));
                fields.Add(new MbPostField("cellLine", "Cell line", false, string.Empty, MbPostFieldStatus.Optional, "e.g. HeLa cell"));
                fields.Add(new MbPostField("diseaseClass", "Disease class", false, string.Empty, MbPostFieldStatus.Optional));
                fields.Add(new MbPostField("disease", "Disease", false, string.Empty, MbPostFieldStatus.Optional));
            }
            else {
                fields.Add(new MbPostField("species", "Species", true, "Blank", MbPostFieldStatus.Suggested, "MB-POST's examples give \"Blank\" for a blank; search it with \"Looking for more items\".", SpeciesChoices));
                fields.Add(new MbPostField("sampleType", "Sample type", true, "Not applicable", MbPostFieldStatus.Suggested, "Only needed for Organism.", SampleTypeChoices));
                fields.Add(new MbPostField("organTissue", "Organ / Tissue", true, "Not applicable", MbPostFieldStatus.Suggested, "Only needed for Organism.", OrganTissueChoices));
            }
            var description = type == AnalysisFileType.Sample && !string.IsNullOrWhiteSpace(fileClass) ? fileClass : string.Empty;
            fields.Add(new MbPostField("additionalDescription", "Additional description", false, description, description.Length > 0 ? MbPostFieldStatus.Suggested : MbPostFieldStatus.Optional,
                "What tells these files apart from the other Sample presets (genotype, treatment, ...)."));
            fields.Add(new MbPostField("note", "Note", false, string.Empty, MbPostFieldStatus.Optional));
            return new MbPostPreset(MbPostPresetCategory.Sample, presetName, fields);
        }

        private static MbPostPreset BuildPreparationPreset(ProjectBaseParameter project) {
            var compounds = project.TargetOmics == TargetOmics.Lipidomics ? "Lipidome" : "Metabolome";
            var isGc = project.MachineCategory == MachineCategory.GCMS;
            var fields = new List<MbPostField>
            {
                new MbPostField("presetName", "Preset name", true, PreparationPresetName, MbPostFieldStatus.Suggested, "Name it after the extraction method."),
                new MbPostField("compoundsMeasured", "Compounds measured", true, compounds, MbPostFieldStatus.Suggested, $"The project targets {project.TargetOmics}.", CompoundsMeasuredChoices),
                new MbPostField("sampleAmount", "Sample amount", false, string.Empty, MbPostFieldStatus.Optional, "e.g. 10 uL plasma, 1 mg tissue"),
                new MbPostField("purifiedFractionation", "Purified fractionation", true, string.Empty, MbPostFieldStatus.NeedsInput, "Extraction solvent and solid phase, or \"none\"."),
                new MbPostField("derivatization", "Derivatization", true, isGc ? string.Empty : "none", isGc ? MbPostFieldStatus.NeedsInput : MbPostFieldStatus.Suggested,
                    isGc ? "e.g. Oximation with methoxyamine and trimethylsilylation with MSTFA." : "Reagents used, or \"none\"."),
                new MbPostField("internalStandard", "Internal standard", true, string.Empty, MbPostFieldStatus.NeedsInput, "Internal standards added (e.g. EquiSPLASH), or \"none\"."),
                new MbPostField("note", "Note", false, string.Empty, MbPostFieldStatus.Optional),
            };
            return new MbPostPreset(MbPostPresetCategory.Preparation, PreparationPresetName, fields);
        }

        private static MbPostPreset BuildAnalyticalConditionPreset(ParameterBase parameter, AcquisitionType acquisition, IReadOnlyList<MbPostDatabaseInfo> databases, string presetName) {
            var project = parameter.ProjectParam;
            var category = project.MachineCategory;
            var isGc = category == MachineCategory.GCMS;
            var methodType = MethodTypeOf(category);
            var methodStatus = category == MachineCategory.IMMS || category == MachineCategory.IFMS ? MbPostFieldStatus.Suggested : MbPostFieldStatus.FromProject;

            MbPostField chromatography;
            if (isGc) {
                chromatography = new MbPostField("chromatographyType", "Chromatography type", true, "GC", MbPostFieldStatus.FromProject, "GC-MS project.", ChromatographyTypeChoices);
            }
            else if (category == MachineCategory.LCMS || category == MachineCategory.LCIMMS) {
                var lipid = project.TargetOmics == TargetOmics.Lipidomics;
                chromatography = new MbPostField("chromatographyType", "Chromatography type", true, lipid ? "LC_Reversed phase" : string.Empty, lipid ? MbPostFieldStatus.Suggested : MbPostFieldStatus.NeedsInput,
                    lipid ? "Lipidomics usually uses reversed phase; change it if not." : "Reversed phase, HILIC or normal phase.", ChromatographyTypeChoices);
            }
            else {
                chromatography = new MbPostField("chromatographyType", "Chromatography type", true, string.Empty, MbPostFieldStatus.NeedsInput, "No chromatography in this project, but MB-POST requires a choice; explain in Note.", ChromatographyTypeChoices);
            }

            var instrument = string.Join(" ", new[] { project.Instrument, string.IsNullOrWhiteSpace(project.InstrumentType) ? null : $"({project.InstrumentType})" }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var hasIonMobility = category == MachineCategory.IMMS || category == MachineCategory.LCIMMS || category == MachineCategory.IIMMS;

            var (instrumentMode, modeStatus, modeNote) = InstrumentModeOf(parameter, acquisition);
            var (fragmentation, fragmentationStatus, fragmentationNote) = FragmentationOf(project, databases, isGc);

            var gradient = isGc
                ? "Column: ; Carrier gas and flow: ; Oven program: ; Injection: ; Scan range: m/z "
                : "Column: ; Mobile phase A: ; Mobile phase B: ; Gradient: ; Flow rate: ; Column temperature: ; Injection volume: ; ";
            gradient += $"Mass range processed in MS-DIAL: m/z {Num(parameter.MassRangeBegin)}-{Num(parameter.MassRangeEnd)}.";

            var fields = new List<MbPostField>
            {
                new MbPostField("presetName", "Preset name", true, presetName, MbPostFieldStatus.Suggested),
                new MbPostField("methodType", "Method type", true, methodType, methodStatus, $"The project is {category}.", MethodTypeChoices),
                chromatography,
                new MbPostField("instrument", "Instrument", true, instrument, instrument.Length > 0 ? MbPostFieldStatus.FromProject : MbPostFieldStatus.NeedsInput,
                    instrument.Length > 0 ? "Project property setting (Option tab)." : "Manufacturer and model, e.g. Thermo Q Exactive Plus. It can also be entered in Option > Project property setting."),
                new MbPostField("ionization", "Ionization", true, project.Ionization == Ionization.EI ? "EI" : "ESI", MbPostFieldStatus.FromProject, "The project's ionization; choose APCI or CI if that was used.", IonizationChoices),
                new MbPostField("polarity", "Polarity", true, PolarityLabel(project.IonMode), MbPostFieldStatus.FromProject, "The project's ion mode.", PolarityChoices),
                new MbPostField("ionMobility", "Ion mobility", true, hasIonMobility ? "Yes" : "No", MbPostFieldStatus.FromProject, string.Empty, YesNoChoices),
                new MbPostField("instrumentMode", "Instrument mode", false, instrumentMode, modeStatus, modeNote, InstrumentModeChoices),
                new MbPostField("fragmentationMethod", "Fragmentation method", true, fragmentation, fragmentationStatus, fragmentationNote, FragmentationMethodChoices),
                new MbPostField("collisionEnergy", "Collision energy", false, project.CollisionEnergy ?? string.Empty,
                    string.IsNullOrWhiteSpace(project.CollisionEnergy) ? MbPostFieldStatus.Optional : MbPostFieldStatus.FromProject, "e.g. 20 eV (fixed); 10, 30, 45 eV (stepped NCE)."),
                new MbPostField("purpose", "Purpose", true, "Relative quantification", MbPostFieldStatus.Suggested, "Absolute quantification when concentrations are reported.", PurposeChoices),
                new MbPostField("note", "Note", true, gradient, MbPostFieldStatus.NeedsInput, "Required by MB-POST: give the separation details, such as the LC gradient."),
            };
            return new MbPostPreset(MbPostPresetCategory.AnalyticalCondition, presetName, fields);
        }

        private static MbPostPreset BuildSoftwareSettingPreset(ParameterBase parameter, IReadOnlyList<MbPostDatabaseInfo> databases) {
            var project = parameter.ProjectParam;
            var databaseText = string.Join("; ", databases.Select(DescribeDatabase));
            var ms1 = Tolerances(databases.Select(d => d.Ms1Tolerance));
            var ms2 = Tolerances(databases.Select(d => d.Ms2Tolerance));
            var note = $"Peak picking: minimum peak height {Num(parameter.MinimumAmplitude)}, MS1 centroid tolerance {Num(parameter.CentroidMs1Tolerance)} Da, MS2 centroid tolerance {Num(parameter.CentroidMs2Tolerance)} Da. "
                + $"Alignment: MS1 tolerance {Num(parameter.Ms1AlignmentTolerance)} Da"
                + (project.MachineCategory == MachineCategory.LCMS || project.MachineCategory == MachineCategory.LCIMMS || project.MachineCategory == MachineCategory.GCMS
                    ? $", retention time tolerance {Num(parameter.RetentionTimeAlignmentTolerance)} min."
                    : ".");
            var fields = new List<MbPostField>
            {
                new MbPostField("presetName", "Preset name", true, SoftwarePresetName, MbPostFieldStatus.Suggested),
                new MbPostField("software", "Software", false, "MS-DIAL", MbPostFieldStatus.FromProject, string.Empty, SoftwareChoices),
                new MbPostField("softwareVersion", "Software version", false, project.MsdialVersionNumber ?? string.Empty, MbPostFieldStatus.FromProject, "The MS-DIAL build that last saved the project."),
                new MbPostField("database", "Database (with version number or download date)", false, databaseText, databaseText.Length > 0 ? MbPostFieldStatus.Suggested : MbPostFieldStatus.Optional,
                    "The project's annotation libraries; add each one's version or download date."),
                new MbPostField("ms1Tolerance", "MS1 tolerance+-", false, ms1, ms1.Length > 0 ? MbPostFieldStatus.FromProject : MbPostFieldStatus.Optional, "Identification setting of the project."),
                new MbPostField("msmsTolerance", "MS/MS tolerance +-", false, ms2, ms2.Length > 0 ? MbPostFieldStatus.FromProject : MbPostFieldStatus.Optional, "Identification setting of the project."),
                new MbPostField("fdr", "FDR", false, string.Empty, MbPostFieldStatus.Optional),
                new MbPostField("note", "Note", false, note, MbPostFieldStatus.FromProject, "Data processing settings of the project."),
            };
            return new MbPostPreset(MbPostPresetCategory.SoftwareSetting, SoftwarePresetName, fields);
        }

        private static string AnalyticalConditionName(ProjectBaseParameter project, AcquisitionType acquisition) {
            var name = $"{MethodTypeOf(project.MachineCategory)} {(project.Ionization == Ionization.EI ? "EI" : "ESI")}{PolaritySign(project.IonMode)}";
            return acquisition == AcquisitionType.None ? name : $"{name} {acquisition}";
        }

        private static string MethodTypeOf(MachineCategory category) {
            return category switch
            {
                MachineCategory.GCMS => "GC-MS",
                MachineCategory.LCMS => "LC-MS",
                MachineCategory.LCIMMS => "LC-MS",
                MachineCategory.IMMS => "Infusion",
                MachineCategory.IFMS => "Infusion",
                MachineCategory.IIMMS => "MS-Imaging",
                MachineCategory.IDIMS => "MS-Imaging",
                _ => string.Empty,
            };
        }

        private static (string, MbPostFieldStatus, string) InstrumentModeOf(ParameterBase parameter, AcquisitionType acquisition) {
            if (parameter.ProjectParam.MachineCategory == MachineCategory.GCMS) {
                return ("Scan", MbPostFieldStatus.Suggested, "GC-MS full scan; SIM if selected ions were monitored.");
            }
            switch (acquisition) {
                case AcquisitionType.DDA:
                    var highResolution = parameter.CentroidMs1Tolerance < 0.1f;
                    return (highResolution ? "DDA-high res." : "DDA-low res.", MbPostFieldStatus.Suggested, $"DDA in MS-DIAL; MS1 centroid tolerance {Num(parameter.CentroidMs1Tolerance)} Da.");
                case AcquisitionType.SWATH:
                case AcquisitionType.AIF:
                    return ("DIA", MbPostFieldStatus.FromProject, $"{acquisition} in MS-DIAL.");
                default:
                    return (string.Empty, MbPostFieldStatus.Optional, "The files have no acquisition type in MS-DIAL.");
            }
        }

        private static (string, MbPostFieldStatus, string) FragmentationOf(ProjectBaseParameter project, IReadOnlyList<MbPostDatabaseInfo> databases, bool isGc) {
            if (isGc || project.Ionization == Ionization.EI) {
                return ("Not applicable", MbPostFieldStatus.Suggested, "EI spectra have no precursor fragmentation.");
            }
            var instrument = $"{project.Instrument} {project.InstrumentType}".ToLowerInvariant();
            if (project.TargetOmics == TargetOmics.Lipidomics && (instrument.Contains("zeno") || instrument.Contains("ead"))) {
                return ("EAD", MbPostFieldStatus.Suggested, "A ZenoTOF/EAD instrument; CID if EAD was not used.");
            }
            // MassBank instrument types end in ITFT/QFT for Orbitrap instruments.
            var instrumentType = (project.InstrumentType ?? string.Empty).ToUpperInvariant();
            if (new[] { "orbitrap", "exactive", "exploris", "fusion", "lumos", "astral" }.Any(instrument.Contains) || instrumentType.EndsWith("FT")) {
                return ("HCD", MbPostFieldStatus.Suggested, "An Orbitrap instrument.");
            }
            return ("CID", MbPostFieldStatus.Suggested, "CID for Q-TOF and triple quadrupole; HCD for Orbitrap.");
        }

        private static string[] CompanionExtensionsOf(string path) {
            if (path.EndsWith(".wiff", StringComparison.OrdinalIgnoreCase)) {
                return new[] { ".scan" };
            }
            return new string[0];
        }

        private static IReadOnlyList<string> CompanionFilesOf(string path) {
            if (string.IsNullOrEmpty(path)) {
                return new string[0];
            }
            var result = new List<string>();
            foreach (var extension in CompanionExtensionsOf(path)) {
                var companion = path + extension;
                if (File.Exists(companion)) {
                    result.Add(companion);
                }
            }
            // SCIEX OS writes sample.wiff2 with sample.wiff and sample.wiff.scan.
            if (path.EndsWith(".wiff2", StringComparison.OrdinalIgnoreCase)) {
                var wiff = path.Substring(0, path.Length - 1);
                foreach (var companion in new[] { wiff, wiff + ".scan" }) {
                    if (File.Exists(companion)) {
                        result.Add(companion);
                    }
                }
            }
            return result;
        }

        private static string DescribeDatabase(MbPostDatabaseInfo db) {
            var file = string.IsNullOrEmpty(db.SourceFilePath) ? string.Empty : Path.GetFileName(db.SourceFilePath);
            if (file.Length == 0 || string.Equals(file, db.Id, StringComparison.OrdinalIgnoreCase)) {
                return string.IsNullOrEmpty(file) ? db.Id : file;
            }
            return $"{db.Id} ({file})";
        }

        private static string Tolerances(IEnumerable<float?> values) {
            var distinct = values.Where(v => v.HasValue).Select(v => v!.Value).Distinct().ToList();
            return string.Join(" / ", distinct.Select(v => $"{Num(v)} Da"));
        }

        private static string IonizationLabel(ProjectBaseParameter project) => project.Ionization == Ionization.EI ? "EI" : "ESI";

        private static string PolarityLabel(IonMode mode) {
            return mode switch
            {
                IonMode.Negative => "Negative",
                IonMode.Both => "Positive and Negative",
                _ => "Positive",
            };
        }

        private static string PolaritySign(IonMode mode) {
            return mode switch
            {
                IonMode.Negative => "(-)",
                IonMode.Both => "(+/-)",
                _ => "(+)",
            };
        }

        private static string Num(double value) => value.ToString("0.#####", CultureInfo.InvariantCulture);
    }
}
