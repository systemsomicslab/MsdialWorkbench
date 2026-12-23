using CompMs.App.Msdial.Model.Lcms;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.ViewModel.Dims;
using CompMs.App.Msdial.ViewModel.Imms;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

[TestClass]
public class BasicSettingViewModelTests
{
    [DataTestMethod]
    [DataRow(MachineCategory.LCMS, TargetOmics.Metabolomics, "LC-MS, metabolites")]
    [DataRow(MachineCategory.LCMS, TargetOmics.Lipidomics, "LC-MS, lipids")]
    [DataRow(MachineCategory.LCIMMS, TargetOmics.Metabolomics, "LC-MS with ion mobility, metabolites")]
    [DataRow(MachineCategory.LCIMMS, TargetOmics.Lipidomics, "LC-MS with ion mobility, lipids")]
    [DataRow(MachineCategory.IFMS, TargetOmics.Metabolomics, "DI-MS (direct infusion), metabolites")]
    [DataRow(MachineCategory.IFMS, TargetOmics.Lipidomics, "DI-MS (direct infusion), lipids")]
    [DataRow(MachineCategory.IMMS, TargetOmics.Metabolomics, "DI-MS (direct infusion) with ion mobility, metabolites")]
    [DataRow(MachineCategory.IDIMS, TargetOmics.Lipidomics, "Imaging, lipids")]
    [DataRow(MachineCategory.IIMMS, TargetOmics.Lipidomics, "Imaging with ion mobility, lipids")]
    [DataRow(MachineCategory.GCMS, TargetOmics.Metabolomics, "GC-MS, metabolites")]
    public void ThePageIsTheFirstOneOfTheMethodAndHasTheRowsOfItsKindOfProject(MachineCategory category, TargetOmics omics, string kindOfData) {
        using var method = CreateMethod(BasicSettingTestProject.Create(category, omics));
        var basic = method.BasicSetting!;
        Assert.AreSame(basic, method.SettingViewModels.First());
        Assert.AreEqual(kindOfData, basic.KindOfData);

        var isGcms = category == MachineCategory.GCMS;
        Assert.AreEqual(isGcms, basic.MassAccuracy is not null);
        Assert.AreEqual(isGcms, basic.Library is GcmsIdentificationSettingViewModel);
        Assert.AreEqual(!isGcms, basic.Instrument is not null);
        Assert.AreEqual(!isGcms, basic.Deconvolution is not null, "MS/MS abundance cut off");
        Assert.AreEqual(!isGcms, basic.DataCollection is not null, "MS1 and MS2 tolerance");
        Assert.AreEqual(!isGcms && omics == TargetOmics.Metabolomics, basic.Library is BasicLibraryViewModel);
        Assert.AreEqual(omics == TargetOmics.Lipidomics, basic.Library is BasicLipidViewModel);
        Assert.AreEqual(category == MachineCategory.IFMS, basic.Ms1Selection is DimsDataCollectionSettingViewModel);
        Assert.AreEqual(category == MachineCategory.IMMS, basic.Ms1Selection is ImmsDataCollectionSettingViewModel);
        Assert.AreEqual(category is MachineCategory.IFMS or MachineCategory.IMMS, basic.Ms1Selection is not null, "Imaging has no choice to make here.");
        Assert.AreEqual(category is MachineCategory.LCIMMS or MachineCategory.IMMS or MachineCategory.IIMMS, basic.Mobility is not null);
    }

    [TestMethod]
    public void AProteomicsProjectStartsWithTheOtherPagesAsBefore() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.LCMS, TargetOmics.Proteomics));
        Assert.IsNull(method.BasicSetting);
        Assert.IsFalse(method.SettingViewModels.OfType<BasicSettingViewModel>().Any());
        Assert.IsInstanceOfType(method.SettingViewModels.First(), typeof(DataCollectionSettingViewModel));
    }

    [TestMethod]
    public void TheRowsAreTheValuesOfTheOtherPages() {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS);
        using var method = CreateMethod(model);
        var basic = method.BasicSetting!;
        Assert.AreSame(method.SettingViewModels.OfType<PeakDetectionSettingViewModel>().Single(), basic.PeakDetection);
        Assert.AreSame(method.SettingViewModels.OfType<DeconvolutionSettingViewModel>().Single(), basic.Deconvolution);
        Assert.AreSame(method.SettingViewModels.OfType<DataCollectionSettingViewModel>().Single(), basic.DataCollection);

        ((PeakDetectionSettingViewModel)basic.PeakDetection).MinimumAmplitude.Value = "1234";
        basic.Deconvolution!.AmplitudeCutoff.Value = "56";
        Assert.AreEqual(1234, ((PeakDetectionSettingModel)model.PeakDetectionSettingModel!).PeakPickSettingModel.MinimumAmplitude);
        Assert.AreEqual(56, model.DeconvolutionSettingModel!.AmplitudeCutoff);
    }

    [TestMethod]
    public void TheRowsOfGcmsAreTheValuesOfTheOtherPages() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.GCMS));
        var basic = method.BasicSetting!;
        var peakDetection = method.SettingViewModels.OfType<GcmsPeakDetectionSettingViewModel>().Single();
        Assert.AreSame(peakDetection, basic.PeakDetection);
        Assert.AreSame(peakDetection, basic.MassAccuracy);
        Assert.AreSame(method.SettingViewModels.OfType<GcmsIdentificationSettingViewModel>().Single(), basic.Library);
    }

    [TestMethod]
    public void AnErrorOfARowIsAnErrorOfThisPageAndOfThePageItComesFrom() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.LCMS));
        var basic = method.BasicSetting!;
        var dataCollection = method.SettingViewModels.OfType<DataCollectionSettingViewModel>().Single();
        Assert.AreEqual((false, false), (basic.ObserveHasErrors.Value, dataCollection.ObserveHasErrors.Value));
        basic.DataCollection!.Ms1Tolerance.Value = "wide";
        Assert.AreEqual((true, true), (basic.ObserveHasErrors.Value, dataCollection.ObserveHasErrors.Value));
        dataCollection.Ms1Tolerance.Value = "0.02";
        Assert.AreEqual((false, false), (basic.ObserveHasErrors.Value, dataCollection.ObserveHasErrors.Value));
    }

    [TestMethod]
    public void GcmsWithRiNeedsTheIndexFilesHereToo() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.GCMS));
        var identification = (GcmsIdentificationSettingViewModel)method.BasicSetting!.Library;
        Assert.IsTrue(identification.UseRI.Value);
        Assert.IsTrue(method.BasicSetting.ObserveHasErrors.Value);
        identification.UseRT.Value = true;
        Assert.IsFalse(method.BasicSetting.ObserveHasErrors.Value);
        Assert.IsFalse(method.ObserveHasErrors.Value);
    }

    /// <summary>What is stored after a run is what a run stores without this page.</summary>
    [DataTestMethod]
    [DataRow(MachineCategory.LCMS)]
    [DataRow(MachineCategory.LCIMMS)]
    [DataRow(MachineCategory.IFMS)]
    [DataRow(MachineCategory.IMMS)]
    [DataRow(MachineCategory.IDIMS)]
    [DataRow(MachineCategory.IIMMS)]
    [DataRow(MachineCategory.GCMS)]
    public async Task UntouchedRowsStoreWhatTheOtherPagesStore(MachineCategory category) {
        var expected = BasicSettingTestProject.Create(category);
        Assert.IsTrue(await expected.TryRunAsync(CancellationToken.None));

        var actual = BasicSettingTestProject.Create(category);
        using var method = CreateMethod(actual);
        var basic = method.BasicSetting!;
        Assert.AreSame(method.SettingViewModels[1], method.Next(basic), "Next leads to the first page of all settings.");
        Assert.IsTrue(await method.TryRunAsync());

        var fields = BasicSettingTestProject.Fields(expected.Storage.Parameter);
        Assert.IsTrue(fields.Count > 200, $"{fields.Count} fields");
        AssertNoDifference(fields.Where(IsNotTime).ToDictionary(field => field.Key, field => field.Value),
            BasicSettingTestProject.Fields(actual.Storage.Parameter).Where(IsNotTime).ToDictionary(field => field.Key, field => field.Value));
    }

    [TestMethod]
    public async Task TheInstrumentChangesTheTwoTolerancesAndNothingElse() {
        var expected = BasicSettingTestProject.Create(MachineCategory.LCMS);
        Assert.IsTrue(await expected.TryRunAsync(CancellationToken.None));

        var actual = BasicSettingTestProject.Create(MachineCategory.LCMS);
        using var method = CreateMethod(actual);
        method.BasicSetting!.Instrument!.Instrument.Value = InstrumentTolerance.OrbitrapOrFtIcr;
        Assert.IsTrue(await method.TryRunAsync());

        // The parameter has the two both by themselves and in its part for the peak picking.
        CollectionAssert.AreEqual(
            new[]
            {
                ".CentroidMs1Tolerance: 0.01 -> 0.005", ".CentroidMs2Tolerance: 0.025 -> 0.01",
                ".PeakPickBaseParam.CentroidMs1Tolerance: 0.01 -> 0.005", ".PeakPickBaseParam.CentroidMs2Tolerance: 0.025 -> 0.01",
            },
            BasicSettingTestProject.Differences(BasicSettingTestProject.Fields(expected.Storage.Parameter), BasicSettingTestProject.Fields(actual.Storage.Parameter))
                .Where(difference => IsNotTime(new(difference, string.Empty))).ToArray());
    }

    [DataTestMethod]
    [DataRow(ProcessOption.IdentificationPlusAlignment, true, false)]
    [DataRow(ProcessOption.Alignment, true, true)]
    [DataRow(ProcessOption.All, false, false)]
    public void WhatAReanalysisDoesNotRepeatIsReadOnlyHereToo(ProcessOption option, bool isReadOnlyPeakDetection, bool isReadOnlyIdentification) {
        foreach (var category in new[] { MachineCategory.LCMS, MachineCategory.IFMS, MachineCategory.GCMS, }) {
            using var method = CreateMethod(BasicSettingTestProject.Create(category, option: option));
            var basic = method.BasicSetting!;
            Assert.AreEqual((isReadOnlyPeakDetection, isReadOnlyIdentification), (basic.IsReadOnlyPeakDetection, basic.IsReadOnlyIdentification), category.ToString());
        }
    }

    [TestMethod]
    public void ALibraryIsChosenAndRemovedInItsRow() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.LCMS));
        var identification = method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        string? chosen = null;
        var broker = new MessageBroker();
        broker.Subscribe<OpenFileRequest>(request => {
            Assert.AreEqual("MSP file(*.msp)|*.msp?|Text library(*.txt)|*.txt|All(*)|*", request.Filter);
            if (chosen is not null) {
                request.Run(chosen);
            }
        });
        using var row = new BasicLibraryViewModel(identification, broker);
        Assert.AreEqual(("None", null, false, false), (row.Name.Value, row.FilePath.Value, row.IsOnlyNamed.Value, row.RemoveCommand.CanExecute()));

        row.BrowseCommand.Execute();
        Assert.AreEqual(0, identification.DataBaseViewModels.Count, "A cancelled dialog leaves no empty library, which would be an error.");
        Assert.IsFalse(identification.ObserveHasErrors.Value);

        WithFile(".msp", path => {
            chosen = path;
            row.BrowseCommand.Execute();
            Assert.AreSame(identification.DataBaseViewModels.Single(), row.Library.Value);
            Assert.AreEqual((path, DataBaseSource.Msp), (row.Library.Value!.DataBasePath.Value, row.Library.Value.DBSource.Value));
            Assert.AreEqual((Path.GetFileName(path), path, false, true), (row.Name.Value, row.FilePath.Value, row.IsOnlyNamed.Value, row.RemoveCommand.CanExecute()));
            Assert.IsFalse(row.ObserveHasErrors.Value);

            row.Library.Value.DataBasePath.Value = path + ".missing";
            Assert.AreEqual((true, false, true), (row.IsFileMissing.Value, row.IsTypeUnknown.Value, row.ObserveHasErrors.Value));
            Assert.IsTrue(method.BasicSetting!.ObserveHasErrors.Value);
        });
        row.RemoveCommand.Execute();
        Assert.AreEqual(0, identification.DataBaseViewModels.Count);
        Assert.AreEqual("None", row.Name.Value);
        Assert.IsFalse(row.ObserveHasErrors.Value);
    }

    /// <summary>The search settings are made for the kind of the first library, and have its name.</summary>
    [TestMethod]
    public void AnotherLibraryHasItsOwnSearchSettings() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.LCMS));
        var identification = method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        string? chosen = null;
        var broker = new MessageBroker();
        broker.Subscribe<OpenFileRequest>(request => request.Run(chosen!));
        using var row = new BasicLibraryViewModel(identification, broker);
        var (msp, text) = (typeof(LcmsMspAnnotatorSettingModel), typeof(LcmsTextDBAnnotatorSettingModel));
        foreach (var (extension, annotator) in new[] { (".msp", msp), (".txt", text), (".msp", msp), (".msp", msp) }) {
            WithFile(extension, path => {
                chosen = path;
                // The program makes them a moment after the library is added, but not in the first moment of the page.
                Assert.IsTrue(SpinWait.SpinUntil(() => {
                    row.BrowseCommand.Execute();
                    return SpinWait.SpinUntil(() => identification.AnnotatorViewModels.Count > 0, TimeSpan.FromSeconds(2));
                }, TimeSpan.FromSeconds(20)));
                Assert.AreEqual(path, ((DataBaseSettingViewModel)identification.DataBaseViewModels.Single()).DataBasePath.Value);
                var settings = identification.AnnotatorViewModels.Single();
                Assert.IsInstanceOfType(settings.Model, annotator);
                StringAssert.StartsWith(settings.AnnotatorID.Value, Path.GetFileNameWithoutExtension(path));
            });
        }
    }

    [DataTestMethod]
    [DataRow(".MSP")]
    [DataRow(".library")]
    public void ALibraryOfAnUnknownKindIsAnErrorOfTheRow(string extension) {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.LCMS));
        var identification = method.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        var row = (BasicLibraryViewModel)method.BasicSetting!.Library;
        WithFile(extension, path => {
            identification.AddDataBase(path);
            Assert.AreEqual((false, true, true), (row.IsFileMissing.Value, row.IsTypeUnknown.Value, row.ObserveHasErrors.Value));
            Assert.IsTrue(method.BasicSetting.ObserveHasErrors.Value);
            ((DataBaseSettingViewModel)identification.DataBaseViewModels.Single()).DBSource.Value = DataBaseSource.Msp;
            Assert.AreEqual((false, false), (row.IsTypeUnknown.Value, method.BasicSetting.ObserveHasErrors.Value));
        });
    }

    [TestMethod]
    public void MoreThanOneLibraryIsOnlyNamed() {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS);
        using var method = CreateMethod(model);
        var row = (BasicLibraryViewModel)method.BasicSetting!.Library;
        foreach (var name in new[] { "first.msp", "second.msp" }) {
            ((IdentifySettingModel)model.IdentifySettingModel!).AddDataBase().DataBasePath = name;
        }
        Assert.IsNull(row.Library.Value);
        Assert.AreEqual(("first, second", null, true, false), (row.Name.Value, row.FilePath.Value, row.IsOnlyNamed.Value, row.RemoveCommand.CanExecute()));
        Assert.IsFalse(row.ObserveHasErrors.Value, "The page of the libraries shows their errors.");
        Assert.AreSame(method.SettingViewModels.OfType<IdentifySettingViewModel>().Single(), row.Page.Page);
    }

    [TestMethod]
    public void TheLipidRowSaysWhatIsChosen() {
        var model = BasicSettingTestProject.Create(MachineCategory.LCMS, TargetOmics.Lipidomics);
        using var method = CreateMethod(model);
        var row = (BasicLipidViewModel)method.BasicSetting!.Library;
        var libraries = (IdentifySettingModel)model.IdentifySettingModel!;
        foreach (var library in libraries.DataBaseModels.ToArray()) {
            libraries.RemoveDataBase(library);
        }
        Assert.IsNull(row.Library.Value);
        Assert.AreEqual("No lipid library file (LBM) is set.", row.Summary.Value);

        libraries.AddDataBase().DataBasePath = "library.lbm2";
        Assert.IsNotNull(row.Library.Value);
        StringAssert.Matches(row.Summary.Value, new(@"^\d+ of \d+ classes, CH3COONH4$"));
        var numbers = row.Summary.Value.Split(' ');
        Assert.IsTrue(int.Parse(numbers[0]) > 0 && int.Parse(numbers[0]) <= int.Parse(numbers[2]), row.Summary.Value);
    }

    [TestMethod]
    public void EveryPageHasItsNameInTheList() {
        foreach (var category in Enum.GetValues(typeof(MachineCategory)).Cast<MachineCategory>()) {
            using var method = CreateMethod(BasicSettingTestProject.Create(category));
            foreach (var page in method.SettingViewModels) {
                Assert.AreNotEqual(string.Empty, new SettingPageLink(page).Name);
            }
        }
    }

    private static MethodSettingViewModel CreateMethod(MethodSettingModel model) => new(model, Observable.Return(true));

    // The name of the alignment result and some fields are made from the time.
    private static bool IsNotTime(KeyValuePair<string, string> field) => !field.Key.Contains("Date");

    private static void AssertNoDifference(IReadOnlyDictionary<string, string> expected, IReadOnlyDictionary<string, string> actual) =>
        Assert.AreEqual(string.Empty, string.Join(Environment.NewLine, BasicSettingTestProject.Differences(expected, actual)));

    private static void WithFile(string extension, Action<string> use) {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + extension);
        try {
            File.WriteAllText(path, string.Empty);
            use(path);
        }
        finally {
            File.Delete(path);
        }
    }
}
