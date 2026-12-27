using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.View.Help;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.Common.Enum;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using static CompMs.App.Msdial.View.Setting.Tests.SettingDialogDriver;

namespace CompMs.App.Msdial.View.Setting.Tests;

/// <summary>The page "Peaks" and the list of the pages in the settings window, as a person sees and uses them.</summary>
[TestClass]
public class BasicSettingViewTests
{
    private const string AnnotationIsNext = "The annotation settings come next: press Next.";
    private const string ToCorrect = "Correct these pages before you press Run:";

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(MachineCategory.LCMS, TargetOmics.Metabolomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:")]
    [DataRow(MachineCategory.LCMS, TargetOmics.Lipidomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:")]
    [DataRow(MachineCategory.LCIMMS, TargetOmics.Metabolomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:")]
    [DataRow(MachineCategory.IFMS, TargetOmics.Metabolomics, "Instrument:|MS1 selection method:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:")]
    [DataRow(MachineCategory.IMMS, TargetOmics.Lipidomics, "Instrument:|MS1 selection method:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:")]
    [DataRow(MachineCategory.IDIMS, TargetOmics.Lipidomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:")]
    [DataRow(MachineCategory.IIMMS, TargetOmics.Metabolomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:")]
    [DataRow(MachineCategory.GCMS, TargetOmics.Metabolomics, "Mass accuracy:|Minimum peak height:")]
    public void ThePageShowsTheRowsOfItsKindOfProject(MachineCategory category, TargetOmics omics, string rows) => OnBasicPage(category, omics, (window, _) => {
        Assert.AreEqual(rows, string.Join("|", Rows(window).Select(row => row.PrependLabel)));
        foreach (var row in Rows(window)) {
            Assert.IsNotNull(SettingHelp.GetSlug(row), $"{row.PrependLabel} has no help mark.");
        }
        Assert.IsTrue(Texts(window).Any(text => text.StartsWith("Your data:")));
        Assert.IsTrue(Texts(window).Contains(AnnotationIsNext));
        Assert.IsFalse(SaysEnough(window), "The page after this one says it.");
    });

    [TestMethod]
    [TestCategory("UI")]
    public void TheMassAccuracyOfGcmsIsTheOneOfThePeakDetection() => OnBasicPage(MachineCategory.GCMS, TargetOmics.Metabolomics, (window, wizard) => {
        Choose(window, "Accurate");
        var peakDetection = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<GcmsPeakDetectionSettingViewModel>().Single();
        Assert.IsTrue(peakDetection.IsAccurateMS.Value);
        Choose(window, "Nominal");
        Assert.IsFalse(peakDetection.IsAccurateMS.Value);
    });

    [TestMethod]
    [TestCategory("UI")]
    public void AValueTypedHereIsTheOneOfTheOtherPageAndBack() => OnBasicPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        Type(Box(window, "TextBox_MinimumPeakHeight"), "4321");
        Show<PeakDetectionSettingViewModel>(window, wizard);
        var box = Box(window, "TextBox_MinimumPeakHeight");
        Assert.AreEqual("4321", box.Text);
        Type(box, "high");
        Assert.IsTrue(Validation.GetHasError(box));
        Show<BasicSettingViewModel>(window, wizard);
        box = Box(window, "TextBox_MinimumPeakHeight");
        Assert.AreEqual("high", box.Text, "The text that is no number is the same on both pages.");
        Assert.IsTrue(Validation.GetHasError(box));
        const string reason = "Amplitude should be zero or a positive whole number.";
        Assert.AreEqual(reason, box.ToolTip);
        Assert.IsTrue(Visible<TextBlock>(AdornerLayer.GetAdornerLayer(box)).Any(text => text.Text == reason), "The reason is below the box.");
        Assert.IsFalse(Texts(window).Any(text => text.StartsWith("Lower peaks are left out.")), "The sentence makes room for the reason.");
        Assert.IsFalse(Texts(window).Contains(AnnotationIsNext) || Button(window, "Next").IsEnabled);
        Type(box, "1000");
        Assert.IsTrue(Texts(window).Any(text => text.StartsWith("Lower peaks are left out.")));
        Assert.IsTrue(Texts(window).Contains(AnnotationIsNext) && Button(window, "Next").IsEnabled && Button(window, "Run").IsEnabled);
    });

    [TestMethod]
    [TestCategory("UI")]
    public void TheInstrumentStaysChosenWhenThePageIsLeft() => OnBasicPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        var instrument = wizard.MethodSettingViewModel.Value!.BasicSetting!.Instrument!;
        ComboBox Choice() => Visible<ComboBox>(window).Single(box => AutomationProperties.GetAutomationId(box) == "ComboBox_InstrumentTolerance");
        Assert.AreSame(InstrumentTolerance.NotChosen, Choice().SelectedItem);
        Choice().SelectedItem = InstrumentTolerance.OrbitrapOrFtIcr;
        Update(window);
        Assert.AreEqual(("0.005", "0.01"), (Box(window, "TextBox_Ms1Tolerance").Text, Box(window, "TextBox_Ms2Tolerance").Text));
        Assert.IsFalse(Visible<Button>(window).Any(button => button.Content is string text && text.StartsWith("Use ")));

        Show<IdentifySettingViewModel>(window, wizard);
        Assert.AreSame(InstrumentTolerance.OrbitrapOrFtIcr, instrument.Instrument.Value);
        Show<BasicSettingViewModel>(window, wizard);
        Assert.AreSame(InstrumentTolerance.OrbitrapOrFtIcr, Choice().SelectedItem);

        Type(Box(window, "TextBox_Ms1Tolerance"), "0.02");
        Assert.IsTrue(Texts(window).Contains("MS1 tolerance is 0.02. The usual value for this instrument is 0.005."));
        Press(window, "Use 0.005");
        Assert.AreEqual("0.005", Box(window, "TextBox_Ms1Tolerance").Text);
    });

    [TestMethod]
    [TestCategory("UI")]
    public void AnErrorOnAnotherPageIsNamedAboveTheButtons() => OnBasicPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        Assert.IsFalse(Texts(window).Contains(ToCorrect));
        var alignment = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<AlignmentParameterSettingViewModel>().Single();
        alignment.PeakCountFilter.Value = "many";
        Update(window);
        Assert.IsTrue(Texts(window).Contains(ToCorrect));
        Press(window, "Alignment parameters");
        Assert.AreSame(alignment, wizard.SelectedSettingViewModel.Value);
        Assert.AreSame(alignment, List(window).SelectedItem);
        Assert.IsFalse(Texts(window).Contains(ToCorrect), "This page marks the error itself.");
    });

    /// <summary>The page has the choice of the method, but not the boxes that go with it. Those are on the page "Data collection".</summary>
    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(MachineCategory.IFMS, "TIC(total ion current)", "Average MS1 spectra by m/z", "Width of mz to average")]
    [DataRow(MachineCategory.IMMS, "TIC(total ion current)", "Average(average all ms1 spectrums)", "Width of drift time to average")]
    public void AWrongBoxOfTheChosenMethodIsNamedWithItsPage(MachineCategory category, string oneScanThere, string averageThere, string width) => OnBasicPage(category, TargetOmics.Metabolomics, (window, wizard) => {
        const string oneScan = "Scan with the highest total signal (TIC)", average = "Average of all scans";
        TextBox Width() => Visible<LabeledContent>(window).Where(row => Equals(row.PrependLabel, width)).SelectMany(Visible<TextBox>).Single();
        bool IsChosen(string name) => Visible<RadioButton>(window).Single(button => Equals(button.Content, name)).IsChecked == true;

        Choose(window, average);
        Show<DataCollectionSettingViewModel>(window, wizard);
        Assert.IsTrue(IsChosen(averageThere));
        Type(Width(), "wide");
        Assert.IsFalse(Button(window, "Run").IsEnabled || Button(window, "Next").IsEnabled);
        Assert.IsFalse(Texts(window).Contains(ToCorrect), "This page marks the error itself.");

        Show<BasicSettingViewModel>(window, wizard);
        Assert.IsTrue(IsChosen(average) && Texts(window).Contains(ToCorrect));
        Assert.IsFalse(Button(window, "Run").IsEnabled);
        Choose(window, oneScan);
        Assert.IsFalse(Texts(window).Contains(ToCorrect), "One scan needs no width.");
        Assert.IsTrue(Button(window, "Run").IsEnabled);
        Choose(window, average);
        Press(window, "Data collection");
        Assert.IsInstanceOfType(wizard.SelectedSettingViewModel.Value, typeof(DataCollectionSettingViewModel));
        Assert.AreEqual("wide", Width().Text);
        Type(Width(), "0.02");
        Assert.IsTrue(Button(window, "Run").IsEnabled && Button(window, "Next").IsEnabled);

        Choose(window, oneScanThere);
        Assert.IsFalse(Width().IsEnabled);
        Show<BasicSettingViewModel>(window, wizard);
        Assert.IsTrue(IsChosen(oneScan));
    });

    public static IEnumerable<object[]> Lists {
        get {
            yield return [MachineCategory.LCMS, TargetOmics.Metabolomics, "Peaks|Annotation", "Data collection|Peak detection|Spectrum deconvolution|Mass recalibration|Adduct ion|Alignment parameters|Isotope tracking"];
            yield return [MachineCategory.LCMS, TargetOmics.Lipidomics, "Peaks|Annotation", "Data collection|Peak detection|Spectrum deconvolution|Mass recalibration|Adduct ion|Alignment parameters|Isotope tracking"];
            yield return [MachineCategory.LCMS, TargetOmics.Proteomics, "", "Data collection|Peak detection|Spectrum deconvolution|Annotation|Mass recalibration|Adduct ion|Alignment parameters|Isotope tracking"];
            yield return [MachineCategory.LCIMMS, TargetOmics.Metabolomics, "Peaks|Annotation", "Data collection|Peak detection|Spectrum deconvolution|Adduct ion|Alignment parameters|Mobility parameters"];
            yield return [MachineCategory.IFMS, TargetOmics.Metabolomics, "Peaks|Annotation", "Data collection|Peak detection|Spectrum deconvolution|Adduct ion|Alignment parameters"];
            yield return [MachineCategory.IMMS, TargetOmics.Lipidomics, "Peaks|Annotation", "Data collection|Peak detection|Spectrum deconvolution|Adduct ion|Alignment parameters|Mobility parameters"];
            yield return [MachineCategory.IDIMS, TargetOmics.Lipidomics, "Peaks|Annotation", "Data collection|Peak detection|Spectrum deconvolution|Adduct ion|Alignment parameters"];
            yield return [MachineCategory.IIMMS, TargetOmics.Metabolomics, "Peaks|Annotation", "Data collection|Peak detection|Spectrum deconvolution|Adduct ion|Alignment parameters|Mobility parameters"];
            yield return [MachineCategory.GCMS, TargetOmics.Metabolomics, "Peaks|Annotation", "Data collection|Peak detection|Spectrum deconvolution|Alignment parameters"];
        }
    }

    /// <summary>The page "Annotation" is in the list once: with the basic settings, or at its old place where the project has none.</summary>
    [TestMethod]
    [TestCategory("UI")]
    [DynamicData(nameof(Lists))]
    public void TheListHasTheBasicPagesFirstAndThenTheOthers(MachineCategory category, TargetOmics omics, string basicPages, string otherPages) => OnBasicPage(category, omics, (window, _) => {
        var hasBasicPages = basicPages.Length > 0;
        Assert.AreEqual($"Project parameters|Raw measurement files|Measurement parameters|{basicPages}{(hasBasicPages ? "|" : "")}{otherPages}", string.Join("|", Labels(window)));
        var headers = Visible<TextBlock>(List(window)).Where(text => text.FontStyle == FontStyles.Italic).Select(text => text.Text);
        CollectionAssert.AreEqual(hasBasicPages ? new[] { "Basic settings", "All settings (optional)" } : [], headers.ToArray());
    });

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(12d)]
    [DataRow(18d)]
    public void TheHeadersAreBetweenThePagesAndNoPagesThemselves(double fontSize) => OnBasicPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, _) => {
        window.FontSize = fontSize;
        Update(window);
        var list = List(window);
        double Top(FrameworkElement element) => element.TranslatePoint(new Point(), list).Y;
        ListBoxItem Item(string name) => Visible<ListBoxItem>(list).Single(item => Visible<Label>(item).Any(label => Equals(label.Content, name)));
        foreach (var (before, name, after) in new[] { ("Measurement parameters", "Basic settings", "Peaks"), ("Annotation", "All settings (optional)", "Data collection") }) {
            var header = Visible<TextBlock>(list).Single(text => text.Text == name);
            Assert.IsTrue(Top(Item(before)) + Item(before).ActualHeight <= Top(header) && Top(header) + header.ActualHeight <= Top(Item(after)), $"{name} is between the two pages.");
            var hit = list.InputHitTest(header.TranslatePoint(new Point(header.ActualWidth / 2, header.ActualHeight / 2), list)) as DependencyObject;
            while (hit is not null and not ListBox) {
                Assert.IsNotInstanceOfType(hit, typeof(ListBoxItem), "A click on the header chooses no page.");
                hit = VisualTreeHelper.GetParent(hit);
            }
        }
        Assert.IsTrue(Top(Item("Peaks")) + Item("Peaks").ActualHeight == Top(Item("Annotation")), "The two basic pages are next to each other.");
    });

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(MachineCategory.LCMS)]
    [DataRow(MachineCategory.LCIMMS)]
    [DataRow(MachineCategory.GCMS)]
    public void AnErrorIsNamedAsTheListNamesItsPage(MachineCategory category) => OnBasicPage(category, TargetOmics.Metabolomics, (window, wizard) => {
        var pages = wizard.DatasetSettingViewModel.Value!.SettingViewModels.Concat(wizard.MethodSettingViewModel.Value!.SettingViewModels);
        CollectionAssert.AreEqual(Labels(window).Except(["Project parameters"]).ToArray(), pages.Select(page => new SettingPageLink(page).Name).ToArray());
    });

    [TestMethod]
    [TestCategory("UI")]
    public void TheIonMobilityPageIsReachedFromHere() => OnBasicPage(MachineCategory.LCIMMS, TargetOmics.Metabolomics, (window, wizard) => {
        Press(window, "Mobility parameters");
        Assert.IsInstanceOfType(wizard.SelectedSettingViewModel.Value, typeof(MobilitySettingViewModel));
    });

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(ProcessOption.All, true, true)]
    [DataRow(ProcessOption.Identification | ProcessOption.Alignment, false, true)]
    [DataRow(ProcessOption.Alignment, false, false)]
    public void WhatAReanalysisDoesNotRepeatCannotBeChangedHere(ProcessOption option, bool canChangePeaks, bool canChangeAnnotation) => OnBasicPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, _) => {
        foreach (var id in new[] { "TextBox_MinimumPeakHeight", "TextBox_MsmsAbundanceCutOff", "TextBox_Ms1Tolerance", "TextBox_Ms2Tolerance" }) {
            Assert.AreEqual(canChangePeaks, Box(window, id).IsEnabled, id);
        }
        Assert.AreEqual(canChangePeaks, Visible<ComboBox>(window).Single(box => AutomationProperties.GetAutomationId(box) == "ComboBox_InstrumentTolerance").IsEnabled);
        Assert.IsTrue(Visible<SettingHelpMark>(window).All(mark => mark.IsVisible), "The help stays.");
        Assert.AreEqual(!canChangePeaks, Texts(window).Contains("The grey settings belong to the first run and cannot be changed here."));
        Assert.AreEqual(option != ProcessOption.All, Texts(window).Contains("Chosen when the project was made. It cannot be changed any more."));
        Assert.AreEqual(canChangeAnnotation, Texts(window).Contains(AnnotationIsNext));
    }, option);
}
