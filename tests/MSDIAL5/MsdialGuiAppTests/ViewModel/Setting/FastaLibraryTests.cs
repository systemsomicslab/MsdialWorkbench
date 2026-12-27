using CompMs.App.Msdial.Model.Dims;
using CompMs.App.Msdial.Model.Imms;
using CompMs.App.Msdial.Model.Lcimms;
using CompMs.App.Msdial.Model.Lcms;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialDimsCore.Parser;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialImmsCore.Parser;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcImMsApi.Parser;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>
/// A FASTA library has proteins. The program can search it in LC-MS without ion mobility only. The page "Identification"
/// offers it there, and says so in the other kinds of project.
/// </summary>
[TestClass]
public class FastaLibraryTests
{
    private const SeparationType LcMs = SeparationType.Chromatography;
    private const SeparationType LcIonMobility = SeparationType.Chromatography | SeparationType.IonMobility;
    private const string Protein = ">sp|P1|A_HUMAN Protein A OS=Homo sapiens OX=9606 GN=A PE=1 SV=1\nMKWVTFISLLFLFSSAYSRGVFRRDAHKSEVAHRFKDLGEENFK\n";

    /// <summary>Every kind of project whose page "Identification" has a list of libraries, for metabolites and for proteins.</summary>
    public static IEnumerable<object[]> Kinds =>
        new[] { LcMs, LcIonMobility, SeparationType.Infusion, SeparationType.Infusion | SeparationType.IonMobility, SeparationType.Imaging, SeparationType.Imaging | SeparationType.IonMobility }
            .SelectMany(_ => new[] { TargetOmics.Metabolomics, TargetOmics.Proteomics }, (separation, omics) => new object[] { separation, omics });

    [TestMethod]
    [DynamicData(nameof(Kinds))]
    public void AFastaLibraryIsSearchedOrHoldsRun(SeparationType separation, TargetOmics omics) {
        using var project = new SettingWindowTestProject(separation, omics);
        var page = project.Method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        page.AddDataBaseCommand.Execute();
        var library = (DataBaseSettingViewModel)page.DataBaseViewModel.Value!;
        var isSearched = separation == LcMs;
        Assert.AreEqual(isSearched, library.DBSources.Contains(DataBaseSource.Fasta), "The type is in the list.");

        library.DataBasePath.Value = project.CreateFile("proteins.fasta", Protein);
        Assert.AreEqual(isSearched, project.Window.RunCommand.CanExecute(), "Run, with a FASTA library");
        Assert.AreEqual(isSearched, page.AddAnnotatorCommand.CanExecute(), "Add, with a FASTA library");
        if (isSearched) {
            page.AddAnnotatorCommand.Execute();
            Assert.AreEqual(1, page.AnnotatorViewModels.Count);
            project.StoreLibraries();
            // The library keeps its files open.
            using var proteins = project.Dataset.Storage.DataBases.ProteomicsDataBases.Single().DataBase;
            Assert.AreEqual("proteins", proteins.Id, "The library is read.");
            return;
        }
        Assert.AreEqual("A FASTA library is searched only in LC-MS without ion mobility. Choose another library, or remove this one.",
            library.DBSource.GetErrors(null)!.Cast<string>().Single());

        library.DataBasePath.Value = project.CreateFile("molecules.msp", string.Empty);
        Assert.IsTrue(project.Window.RunCommand.CanExecute(), "Another library is chosen.");
        page.AddAnnotatorCommand.Execute();
        Assert.AreEqual(1, page.AnnotatorViewModels.Count);

        library.DataBasePath.Value = project.CreateFile("other_proteins.fa", Protein);
        Assert.IsFalse(project.Window.RunCommand.CanExecute(), "A FASTA library takes the place of one that is searched.");
        page.RemoveDataBaseCommand.Execute();
        Assert.IsTrue(project.Window.RunCommand.CanExecute(), "The library is removed.");
    }

    /// <summary>
    /// The page adds the search of a library by itself a moment after the file is chosen, as a user sees it. With a FASTA
    /// library in LC-MS with ion mobility this ended in an unexpected error, and no search of a later library was shown.
    /// </summary>
    [DataTestMethod]
    [DataRow(LcMs)]
    [DataRow(LcIonMobility)]
    [DataRow(SeparationType.Infusion)]
    public void ThePageAddsASearchByItselfOnlyWhereThereIsOne(SeparationType separation) {
        TestApplication.Ensure();
        var dispatcher = Application.Current.Dispatcher;
        var errors = new List<Exception>();
        dispatcher.UnhandledException += Report;
        SettingWindowTestProject? project = null;
        try {
            project = dispatcher.Invoke(() => new SettingWindowTestProject(separation, TargetOmics.Proteomics));
            var page = project.Method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
            // The page starts to look for new libraries a tenth of a second after it is made.
            Thread.Sleep(300);
            dispatcher.Invoke(() => page.AddDataBaseCommand.Execute());
            Assert.IsTrue(WaitFor(() => page.DataBaseViewModel.Value is not null));
            var library = (DataBaseSettingViewModel)page.DataBaseViewModel.Value!;
            dispatcher.Invoke(() => library.DataBasePath.Value = project.CreateFile("proteins.fasta", Protein));
            var wasAdded = WaitFor(() => page.AnnotatorViewModels.Count == 1 || errors.Count > 0, milliseconds: separation == LcMs ? 5000 : 600);
            Assert.AreEqual(string.Empty, string.Join("; ", errors.Select(error => error.Message)));
            Assert.AreEqual(separation == LcMs, wasAdded);

            dispatcher.Invoke(() => library.DataBasePath.Value = project.CreateFile("molecules.msp", string.Empty));
            Assert.IsTrue(WaitFor(() => page.AnnotatorViewModels.Count == 1), "The search of the next library is shown.");
            Assert.AreEqual(0, errors.Count);
        }
        finally {
            dispatcher.UnhandledException -= Report;
            dispatcher.Invoke(() => project?.Dispose());
        }

        void Report(object sender, DispatcherUnhandledExceptionEventArgs e) {
            errors.Add(e.Exception);
            e.Handled = true;
        }

        bool WaitFor(Func<bool> condition, int milliseconds = 5000) {
            var clock = Stopwatch.StartNew();
            while (!dispatcher.Invoke(condition)) {
                if (clock.ElapsedMilliseconds > milliseconds) {
                    return false;
                }
                Thread.Sleep(20);
            }
            return true;
        }
    }

    /// <summary>The page offers what the processing can do: reading a FASTA library is the first step of its search.</summary>
    [TestMethod]
    public void TheTypeIsOfferedWhereTheProcessingReadsIt() {
        var (lcms, lcimms, dims, imms) = (new MsdialLcmsParameter(), new MsdialLcImMsParameter(), new MsdialDimsParameter(), new MsdialImmsParameter());
        (IAnnotatorSettingModelFactory, ILoadAnnotatorVisitor)[] kinds = [
            (new LcmsAnnotatorSettingFactory(lcms), new LcmsLoadAnnotatorVisitor(lcms)),
            (new LcimmsAnnotatorSettingFactory(lcimms), new LcimmsLoadAnnotatorVisitor(lcimms)),
            (new DimsAnnotatorSettingModelFactory(dims), new DimsLoadAnnotatorVisitor(dims)),
            (new ImmsAnnotatorSettingModelFactory(imms), new ImmsLoadAnnotatorVisitor(imms))];
        var key = new ShotgunProteomicsRestorationKey("proteins", 1, new MsRefSearchParameterBase(), lcms.ProteomicsParam, SourceType.FastaDB);
        foreach (var (factory, processing) in kinds) {
            var canRead = true;
            try {
                processing.Visit(key, null!);
            }
            catch (NotSupportedException) {
                canRead = false;
            }
            catch (NullReferenceException) {
                // It asks for the library, which is not given here.
            }
            Assert.AreEqual(canRead, factory.CanSearchFasta, factory.GetType().Name);
        }
    }

    [TestMethod]
    public void TheDialogForTheFileOffersFastaWhereItIsSearched() {
        foreach (var separation in new[] { LcMs, LcIonMobility }) {
            using var project = new SettingWindowTestProject(separation, TargetOmics.Metabolomics);
            var page = project.Method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
            page.AddDataBaseCommand.Execute();
            var library = (DataBaseSettingViewModel)page.DataBaseViewModel.Value!;
            foreach (var source in library.DBSources) {
                library.DBSource.Value = source;
                Assert.AreEqual(separation == LcMs, library.OrderingExtensions().Any(filter => filter.Contains("fasta")), $"{separation}, {source}");
            }
        }
    }
}
