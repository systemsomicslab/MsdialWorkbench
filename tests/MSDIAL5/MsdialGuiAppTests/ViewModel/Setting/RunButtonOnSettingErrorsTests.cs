using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>
/// "Run" and "Next" of the settings window: they are off while a page has an error that can be corrected, in every kind of
/// project, and a correct project of every kind can run.
/// </summary>
[TestClass]
public class RunButtonOnSettingErrorsTests
{
    private const SeparationType LcMs = SeparationType.Chromatography;
    private const SeparationType LcIonMobility = SeparationType.Chromatography | SeparationType.IonMobility;
    private const SeparationType DirectInfusion = SeparationType.Infusion;
    private const SeparationType InfusionIonMobility = SeparationType.Infusion | SeparationType.IonMobility;
    private const SeparationType Imaging = SeparationType.Imaging;
    private const SeparationType ImagingIonMobility = SeparationType.Imaging | SeparationType.IonMobility;

    private static readonly SeparationType[] Separations = [LcMs, LcIonMobility, DirectInfusion, InfusionIonMobility, Imaging, ImagingIonMobility];
    private static readonly TargetOmics[] Omics = [TargetOmics.Metabolomics, TargetOmics.Lipidomics, TargetOmics.Proteomics];
    private static readonly CollisionType[] Collisions = [CollisionType.HCD, CollisionType.ECD, CollisionType.HotECD, CollisionType.EIEIO, CollisionType.EID, CollisionType.OAD];
    private static readonly ProcessOption[] Reanalyses = [ProcessOption.All, ProcessOption.IdentificationPlusAlignment, ProcessOption.Alignment];

    /// <summary>Every kind of measurement and target that the window offers. GC-MS is for metabolites only.</summary>
    public static IEnumerable<object[]> Kinds =>
        Separations.SelectMany(_ => Omics, (separation, omics) => new object[] { Ionization.ESI, separation, omics })
            .Append([Ionization.EI, LcMs, TargetOmics.Metabolomics]);

    public static IEnumerable<object[]> SeparationsAndCollisions =>
        Separations.SelectMany(_ => Collisions, (separation, collision) => new object[] { separation, collision });

    public static IEnumerable<object[]> KindsAndReanalyses => Kinds
        .SelectMany(_ => Reanalyses, (kind, option) => new[] { kind[0], kind[1], kind[2], option });

    public static IEnumerable<object[]> MeasurementsAndReanalyses => KindsAndReanalyses
        .Where(row => row[2] is TargetOmics.Metabolomics).Select(row => new[] { row[0], row[1], row[3] });

    /// <summary>The library types for which each kind of measurement has a search page, see the annotator factories.</summary>
    public static IEnumerable<object[]> Libraries {
        get {
            DataBaseSource[] molecules = [DataBaseSource.Msp, DataBaseSource.PredictedMsp, DataBaseSource.Lbm, DataBaseSource.Text];
            DataBaseSource[] lipids = [DataBaseSource.EieioLipid, DataBaseSource.OadLipid, DataBaseSource.EidLipid];
            return Separations.SelectMany(separation => separation switch
            {
                LcMs => [.. molecules, .. lipids, DataBaseSource.Fasta],
                LcIonMobility => molecules,
                _ => molecules.Concat(lipids),
            }, (separation, source) => new object[] { separation, source });
        }
    }

    [TestMethod]
    [DynamicData(nameof(Kinds))]
    public void ACorrectProjectCanRunAndOneWithAnErrorCannot(Ionization ionization, SeparationType separation, TargetOmics omics) {
        using var project = new SettingWindowTestProject(separation, omics, ionization);
        var window = project.Window;
        UseRetentionTimeInGcms(project.Method);
        AssertCanRun(window, true, "A new project");

        var amplitude = MinimumPeakHeight(project.Method);
        amplitude.Value = "high";
        AssertCanRun(window, false, "Letters in the minimum peak height");
        foreach (var page in project.Method.SettingViewModels) {
            window.SelectedSettingViewModel.Value = page;
            AssertCanRun(window, false, $"The same error, seen from {page.GetType().Name}");
        }

        amplitude.Value = "1000";
        AssertCanRun(window, true, "The error is corrected");
        window.RunCommand.Execute();
        Assert.IsTrue(window.DialogResult.Value, "Run closes the window; the program then runs the method.");
    }

    /// <summary>The dissociation decides which libraries a new lipidomics project starts with.</summary>
    [TestMethod]
    [DynamicData(nameof(SeparationsAndCollisions))]
    public void ALipidomicsProjectCanRunWithEveryDissociation(SeparationType separation, CollisionType collision) {
        using var project = new SettingWindowTestProject(separation, TargetOmics.Lipidomics, collision: collision);
        AssertCanRun(project.Window, true, "A new project");
    }

    /// <summary>
    /// The flags of the pages are combined, and the combined flag waits for the first value of each of them. A flag that has
    /// ended gives none.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Kinds))]
    public void EveryPageTellsWhetherItHasAnErrorAndGoesOnTelling(Ionization ionization, SeparationType separation, TargetOmics omics) {
        using var project = new SettingWindowTestProject(separation, omics, ionization);
        var window = project.Window;
        ISettingViewModel[] pages = [
            window.ProjectSettingViewModel.Value!, .. window.ProjectSettingViewModel.Value!.SettingViewModels,
            window.DatasetSettingViewModel.Value!, .. window.DatasetSettingViewModel.Value!.SettingViewModels,
            project.Method, .. project.Method.SettingViewModels];
        foreach (var page in pages) {
            var (values, hasEnded) = (0, false);
            using var subscription = page.ObserveHasErrors.Subscribe(_ => values++, () => hasEnded = true);
            Assert.AreEqual((1, false), (values, hasEnded), page.GetType().Name);
        }
    }

    [TestMethod]
    [DynamicData(nameof(Kinds))]
    public void NextIsOffOnThePageWithTheErrorOnly(Ionization ionization, SeparationType separation, TargetOmics omics) {
        using var project = new SettingWindowTestProject(separation, omics, ionization);
        var window = project.Window;
        UseRetentionTimeInGcms(project.Method);
        PeakWidth(project.Method).Value = "wide";
        var pageWithError = project.Method.SettingViewModels.Single(page => page is PeakDetectionSettingViewModel or GcmsPeakDetectionSettingViewModel);
        foreach (var page in project.Method.SettingViewModels) {
            window.SelectedSettingViewModel.Value = pageWithError;
            Assert.IsFalse(window.ContinueCommand.CanExecute());
            window.SelectedSettingViewModel.Value = page;
            Assert.AreEqual(page != pageWithError, window.ContinueCommand.CanExecute(), page.GetType().Name);
        }
    }

    [TestMethod]
    [DynamicData(nameof(Libraries))]
    public void AProjectWithALibraryCanRunAndOneWithAnErrorInItCannot(SeparationType separation, DataBaseSource source) {
        using var project = new SettingWindowTestProject(separation, TargetOmics.Metabolomics);
        var window = project.Window;
        var identification = project.Method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();

        identification.AddDataBaseCommand.Execute();
        AssertCanRun(window, false, "A library without its file");
        var library = (DataBaseSettingViewModel)identification.DataBaseViewModel.Value!;
        if (source is not (DataBaseSource.EieioLipid or DataBaseSource.OadLipid or DataBaseSource.EidLipid)) {
            library.DataBasePath.Value = project.CreateFile("library.file", string.Empty);
        }
        library.DBSource.Value = source;
        AssertCanRun(window, true, "The library is complete");
        identification.AddAnnotatorCommand.Execute();
        Assert.IsNotNull(identification.AnnotatorViewModel.Value);
        AssertCanRun(window, true, "The library is searched");

        library.DataBaseID.Value = string.Empty;
        AssertCanRun(window, false, "The library has no name");
    }

    [TestMethod]
    [DynamicData(nameof(KindsAndReanalyses))]
    public void AProjectThatIsRunAgainCanRunAndOneWithAnErrorCannot(Ionization ionization, SeparationType separation, TargetOmics omics, ProcessOption option) {
        using var project = new SettingWindowTestProject(separation, omics, ionization);
        if (project.Dataset.Storage.Parameter is MsdialGcmsParameter gcms) {
            gcms.RetentionType = RetentionType.RT;
        }
        using var window = project.OpenAgain(option);
        var alignment = window.MethodSettingViewModel.Value!.SettingViewModels
            .Select(page => page is GcmsAlignmentParameterSettingViewModel g ? g.PeakCountFilter : (page as AlignmentParameterSettingViewModel)?.PeakCountFilter)
            .OfType<ReactiveProperty<string>>().Single();
        AssertCanRun(window, true, "As it is stored");
        alignment.Value = "many";
        AssertCanRun(window, false, "Letters in a box of the alignment");
        alignment.Value = "0";
        AssertCanRun(window, true, "The error is corrected");
    }

    /// <summary>
    /// An earlier version stored a peak width that the box refuses now. It has to be corrected where the peaks are detected
    /// again. Where they are not, the page is only shown and the value cannot be corrected.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(MeasurementsAndReanalyses))]
    public void AStoredValueThatIsRefusedStopsOnlyTheRunThatUsesIt(Ionization ionization, SeparationType separation, ProcessOption option) {
        using var project = new SettingWindowTestProject(separation, TargetOmics.Metabolomics, ionization);
        var parameter = project.Dataset.Storage.Parameter;
        parameter.PeakPickBaseParam.MinimumDatapoints = 5.5;
        if (parameter is MsdialGcmsParameter gcms) {
            gcms.RetentionType = RetentionType.RT;
        }
        using var window = project.OpenAgain(option);
        Assert.IsTrue(PeakWidth(window.MethodSettingViewModel.Value!).HasErrors, "The box marks it.");
        AssertCanRun(window, option != ProcessOption.All, option.ToString());
        foreach (var page in window.MethodSettingViewModel.Value!.SettingViewModels) {
            window.SelectedSettingViewModel.Value = page;
            Assert.AreEqual(option != ProcessOption.All || page is not (PeakDetectionSettingViewModel or GcmsPeakDetectionSettingViewModel),
                window.ContinueCommand.CanExecute(), $"Next, {page.GetType().Name}");
        }
    }

    /// <summary>An error of each page stops the run, except where the page is only shown because its step does not run again.</summary>
    [TestMethod]
    [DynamicData(nameof(MeasurementsAndReanalyses))]
    public void AnErrorOfEveryPageCountsWhereItCanBeCorrected(Ionization ionization, SeparationType separation, ProcessOption option) {
        using var project = new SettingWindowTestProject(separation, TargetOmics.Metabolomics, ionization);
        if (project.Dataset.Storage.Parameter is MsdialGcmsParameter gcms) {
            gcms.RetentionType = RetentionType.RT;
        }
        using var window = project.OpenAgain(option);
        foreach (var page in window.MethodSettingViewModel.Value!.SettingViewModels) {
            var isOnlyShown = page switch
            {
                AlignmentParameterSettingViewModel or GcmsAlignmentParameterSettingViewModel => false,
                IdentifySettingViewModel or GcmsIdentificationSettingViewModel => option == ProcessOption.Alignment,
                _ => option != ProcessOption.All,
            };
            if (page is IdentifySettingViewModel identification) {
                identification.AddDataBaseCommand.Execute();
                AssertCanRun(window, isOnlyShown, "A library without its file");
                identification.RemoveDataBaseCommand.Execute();
            }
            else if (FirstNumber(page) is { } box) {
                var stored = box.Value;
                box.Value = "letters";
                AssertCanRun(window, isOnlyShown, page.GetType().Name);
                box.Value = stored;
            }
            AssertCanRun(window, true, $"The error is corrected, {page.GetType().Name}");
        }
    }

    /// <summary>An alignment by retention index needs the index as well, which is set where the identification runs again.</summary>
    [DataTestMethod]
    [DataRow(ProcessOption.All)]
    [DataRow(ProcessOption.IdentificationPlusAlignment)]
    [DataRow(ProcessOption.Alignment)]
    public void AMissingRetentionIndexStopsEveryRunOfGcms(ProcessOption option) {
        using var project = new SettingWindowTestProject(LcMs, TargetOmics.Metabolomics, Ionization.EI);
        using var window = project.OpenAgain(option);
        AssertCanRun(window, false, "No index is set");
        UseRetentionTimeInGcms(window.MethodSettingViewModel.Value!);
        AssertCanRun(window, true, "The retention time needs none");
    }

    /// <summary>The run leaves out a library file that does not exist, and no compound gets a name. An empty path is a choice.</summary>
    [TestMethod]
    public void ALibraryFileOfGcmsThatDoesNotExistStopsTheRun() {
        using var project = new SettingWindowTestProject(LcMs, TargetOmics.Metabolomics, Ionization.EI);
        var window = project.Window;
        UseRetentionTimeInGcms(project.Method);
        var annotation = project.Method.BasicAnnotation!;
        var identification = project.Method.SettingViewModels.OfType<GcmsIdentificationSettingViewModel>().Single();
        var library = project.CreateFile("library.msp", string.Empty);

        AssertLibrary(string.Empty, isMissing: false);
        AssertLibrary(library + ".moved", isMissing: true);
        AssertLibrary(library, isMissing: false);
        AssertLibrary(Path.GetDirectoryName(library), isMissing: true);
        AssertLibrary(string.Empty, isMissing: false);
        AssertLibrary($"\"{library}\"", isMissing: true);
        AssertLibrary(" ", isMissing: false);
        AssertLibrary(library.ToUpperInvariant(), isMissing: false);

        void AssertLibrary(string? path, bool isMissing) {
            identification.MspFilePath.Value = path;
            AssertCanRun(window, !isMissing, $"Library '{path}'");
            CollectionAssert.AreEqual(isMissing ? new[] { "This file was not found." } : [], Reasons(identification.MspFilePath), path);
            Assert.AreEqual((isMissing, false), (annotation.ObserveHasErrors.Value, annotation.HasErrorBelow.Value), path);
            window.SelectedSettingViewModel.Value = identification;
            Assert.AreEqual(!isMissing, window.ContinueCommand.CanExecute(), $"Next, library '{path}'");
            window.SelectedSettingViewModel.Value = project.Method.BasicSetting;
            CollectionAssert.AreEqual(isMissing ? new[] { "Annotation" } : [], window.PagesToCorrect.Value.Select(page => page.Name).ToArray(), path);
        }
    }

    /// <summary>A project whose library was moved: the alignment does not read it, the identification does.</summary>
    [DataTestMethod]
    [DataRow(ProcessOption.All)]
    [DataRow(ProcessOption.IdentificationPlusAlignment)]
    [DataRow(ProcessOption.Alignment)]
    public void AMovedLibraryFileOfGcmsStopsOnlyTheRunThatReadsIt(ProcessOption option) {
        using var project = new SettingWindowTestProject(LcMs, TargetOmics.Metabolomics, Ionization.EI);
        var parameter = (MsdialGcmsParameter)project.Dataset.Storage.Parameter;
        parameter.RetentionType = RetentionType.RT;
        var library = project.CreateFile("library.msp", string.Empty);
        var stored = library + ".moved";
        parameter.ReferenceFileParam.MspFilePath = stored;

        using var window = project.OpenAgain(option);
        var method = window.MethodSettingViewModel.Value!;
        var path = method.SettingViewModels.OfType<GcmsIdentificationSettingViewModel>().Single().MspFilePath;
        Assert.AreEqual(stored, path.Value);
        var isRead = option != ProcessOption.Alignment;
        AssertCanRun(window, !isRead, "As it is stored");
        Assert.AreEqual(isRead, method.BasicAnnotation!.ObserveHasErrors.Value);
        CollectionAssert.AreEqual(isRead ? new[] { "This file was not found." } : [], Reasons(path));
        if (isRead) {
            path.Value = string.Empty;
            AssertCanRun(window, true, "Without a library");
            path.Value = stored;
            AssertCanRun(window, false, "The stored path again");
            path.Value = library;
            AssertCanRun(window, true, "Where the library is now");
        }
        Assert.AreEqual(stored, parameter.MspFilePath, "The stored path changes with a run only.");
    }

    [TestMethod]
    public void AParameterFileWithALibraryOfGcmsThatDoesNotExistStopsTheRun() {
        using var project = new SettingWindowTestProject(LcMs, TargetOmics.Metabolomics, Ionization.EI);
        var library = project.CreateFile("library.msp", string.Empty);
        Load(library);
        AssertCanRun(project.Window, true, "The library is there");
        Load(library + ".moved");
        AssertCanRun(project.Window, false, "The library is not there");
        Load(string.Empty);
        AssertCanRun(project.Window, true, "No library");

        void Load(string path) {
            var parameter = new MsdialGcmsParameter { RetentionType = RetentionType.RT, MspFilePath = path };
            project.Method.Model.IdentifySettingModel!.LoadParameter(parameter);
        }
    }

    /// <summary>The path in the box does not change then, but the file is there now.</summary>
    [TestMethod]
    public void TheLibraryFileOfGcmsIsLookedForAgainWhenItIsChosenAgain() {
        using var project = new SettingWindowTestProject(LcMs, TargetOmics.Metabolomics, Ionization.EI);
        var library = project.CreateFile("library.msp", string.Empty);
        var broker = new MessageBroker();
        broker.Subscribe<OpenFileRequest>(request => request.Run(library));
        using var identification = new GcmsIdentificationSettingViewModel(
            (GcmsIdentificationSettingModel)project.Method.Model.IdentifySettingModel!, broker, Observable.Return(true));
        File.Delete(library);
        identification.MspFilePath.Value = library;
        Assert.IsTrue(identification.MspFilePath.HasErrors);
        project.CreateFile("library.msp", string.Empty);
        identification.BrowseMspCommand.Execute();
        Assert.AreEqual((library, false), (identification.MspFilePath.Value, identification.MspFilePath.HasErrors));
    }

    [TestMethod]
    public void ALoadedLibraryDoesNotKeepTheAddButtonOnWhileThereIsAnError() {
        using var project = new SettingWindowTestProject(LcMs, TargetOmics.Metabolomics);
        var library = project.CreateFile("library.msp", "NAME: A\r\nPRECURSORMZ: 100.0\r\nIONMODE: Positive\r\nNum Peaks: 1\r\n50.0\t100\r\n\r\n");
        var identification = (IdentifySettingModel)project.Method.Model.IdentifySettingModel!;
        identification.AddDataBase().DataBasePath = library;
        identification.AddAnnotator(identification.DataBaseModels.Single());
        project.StoreLibraries();

        using var window = project.OpenAgain(ProcessOption.IdentificationPlusAlignment);
        var page = window.MethodSettingViewModel.Value!.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        var loaded = page.DataBaseViewModels.Single();
        Assert.IsInstanceOfType(loaded, typeof(LoadedDataBaseSettingViewModel));
        AssertCanRun(window, true, "As it is stored");
        page.DataBaseViewModel.Value = loaded;
        Assert.IsTrue(page.AddAnnotatorCommand.CanExecute());

        var search = page.AnnotatorViewModels.Single();
        var name = search.AnnotatorID.Value;
        search.AnnotatorID.Value = string.Empty;
        AssertCanRun(window, false, "The search has no name");
        Assert.IsFalse(page.AddAnnotatorCommand.CanExecute());
        search.AnnotatorID.Value = name;
        AssertCanRun(window, true, "The name is back");
        Assert.IsTrue(page.AddAnnotatorCommand.CanExecute());
    }

    private static void AssertCanRun(ProcessSettingViewModel window, bool expected, string message) =>
        Assert.AreEqual((expected, expected), (window.CanRun.Value, window.RunCommand.CanExecute()), message);

    private static string[] Reasons(ReactiveProperty<string?> box) => (box.GetErrors(nameof(box.Value)) ?? Array.Empty<string>()).Cast<string>().ToArray();

    private static ReactiveProperty<string> MinimumPeakHeight(MethodSettingViewModel method) => method.SettingViewModels
        .Select(page => page is GcmsPeakDetectionSettingViewModel gcms ? gcms.MinimumAmplitude : (page as PeakDetectionSettingViewModel)?.MinimumAmplitude)
        .OfType<ReactiveProperty<string>>().Single();

    private static ReactiveProperty<string> PeakWidth(MethodSettingViewModel method) => method.SettingViewModels
        .Select(page => page is GcmsPeakDetectionSettingViewModel gcms ? gcms.AveragePeakWidth : (page as PeakDetectionSettingViewModel)?.MinimumDatapoints)
        .OfType<ReactiveProperty<string>>().Single();

    /// <summary>A number of the page, or null for a page that reports no error.</summary>
    private static ReactiveProperty<string>? FirstNumber(ISettingViewModel page) => page switch
    {
        DataCollectionSettingViewModel p => p.NumberOfThreads,
        PeakDetectionSettingViewModel p => p.MinimumAmplitude,
        DeconvolutionSettingViewModel p => p.SigmaWindowValue,
        MassRecalibrationSettingViewModel p => p.SearchPpm,
        AlignmentParameterSettingViewModel p => p.PeakCountFilter,
        GcmsDataCollectionSettingViewModel p => p.NumberOfThreads,
        GcmsPeakDetectionSettingViewModel p => p.MinimumAmplitude,
        GcmsDeconvolutionSettingViewModel p => p.SigmaWindowValue,
        GcmsIdentificationSettingViewModel p => p.SearchParameter.RiTolerance,
        GcmsAlignmentParameterSettingViewModel p => p.PeakCountFilter,
        _ => null,
    };

    /// <summary>The retention index needs a file for every sample first, which is an error of a new GC-MS project.</summary>
    private static void UseRetentionTimeInGcms(MethodSettingViewModel method) {
        if (method.SettingViewModels.OfType<GcmsIdentificationSettingViewModel>().SingleOrDefault() is { } identification) {
            identification.UseRT.Value = true;
        }
    }
}
