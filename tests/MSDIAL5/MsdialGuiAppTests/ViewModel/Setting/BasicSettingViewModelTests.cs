using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.ViewModel.Dims;
using CompMs.App.Msdial.ViewModel.Imms;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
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
        Assert.AreEqual(!isGcms, basic.Instrument is not null);
        Assert.AreEqual(!isGcms, basic.Deconvolution is not null, "MS/MS abundance cut off");
        Assert.AreEqual(!isGcms, basic.DataCollection is not null, "MS1 and MS2 tolerance");
        Assert.AreEqual(category == MachineCategory.IFMS, basic.Ms1Selection is DimsDataCollectionSettingViewModel);
        Assert.AreEqual(category == MachineCategory.IMMS, basic.Ms1Selection is ImmsDataCollectionSettingViewModel);
        Assert.AreEqual(category is MachineCategory.IFMS or MachineCategory.IMMS, basic.Ms1Selection is not null, "Imaging has no choice to make here.");
        Assert.AreEqual(category is MachineCategory.LCIMMS or MachineCategory.IMMS or MachineCategory.IIMMS, basic.Mobility is not null);
    }

    [TestMethod]
    public void AProteomicsProjectStartsWithTheOtherPagesAsBefore() {
        using var method = CreateMethod(BasicSettingTestProject.Create(MachineCategory.LCMS, TargetOmics.Proteomics));
        Assert.IsNull(method.BasicSetting);
        Assert.IsNull(method.BasicAnnotation);
        CollectionAssert.AreEqual(
            new[] { typeof(DataCollectionSettingViewModel), typeof(PeakDetectionSettingViewModel), typeof(DeconvolutionSettingViewModel), typeof(IdentifySettingViewModel), typeof(MassRecalibrationSettingViewModel), typeof(AdductIonSettingViewModel), typeof(AlignmentParameterSettingViewModel), typeof(IsotopeTrackSettingViewModel) },
            method.SettingViewModels.Select(page => page.GetType()).ToArray());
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
        Assert.AreSame(method.BasicAnnotation!.Page, method.Next(method.BasicSetting), "Next leads to the annotation.");
        Assert.AreSame(method.SettingViewModels[2], method.Next(method.BasicAnnotation.Page), "Next leads to the first page of all settings.");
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
    public void WhatAReanalysisDoesNotRepeatIsReadOnlyHereToo(ProcessOption option, bool isReadOnlyPeakDetection, bool isReadOnlyAnnotation) {
        foreach (var category in new[] { MachineCategory.LCMS, MachineCategory.IFMS, MachineCategory.GCMS, }) {
            using var method = CreateMethod(BasicSettingTestProject.Create(category, option: option));
            var basic = method.BasicSetting!;
            Assert.AreEqual((isReadOnlyPeakDetection, isReadOnlyAnnotation, isReadOnlyAnnotation), (basic.IsReadOnlyPeakDetection, basic.IsReadOnlyAnnotation, method.BasicAnnotation!.IsReadOnly), category.ToString());
        }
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
}
