using CompMs.App.MsdialConsole.Process.MoleculerNetworking;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialIntegrate.Parser;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using MessagePack;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace CompMs.App.MsdialConsole.Process;

/// <summary>What an LC-MS run carries out: everything, or the one step --stage names.</summary>
public enum LcmsStage
{
    /// <summary>Every step in one run, as without --stage.</summary>
    Full,

    /// <summary>Peak picking, mass recalibration and MS/MS deconvolution of the raw files.</summary>
    Pick,

    /// <summary>Annotation of the picked peaks, and the per-file exports.</summary>
    Annotate,

    /// <summary>Alignment of the annotated peaks, and the alignment exports.</summary>
    Align,
}

/// <summary>
/// The project an LC-MS run is continued from with --resume.
/// </summary>
/// <remarks>
/// THE PROJECT CARRIES THE STATE BETWEEN THE STAGES. It already records what a later stage needs and
/// cannot work out again: each file's .pai2 and .dcl, its mass recalibration and RT correction, and, once
/// annotated, the libraries the match results refer to. The generated lipid library exists nowhere else, as its
/// references are made while the peaks are annotated.
///
/// WHICH STAGES ARE DONE is the project's <see cref="ProcessOption"/>: PeakSpotting after pick, with
/// Identification after annotate, All after align -p and in every project of a full run. The GUI only
/// ever switches its Alignment flag, so it does not disturb the other two.
///
/// THE SETTINGS COME FROM THE METHOD FILE AGAIN, so that a stage can be repeated with other settings of its own.
/// A setting that only a finished stage used cannot take effect any more, and the exports would still
/// report it, so a method file that changed one is refused (<see cref="Refuse"/>).
/// </remarks>
internal sealed class LcmsStageProject
{
    private const string PickedPeaksSuffix = "_picked";

    private readonly IReadOnlyList<string> _searchedAdducts;

    private LcmsStageProject(ProjectParameter projectParameter, MsdialLcmsDataStorage dataset, IReadOnlyList<string> searchedAdducts) {
        ProjectParameter = projectParameter;
        Dataset = dataset;
        _searchedAdducts = searchedAdducts;
    }

    public MsdialLcmsDataStorage Dataset { get; }

    public ProjectParameter ProjectParameter { get; }

    private ProcessOption Finished => Dataset.MsdialLcmsParameter.ProcessOption;

    /// <summary>
    /// Opens the project at <paramref name="path"/>, or returns null and says why it cannot be continued.
    /// </summary>
    /// <param name="current">The parameters this run read from its method file.</param>
    public static LcmsStageProject? Load(string path, MsdialLcmsParameter current, out string? refusal) {
        // Which adducts are searched is a flag on instances the whole process shares, and loading a project turns on
        // the ones it was saved with. They are turned off for the load, so that it shows the project's own,
        // and then set back, so that this run searches the adducts of its method file only.
        var searched = IncludedAdducts(current);
        SetIncluded(searched, false);
        try {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Exception? failure = null;
            ProjectDataStorage project;
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (IStreamManager streamManager = ZipStreamManager.OpenGet(stream)) {
                project = ProjectDataStorage.LoadReportingFailuresAsync(
                    streamManager,
                    new MsdialIntegrateSerializer(),
                    datasetFolder => new DirectoryTreeStreamManager(datasetFolder),
                    folder,
                    _ => Task.FromResult<string?>(null),
                    (_, error) => failure = error).GetAwaiter().GetResult();
            }
            if (failure is not null) {
                refusal = $"The dataset of {path} could not be read: {failure.Message}";
                return null;
            }
            if (project.Storages.Count != 1 || project.Storages[0] is not MsdialLcmsDataStorage dataset) {
                refusal = $"{path} is not a project of one LC-MS dataset, which is what --resume continues.";
                return null;
            }
            var saved = IncludedAdducts(dataset.MsdialLcmsParameter);
            SetIncluded(saved, false);
            // Saved again as the file that was opened, also when that was moved or renamed.
            var opened = project.ProjectParameter;
            var parameter = new ProjectParameter(opened.StartDate, opened.FinalSavedDate, folder, Path.GetFileName(path)) {
                CurationTagDefinitions = opened.CurationTagDefinitions,
            };
            refusal = null;
            return new LcmsStageProject(parameter, dataset, saved.Select(adduct => adduct.AdductIonName).ToList());
        }
        catch (Exception ex) {
            refusal = $"The project {path} could not be read: {ex.Message}";
            return null;
        }
        finally {
            SetIncluded(searched, true);
        }
    }

    private static List<AdductIon> IncludedAdducts(ParameterBase parameter) {
        return (parameter.SearchedAdductIons ?? []).Where(adduct => adduct.IsIncluded).ToList();
    }

    private static void SetIncluded(IEnumerable<AdductIon> adducts, bool included) {
        foreach (var adduct in adducts) {
            adduct.IsIncluded = included;
        }
    }

    /// <summary>
    /// Why this project cannot go through <paramref name="stage"/> with the method file's parameters; null when it can.
    /// </summary>
    public string? Refuse(LcmsStage stage, MsdialLcmsParameter current) {
        if (!Finished.HasFlag(ProcessOption.PeakSpotting)) {
            return $"The peaks of {ProjectParameter.FilePath} were not picked. Run --stage pick first.";
        }
        if (stage == LcmsStage.Align && !Finished.HasFlag(ProcessOption.Identification)) {
            return $"The peaks of {ProjectParameter.FilePath} are picked but not annotated, and the alignment takes its names from the annotated peaks. Run --stage annotate first.";
        }

        var missing = Dataset.AnalysisFiles.SelectMany(file => FilesRead(file, stage)).Where(file => !File.Exists(file) && !Directory.Exists(file)).ToList();
        if (missing.Count > 0) {
            var pickedAgain = stage == LcmsStage.Annotate && missing.Any(file => Path.GetFileNameWithoutExtension(file).EndsWith(PickedPeaksSuffix, StringComparison.Ordinal));
            return $"{missing.Count} file(s) that --stage {Name(stage)} reads do not exist: {string.Join(", ", missing.Take(3))}{(missing.Count > 3 ? ", ..." : string.Empty)}."
                + (pickedAgain ? " Annotation starts from the peaks that --stage pick keeps, so a project made without --stage pick can be aligned again but not annotated again." : string.Empty);
        }

        var changed = ChangedSettings(stage, current);
        if (changed.Count > 0) {
            var again = changed.Any(setting => setting.Stage == LcmsStage.Pick) ? LcmsStage.Pick : LcmsStage.Annotate;
            return $"The method file changed settings of a finished stage: {string.Join("; ", changed.Select(setting => setting.Description))}. "
                + $"Run --stage {Name(again)} again to use them, or set them back.";
        }

        var incomplete = Dataset.AnalysisFiles.SelectMany(Deconvolutions).Where(file => !IsCompleteDeconvolution(file)).ToList();
        if (incomplete.Count > 0) {
            return $"{incomplete.Count} deconvolution file(s) are incomplete: {string.Join(", ", incomplete.Take(3))}{(incomplete.Count > 3 ? ", ..." : string.Empty)}. Run --stage pick again.";
        }
        return null;
    }

    /// <summary>
    /// Whether the table of spectrum positions that opens a .dcl is filled in and points into the file.
    /// </summary>
    /// <remarks>
    /// Reading a file cut short, by a copy that failed for example, is not an error: the spectra beyond its end come out empty or
    /// missing, and their peaks would pass as unknown. Only the table is read, so this costs nothing for a large file.
    /// </remarks>
    private static bool IsCompleteDeconvolution(string path) {
        // "DC", the version, whether annotations are included, and the number of spectra.
        const int HeaderLength = 2 + 4 + 1 + 4;
        try {
            var length = new FileInfo(path).Length;
            if (length < HeaderLength) {
                return false;
            }
            MsdecResultsReader.GetSeekPointers(path, out _, out var spectra, out _);
            // The positions are written after the spectra, so they are still 0 in a file whose writing was interrupted.
            return spectra.Count == 0 || spectra[spectra.Count - 1] > 0 && spectra[spectra.Count - 1] < length;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or OverflowException or OutOfMemoryException) {
            return false;
        }
    }

    public static string Name(LcmsStage stage) => stage.ToString().ToLowerInvariant();

    private static IEnumerable<string> FilesRead(AnalysisFileBean file, LcmsStage stage) {
        yield return file.AnalysisFilePath;
        yield return stage == LcmsStage.Annotate ? PickedPeaksPath(file) : PeaksPath(file);
        foreach (var deconvolution in Deconvolutions(file)) {
            yield return deconvolution;
        }
    }

    // One .dcl for each collision energy of a multi-energy AIF file, and otherwise the one without a suffix.
    private static List<string> Deconvolutions(AnalysisFileBean file) {
        return file.DeconvolutionFilePathList is { Count: > 1 } perEnergy ? perEnergy : [file.DeconvolutionFilePath];
    }

    /// <summary>
    /// The settings of the stages before <paramref name="stage"/> that <paramref name="current"/> does not share with the project.
    /// </summary>
    /// <remarks>
    /// The annotator tables and the content of the library files are not parameters and are not compared: annotate
    /// reads them again, and align takes the libraries from the project.
    /// </remarks>
    private List<(LcmsStage Stage, string Description)> ChangedSettings(LcmsStage stage, MsdialLcmsParameter current) {
        // Saved and loaded as the project's was, so that nothing differs for having been written to a file.
        var now = RoundTrip(current);
        var saved = Dataset.MsdialLcmsParameter;
        var changed = new List<(LcmsStage, string)>();

        void Section(LcmsStage owner, object before, object after, params string[] except) {
            changed.AddRange(Differences(before, after, except).Select(difference => (owner, difference)));
        }
        void Value(LcmsStage owner, string name, object? before, object? after) {
            if (!Equals(before, after)) {
                changed.Add((owner, Describe(name, before, after)));
            }
        }

        Value(LcmsStage.Pick, "IonMode", saved.IonMode, now.IonMode);
        Value(LcmsStage.Pick, "MSDataType", saved.MSDataType, now.MSDataType);
        Value(LcmsStage.Pick, "MS2DataType", saved.MS2DataType, now.MS2DataType);
        Section(LcmsStage.Pick, saved.PeakPickBaseParam, now.PeakPickBaseParam);
        Section(LcmsStage.Pick, saved.ChromDecBaseParam, now.ChromDecBaseParam);
        Section(LcmsStage.Pick, saved.MassRecalibrationParam, now.MassRecalibrationParam);
        Value(LcmsStage.Pick, "IsDoAndromedaMs2Deconvolution", saved.IsDoAndromedaMs2Deconvolution, now.IsDoAndromedaMs2Deconvolution);
        var savedRtCorrection = saved.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam;
        Section(LcmsStage.Pick, savedRtCorrection, now.RetentionTimeCorrectionCommon.RetentionTimeCorrectionParam);
        if (savedRtCorrection.ExcuteRtCorrection) {
            Value(LcmsStage.Pick, "CompoundListForRtCorrectionPath", saved.CompoundListForRtCorrectionPath, now.CompoundListForRtCorrectionPath);
            Value(LcmsStage.Pick, "RtCorrectionPeakSelectionFilePath", saved.ReferenceFileParam.RtCorrectionPeakSelectionFilePath, now.ReferenceFileParam.RtCorrectionPeakSelectionFilePath);
        }
        if (stage != LcmsStage.Align) {
            return changed;
        }

        Value(LcmsStage.Annotate, "TargetOmics", saved.TargetOmics, now.TargetOmics);
        Value(LcmsStage.Annotate, "CollisionType", saved.CollistionType, now.CollistionType);
        Value(LcmsStage.Annotate, "MspFilePath", saved.MspFilePath, now.MspFilePath);
        Value(LcmsStage.Annotate, "LbmFilePath", saved.LbmFilePath, now.LbmFilePath);
        Value(LcmsStage.Annotate, "TextDBFilePath", saved.TextDBFilePath, now.TextDBFilePath);
        Value(LcmsStage.Annotate, "IsotopeTextDBFilePath", saved.IsotopeTextDBFilePath, now.IsotopeTextDBFilePath);
        Value(LcmsStage.Annotate, "SearchedAdductIons",
            string.Join(",", _searchedAdducts), string.Join(",", IncludedAdducts(current).Select(adduct => adduct.AdductIonName)));
        // The RI dictionaries are GC-MS's, one for each file of the dataset.
        Section(LcmsStage.Annotate, saved.RefSpecMatchBaseParam, now.RefSpecMatchBaseParam, nameof(RefSpecMatchBaseParameter.FileIdRiInfoDictionary));
        Section(LcmsStage.Annotate, saved.LipidRtCheckParam, now.LipidRtCheckParam);
        return changed;
    }

    private static MsdialLcmsParameter RoundTrip(MsdialLcmsParameter parameter) {
        var storage = new MsdialLcmsDataStorage { MsdialLcmsParameter = parameter };
        using var stream = new MemoryStream();
        storage.SaveParameterAsync(stream).GetAwaiter().GetResult();
        stream.Position = 0;
        return storage.LoadParameter(stream);
    }

    /// <summary>
    /// The saved properties in which two parameter sections differ. Every property with a MessagePack key is
    /// compared, so that a setting added to a section later is compared without a change here.
    /// </summary>
    private static IEnumerable<string> Differences(object before, object after, IReadOnlyCollection<string> except) {
        foreach (var property in before.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)) {
            if (property.GetCustomAttribute<KeyAttribute>() is null || except.Contains(property.Name)) {
                continue;
            }
            var (old, now) = (property.GetValue(before), property.GetValue(after));
            if (!Serialized(property.PropertyType, old).SequenceEqual(Serialized(property.PropertyType, now))) {
                yield return Describe($"{before.GetType().Name}.{property.Name}", old, now);
            }
        }
    }

    private static byte[] Serialized(Type type, object? value) {
        return MessagePackSerializer.Serialize(type, value, MessagePackSerializerOptions.Standard);
    }

    private static string Describe(string name, object? before, object? after) {
        var (old, now) = (Text(before), Text(after));
        return old is null || now is null || old == now ? name : $"{name} (was {old}, now {now})";

        // A list or a group of settings has no short text; its name has to do.
        static string? Text(object? value) => value switch {
            null => "none",
            string { Length: 0 } => "none",
            string text => text,
            IEnumerable => null,
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            bool flag => flag.ToString(),
            _ => null,
        };
    }

    /// <summary>
    /// Gives this run's parameters what the picking recorded in the project and no method file holds.
    /// </summary>
    public void CarryInto(MsdialLcmsParameter current) {
        var saved = Dataset.MsdialLcmsParameter;
        current.ProjectParam.ProjectStartDate = saved.ProjectParam.ProjectStartDate;
        current.ProjectFolderPath = saved.ProjectFolderPath;
        current.ProjectFileName = saved.ProjectFileName;
        current.FileID_ClassName = saved.FileID_ClassName;
        current.FileID_AnalysisFileType = saved.FileID_AnalysisFileType;
        current.Ionization = saved.Ionization;
        // The target of -t, and the anchors and cell states of the legacy RT correction.
        current.CompoundListInTargetMode = saved.CompoundListInTargetMode;
        current.RetentionTimeCorrectionCommon = saved.RetentionTimeCorrectionCommon;
    }

    /// <summary>
    /// Puts every file's peaks back to how they were picked, and the project with them.
    /// </summary>
    /// <remarks>
    /// Annotated peaks are saved over the picked ones, and annotation changes more than names: a reference-matched
    /// peak is no longer the isotope it was picked as, so an annotator that skips isotopes would search it the
    /// second time. Starting from the picked peaks, a repeated annotation gives what a first one gives.
    ///
    /// The project is saved as picked, without alignments, before the peaks are touched: an
    /// annotation that stops half way must not leave a project that can be aligned.
    /// </remarks>
    /// <returns>False when the project could not be saved; the peaks are then as they were.</returns>
    public bool ReturnToPicked() {
        if (Finished != ProcessOption.PeakSpotting) {
            if (Dataset.AlignmentFiles.Count > 0) {
                Console.WriteLine($"The annotation is repeated, so the project's {Dataset.AlignmentFiles.Count} earlier alignment(s) are taken off its list; their files are kept. Run --stage align again.");
            }
            MarkPicked(Dataset);
            var project = new ProjectDataStorage(ProjectParameter);
            project.AddStorage(Dataset);
            if (!Save(project)) {
                return false;
            }
        }
        foreach (var file in Dataset.AnalysisFiles) {
            File.Copy(PickedPeaksPath(file), PeaksPath(file), overwrite: true);
        }
        return true;
    }

    /// <summary>Makes <paramref name="dataset"/> one whose peaks are picked and nothing more.</summary>
    public static void MarkPicked(IMsdialDataStorage<MsdialLcmsParameter> dataset) {
        dataset.Parameter.ProcessOption = ProcessOption.PeakSpotting;
        dataset.AlignmentFiles = [];
        dataset.DataBases = DataBaseStorage.CreateEmpty();
        dataset.DataBaseMapper = new DataBaseMapper();
    }

    /// <summary>Keeps a copy of the peaks just picked, which --stage annotate starts from however often it is run.</summary>
    public static void KeepPickedPeaks(IEnumerable<AnalysisFileBean> files) {
        foreach (var file in files) {
            File.Copy(PeaksPath(file), PickedPeaksPath(file), overwrite: true);
        }
    }

    /// <summary>
    /// Removes the copies an earlier pick kept under these files' names, which are unique to the minute only, so that
    /// they are never taken for the peaks a run is about to pick.
    /// </summary>
    public static void DropPickedPeaks(IEnumerable<AnalysisFileBean> files) {
        foreach (var file in files) {
            File.Delete(PickedPeaksPath(file));
        }
    }

    // MessagePackHandler writes "<name>.pai" as "<name>.pai2".
    private static string PeaksPath(AnalysisFileBean file) => file.PeakAreaBeanInformationFilePath + "2";

    private static string PickedPeaksPath(AnalysisFileBean file) {
        var peaks = PeaksPath(file);
        return Path.Combine(Path.GetDirectoryName(peaks)!, Path.GetFileNameWithoutExtension(peaks) + PickedPeaksSuffix + Path.GetExtension(peaks));
    }

    /// <summary>
    /// Saves <paramref name="project"/> so that an interrupted save leaves the project file of the stage before.
    /// </summary>
    /// <returns>False when it could not be saved; the error output says why.</returns>
    public static bool Save(ProjectDataStorage project) {
        var path = project.ProjectParameter.FilePath;
        try {
            AtomicOutputFile.Produce(path, partial => {
                if (!CommonProcess.SaveProjectAsync(project, partial).GetAwaiter().GetResult()) {
                    throw new IOException("its dataset could not be written.");
                }
            });
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Console.Error.WriteLine($"The project {path} could not be saved: {ex.Message}");
            return false;
        }
    }
}
