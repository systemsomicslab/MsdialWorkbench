using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Lcms;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CompMs.App.Msdial.View.Setting.Tests;

/// <summary>
/// Three settings that no algorithm reads: their rows are not on the settings pages, and the value a project holds for
/// one of them is the same after the page was shown and committed.
/// </summary>
[TestClass]
public class SettingsWithoutEffectTests
{
    [TestMethod]
    public void RunRtDeconvolutionIsNotShownAndKeepsItsValue() {
        OnDispatcher(() => {
            var parameter = new ChromDecBaseParameter { ExecuteChromDeconvolution = false, SigmaWindowValue = 0.7f };
            var model = new DeconvolutionSettingModel(parameter, ProcessOption.All, supportsMsmsEntropyCleanup: true);
            using var viewModel = new DeconvolutionSettingViewModel(model, Observable.Return(true));

            var labels = LabelsOf(new DeconvolutionSettingView { DataContext = viewModel });
            CollectionAssert.Contains(labels, "Keep the isotopic ions w/o MS2Dec:");
            CollectionAssert.Contains(labels, "MS/MS entropy cleanup:");
            CollectionAssert.DoesNotContain(labels, "Run RT deconvolution:");

            viewModel.SigmaWindowValue.Value = "0.3";
            model.Commit();
            Assert.AreEqual(0.3f, parameter.SigmaWindowValue);
            Assert.IsFalse(parameter.ExecuteChromDeconvolution);
        });
    }

    [TestMethod]
    public void TheTargetFormulaLibraryIsNotShownAndKeepsItsValues() {
        OnDispatcher(() => {
            var parameter = new MsdialLcmsParameter { UseTargetFormulaLibrary = true, IsotopeTextDBFilePath = @"C:\targets\formulas.txt" };
            var model = new IsotopeTrackSettingModel(parameter, CreateFiles(), ProcessOption.All);
            using var viewModel = new IsotopeTrackSettingViewModel(model, Observable.Return(true));

            var labels = LabelsOf(new IsotopeTrackSettingView { DataContext = viewModel });
            CollectionAssert.Contains(labels, "Labeled element:");
            CollectionAssert.Contains(labels, "Set fully-labeled reference file: ");
            CollectionAssert.DoesNotContain(labels, "Use target formula library: ");

            viewModel.TrackingIsotopeLabels.Value = true;
            model.Commit();
            Assert.IsTrue(parameter.TrackingIsotopeLabels);
            Assert.IsTrue(parameter.UseTargetFormulaLibrary);
            Assert.AreEqual(@"C:\targets\formulas.txt", parameter.IsotopeTextDBFilePath);
            CollectionAssert.Contains(parameter.ParametersAsText(), @"Isotope text DB file path: C:\targets\formulas.txt");
        });
    }

    [DataTestMethod]
    [DataRow(5f)]
    [DataRow(0.00001f)] // as text 1E-05, which the box refused; without the box nobody could correct it
    public void TheProteinFalseDiscoveryRateIsNotShownAndNeitherChangesNorStopsTheRun(float saved) {
        OnDispatcher(() => {
            var files = CreateFiles();
            var parameter = new MsdialLcmsParameter { FalseDiscoveryRateForProtein = saved };
            parameter.ProjectParam.TargetOmics = TargetOmics.Proteomics;
            parameter.ProjectParam.ProjectFolderPath = Path.GetTempPath();
            var storage = new MsdialLcmsDataStorage { AnalysisFiles = files, MsdialLcmsParameter = parameter };
            var broker = new MessageBroker();
            var method = new MethodSettingModel(ProcessOption.All, new AnalysisFileBeanModelCollection(files), new AlignmentFileBeanModelCollection([], files), storage,
                (_, _, _) => Task.CompletedTask, new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), broker);
            var model = (IdentifySettingModel)method.IdentifySettingModel!;
            var library = model.AddDataBase();
            (library.DataBasePath, library.DBSource, library.DataBaseID) = ("library.fasta", DataBaseSource.Fasta, "library");
            model.AddAnnotator(library);
            using var viewModel = new MethodSettingViewModel(method, Observable.Return(true));
            var page = viewModel.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
            page.DataBaseViewModel.Value = page.DataBaseViewModels.Last();
            page.AnnotatorViewModel.Value = page.AnnotatorViewModels.Last();

            var labels = LabelsOf(new IdentifySettingView { DataContext = page });
            CollectionAssert.Contains(labels, "False discovery rate for peptide:");
            CollectionAssert.DoesNotContain(labels, "False discovery rate for protein:");

            var annotator = (LcmsProteomicsAnnotatorSettingViewModel)page.AnnotatorViewModel.Value!;
            Assert.IsFalse(annotator.ObserveHasErrors.Value);
            Assert.IsFalse(((DataBaseSettingViewModel)page.DataBaseViewModel.Value!).ProteomicsParameterVM.ObserveHasErrors.Value);
            annotator.ProteomicsParameterVM.FalseDiscoveryRateForPeptide.Value = "2";
            Assert.AreEqual(2f, library.ProteomicsParameter.FalseDiscoveryRateForPeptide);
            Assert.AreEqual(saved, library.ProteomicsParameter.FalseDiscoveryRateForProtein);
            Assert.AreEqual(saved, parameter.FalseDiscoveryRateForProtein);
        });
    }

    private static void OnDispatcher(Action check) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            // The identification page names its style files without an assembly.
            Application.ResourceAssembly = typeof(IdentifySettingView).Assembly;
            check();
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static List<AnalysisFileBean> CreateFiles() => [
        new() { AnalysisFileId = 0, AnalysisFileName = "sample" },
        new() { AnalysisFileId = 1, AnalysisFileName = "second sample" },
    ];

    /// <summary>The names of all settings of a page with every part of it open.</summary>
    private static string[] LabelsOf(UserControl view) {
        void Update() {
            view.Measure(new Size(800, 2000));
            view.Arrange(new Rect(0, 0, 800, 2000));
            view.UpdateLayout();
        }
        Update();
        foreach (var expander in Descendants(view).OfType<Expander>().ToArray()) {
            expander.IsExpanded = true;
        }
        Update();
        return Descendants(view).Select(item => item switch
        {
            LabeledContent row => row.PrependLabel as string,
            CheckBox { Content: string text } => text,
            _ => null,
        }).OfType<string>().ToArray();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root) {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) {
                yield return descendant;
            }
        }
    }
}
