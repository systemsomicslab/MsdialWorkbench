using System.Collections.Generic;

namespace CompMs.MsdialCore.Export.MbPost
{
    /// <summary>
    /// How far MS-DIAL could fill a field of the MB-POST submission form.
    /// </summary>
    public enum MbPostFieldStatus
    {
        /// <summary>Taken from the project as it is; still worth a glance.</summary>
        FromProject,
        /// <summary>A guess from the project (a likely choice or a template); the submitter has to check it.</summary>
        Suggested,
        /// <summary>MB-POST requires it and MS-DIAL does not know it: the submitter has to enter it.</summary>
        NeedsInput,
        /// <summary>MB-POST does not require it and MS-DIAL has nothing for it.</summary>
        Optional,
    }

    /// <summary>
    /// One input of an MB-POST form, named as MB-POST's own form names it (https://repository.massbank.jp/api/input-items).
    /// </summary>
    public sealed class MbPostField
    {
        public MbPostField(string name, string label, bool required, string value, MbPostFieldStatus status, string note = "", IReadOnlyList<string>? choices = null) {
            Name = name;
            Label = label;
            Required = required;
            Value = value ?? string.Empty;
            Status = status;
            Note = note ?? string.Empty;
            Choices = choices ?? new string[0];
        }

        /// <summary>The form item's name in MB-POST, e.g. "methodType".</summary>
        public string Name { get; }

        /// <summary>The label MB-POST shows, e.g. "Method type".</summary>
        public string Label { get; }

        /// <summary>Whether MB-POST marks the item with "*".</summary>
        public bool Required { get; }

        /// <summary>What to enter; for a dropdown, the label of the choice exactly as MB-POST lists it.</summary>
        public string Value { get; }

        public MbPostFieldStatus Status { get; }

        /// <summary>Where the value came from, or what to enter instead.</summary>
        public string Note { get; }

        /// <summary>The choices MB-POST offers for a dropdown; empty for free text.</summary>
        public IReadOnlyList<string> Choices { get; }
    }

    /// <summary>
    /// The four kinds of preset MB-POST keeps per user and assigns to raw data files.
    /// </summary>
    public enum MbPostPresetCategory
    {
        Sample,
        Preparation,
        AnalyticalCondition,
        SoftwareSetting,
    }

    public sealed class MbPostPreset
    {
        public MbPostPreset(MbPostPresetCategory category, string presetName, IReadOnlyList<MbPostField> fields) {
            Category = category;
            PresetName = presetName;
            Fields = fields;
        }

        public MbPostPresetCategory Category { get; }
        public string PresetName { get; }
        public IReadOnlyList<MbPostField> Fields { get; }
    }

    /// <summary>
    /// A raw data file to upload in the "Raw" category, with the presets to assign to it and its suggested replicate numbers.
    /// </summary>
    public sealed class MbPostRawFile
    {
        public MbPostRawFile(
            string analysisFileName,
            string path,
            bool exists,
            bool isDirectory,
            IReadOnlyList<string> companionFiles,
            string fileClass,
            string fileType,
            int analyticalOrder,
            string samplePreset,
            string preparationPreset,
            string analyticalConditionPreset,
            string softwareSettingPreset,
            int biologicalReplicate,
            int technicalReplicate,
            int injectionReplicate) {
            AnalysisFileName = analysisFileName;
            Path = path;
            Exists = exists;
            IsDirectory = isDirectory;
            CompanionFiles = companionFiles;
            FileClass = fileClass;
            FileType = fileType;
            AnalyticalOrder = analyticalOrder;
            SamplePreset = samplePreset;
            PreparationPreset = preparationPreset;
            AnalyticalConditionPreset = analyticalConditionPreset;
            SoftwareSettingPreset = softwareSettingPreset;
            BiologicalReplicate = biologicalReplicate;
            TechnicalReplicate = technicalReplicate;
            InjectionReplicate = injectionReplicate;
        }

        public string AnalysisFileName { get; }
        public string Path { get; }
        public bool Exists { get; }

        /// <summary>Agilent/Bruker .d and Waters .raw are folders, which MB-POST cannot upload: they have to be zipped first.</summary>
        public bool IsDirectory { get; }

        /// <summary>Files the vendor format needs next to the raw file, such as SCIEX .wiff.scan.</summary>
        public IReadOnlyList<string> CompanionFiles { get; }

        public string FileClass { get; }
        public string FileType { get; }
        public int AnalyticalOrder { get; }
        public string SamplePreset { get; }
        public string PreparationPreset { get; }
        public string AnalyticalConditionPreset { get; }
        public string SoftwareSettingPreset { get; }
        public int BiologicalReplicate { get; }
        public int TechnicalReplicate { get; }
        public int InjectionReplicate { get; }
    }

    /// <summary>
    /// What an MB-POST (https://repository.massbank.jp) submission of a project's raw data needs, filled from the MS-DIAL project as far as it can be.
    /// </summary>
    public sealed class MbPostSubmissionSheet
    {
        public MbPostSubmissionSheet(
            string projectName,
            IReadOnlyList<MbPostField> project,
            IReadOnlyList<MbPostPreset> presets,
            IReadOnlyList<MbPostRawFile> rawFiles,
            IReadOnlyList<string> excludedFiles,
            IReadOnlyList<string> warnings) {
            ProjectName = projectName;
            Project = project;
            Presets = presets;
            RawFiles = rawFiles;
            ExcludedFiles = excludedFiles;
            Warnings = warnings;
        }

        public string ProjectName { get; }

        /// <summary>The fields of "Project and files" &gt; "Define project".</summary>
        public IReadOnlyList<MbPostField> Project { get; }

        public IReadOnlyList<MbPostPreset> Presets { get; }

        /// <summary>The files of the samples included in the project, in analytical order.</summary>
        public IReadOnlyList<MbPostRawFile> RawFiles { get; }

        /// <summary>Samples the project excludes; they are not listed for upload.</summary>
        public IReadOnlyList<string> ExcludedFiles { get; }

        public IReadOnlyList<string> Warnings { get; }
    }

    /// <summary>
    /// A library the project annotates with, and the tolerances it searches with.
    /// </summary>
    public sealed class MbPostDatabaseInfo
    {
        public MbPostDatabaseInfo(string id, string sourceFilePath, float? ms1Tolerance, float? ms2Tolerance) {
            Id = id ?? string.Empty;
            SourceFilePath = sourceFilePath ?? string.Empty;
            Ms1Tolerance = ms1Tolerance;
            Ms2Tolerance = ms2Tolerance;
        }

        public string Id { get; }
        public string SourceFilePath { get; }
        public float? Ms1Tolerance { get; }
        public float? Ms2Tolerance { get; }
    }
}
