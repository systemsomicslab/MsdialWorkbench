using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.View.Help;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.App.Msdial.ViewModel.Setting.Tests;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Setting.Tests;

/// <summary>The basic settings in the settings window, as a person sees and uses them.</summary>
[TestClass]
public class BasicSettingViewTests
{
    private const string Header = "All settings (optional)";
    private const string ToCorrect = "Correct these pages before you press Run:";

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(MachineCategory.LCMS, TargetOmics.Metabolomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:|Library:")]
    [DataRow(MachineCategory.LCMS, TargetOmics.Lipidomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:|Lipid classes and solvent type:")]
    [DataRow(MachineCategory.LCIMMS, TargetOmics.Metabolomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:|Library:")]
    [DataRow(MachineCategory.IFMS, TargetOmics.Metabolomics, "Instrument:|MS1 selection method:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:|Library:")]
    [DataRow(MachineCategory.IMMS, TargetOmics.Lipidomics, "Instrument:|MS1 selection method:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:|Lipid classes and solvent type:")]
    [DataRow(MachineCategory.IDIMS, TargetOmics.Lipidomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:|Lipid classes and solvent type:")]
    [DataRow(MachineCategory.IIMMS, TargetOmics.Metabolomics, "Instrument:|Minimum peak height:|MS/MS abundance cut off:|MS1 tolerance:|MS2 tolerance:|Library:")]
    [DataRow(MachineCategory.GCMS, TargetOmics.Metabolomics, "Mass accuracy:|Minimum peak height:|MSP file:|RI or RT:|Index file:")]
    public void ThePageShowsTheRowsOfItsKindOfProject(MachineCategory category, TargetOmics omics, string rows) => OnBasicPage(category, omics, (window, _) => {
        Assert.AreEqual(rows, string.Join("|", Rows(window).Select(row => row.PrependLabel)));
        foreach (var row in Rows(window)) {
            Assert.IsNotNull(SettingHelp.GetSlug(row), $"{row.PrependLabel} has no help mark.");
        }
        Assert.IsTrue(Texts(window).Any(text => text.StartsWith("Your data:")));
    });

    [TestMethod]
    [TestCategory("UI")]
    public void TheIndexFileIsAskedForOnlyWithRi() => OnBasicPage(MachineCategory.GCMS, TargetOmics.Metabolomics, (window, wizard) => {
        Assert.IsTrue(Texts(window).Contains("Missing: press Set, or choose RT."));
        Assert.IsFalse(Texts(window).Contains(ToCorrect), "It is corrected here, not on the page Identification.");
        Assert.IsFalse(Button(window, "Next").IsEnabled);
        Assert.IsFalse(SaysEnough(window));
        Choose(window, "Retention time (RT)");
        Assert.IsTrue(SaysEnough(window));
        Assert.IsFalse(Rows(window).Any(row => Equals(row.PrependLabel, "Index file:")));
        Assert.IsTrue(Button(window, "Next").IsEnabled && Button(window, "Run").IsEnabled);

        var library = Box(window, "TextBox_MspFilePath");
        Assert.IsFalse(ToolTipService.GetIsEnabled(library), "An empty box has no tool tip.");
        Type(library, "my_library.msp");
        Assert.AreEqual(("my_library.msp", true), (library.ToolTip, ToolTipService.GetIsEnabled(library)));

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
        Assert.IsFalse(SaysEnough(window) || Button(window, "Next").IsEnabled);
        Type(box, "1000");
        Assert.IsTrue(Texts(window).Any(text => text.StartsWith("Lower peaks are left out.")));
        Assert.IsTrue(SaysEnough(window) && Button(window, "Next").IsEnabled && Button(window, "Run").IsEnabled);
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
        Assert.IsTrue(SaysEnough(window));
        Assert.IsFalse(Texts(window).Contains(ToCorrect));
        var alignment = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<AlignmentParameterSettingViewModel>().Single();
        alignment.PeakCountFilter.Value = "many";
        Update(window);
        Assert.IsTrue(Texts(window).Contains(ToCorrect));
        Assert.IsFalse(SaysEnough(window), "Nobody is told to run with an error.");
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
        Assert.IsFalse(SaysEnough(window) || Button(window, "Run").IsEnabled);
        Choose(window, oneScan);
        Assert.IsFalse(Texts(window).Contains(ToCorrect), "One scan needs no width.");
        Assert.IsTrue(SaysEnough(window) && Button(window, "Run").IsEnabled);
        Choose(window, average);
        Press(window, "Data collection");
        Assert.IsInstanceOfType(wizard.SelectedSettingViewModel.Value, typeof(DataCollectionSettingViewModel));
        Assert.AreEqual("wide", Width().Text);
        Type(Width(), "0.02");
        Assert.IsTrue(Button(window, "Run").IsEnabled && Button(window, "Next").IsEnabled);

        Choose(window, oneScanThere);
        Assert.IsFalse(Width().IsEnabled);
        Show<BasicSettingViewModel>(window, wizard);
        Assert.IsTrue(IsChosen(oneScan) && SaysEnough(window));
    });

    [TestMethod]
    [TestCategory("UI")]
    public void TheRowOfTheLibrarySaysWhatIsWrongWithTheFile() => OnBasicPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        const string unknown = "The ending of this file is not known. Choose the database type on the page Identification.", missing = "This file was not found.";
        var identification = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        TextBlock Name() => Visible<TextBlock>(window).Single(text => AutomationProperties.GetAutomationId(text) == "TextBlock_Library");
        Assert.AreEqual(("None", null), (Name().Text, Name().ToolTip));

        // An existing file, whose ending is not one of a library.
        identification.AddDataBase(typeof(BasicSettingViewTests).Assembly.Location);
        Update(window);
        Assert.AreEqual((Path.GetFileName(typeof(BasicSettingViewTests).Assembly.Location), typeof(BasicSettingViewTests).Assembly.Location), (Name().Text, Name().ToolTip));
        Assert.IsTrue(Texts(window).Contains(unknown) && !Texts(window).Contains(missing));
        Assert.IsFalse(SaysEnough(window) || Texts(window).Contains(ToCorrect));
        var open = Visible<Button>(window).Single(button => button.CommandParameter == identification);
        Assert.AreEqual("Open Identification", $"{string.Format(open.ContentStringFormat, open.Content)}");

        ((DataBaseSettingViewModel)identification.DataBaseViewModels.Single()).DataBasePath.Value = "missing.msp";
        Update(window);
        Assert.IsTrue(Texts(window).Contains(missing) && !Texts(window).Contains(unknown));
        Press(window, "Remove");
        Assert.AreEqual("None", Name().Text);
        Assert.IsTrue(SaysEnough(window) && !Texts(window).Contains(missing));
    });

    [TestMethod]
    [TestCategory("UI")]
    public void AFastaLibraryIsNamedAsOneThatIsNotSearched() => OnBasicPage(MachineCategory.LCIMMS, TargetOmics.Metabolomics, (window, wizard) => {
        const string notSearched = "A FASTA library is searched only in LC-MS without ion mobility. Choose another library, or remove this one.";
        var identification = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<IdentifySettingViewModel>().Single();
        var file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.fasta");
        File.WriteAllText(file, string.Empty);
        try {
            identification.AddDataBase(file);
            Update(window);
            Assert.IsTrue(Texts(window).Contains(notSearched));
            Assert.IsFalse(Texts(window).Any(text => text.StartsWith("The ending of this file is not known.") || text == "This file was not found." || text == ToCorrect));
            Assert.IsFalse(SaysEnough(window) || Button(window, "Run").IsEnabled);

            Show<IdentifySettingViewModel>(window, wizard);
            Assert.IsTrue(Texts(window).Contains(notSearched), "The page of the libraries says it too.");
            Assert.IsFalse(Visible<GroupBox>(window).Any(group => Equals(group.Header, "Peptide database setting")));
            var type = Visible<ComboBox>(window).Single(box => box.ItemsSource is IEnumerable<DataBaseSource>);
            CollectionAssert.DoesNotContain(type.Items, DataBaseSource.Fasta);
            Assert.AreEqual((-1, true), (type.SelectedIndex, Validation.GetHasError(type)), "No type is chosen, and the box is marked.");
            var library = (DataBaseSettingViewModel)identification.DataBaseViewModels.Single();
            Assert.AreEqual(DataBaseSource.Fasta, library.DBSource.Value);
            type.SelectedItem = DataBaseSource.Msp;
            Update(window);
            Assert.AreEqual(DataBaseSource.Msp, library.DBSource.Value);
            Assert.IsFalse(Texts(window).Contains(notSearched));
            Assert.IsTrue(Button(window, "Run").IsEnabled);
        }
        finally {
            File.Delete(file);
        }
    });

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(ProcessOption.All)]
    [DataRow(ProcessOption.Identification | ProcessOption.Alignment)]
    public void TheLibraryFileOfGcmsThatIsNotThereIsMarkedOnBothPages(ProcessOption option) => OnBasicPage(MachineCategory.GCMS, TargetOmics.Metabolomics, (window, wizard) => {
        const string missing = "This file was not found.", sentence = "Your library of EI spectra.";
        var identification = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<GcmsIdentificationSettingViewModel>().Single();
        identification.UseRT.Value = true;
        Update(window);
        TextBox Library() => Box(window, "TextBox_MspFilePath");
        bool SaysMissing() => Visible<TextBlock>(AdornerLayer.GetAdornerLayer(Library())).Any(text => text.Text == missing && text.Foreground == Brushes.Red);
        bool SaysSentence() => Texts(window).Any(text => text.StartsWith(sentence));
        void AssertBasicPage(bool isMissing) {
            Assert.AreEqual((isMissing, isMissing, !isMissing), (Validation.GetHasError(Library()), SaysMissing(), SaysSentence()));
            Assert.AreEqual((!isMissing, !isMissing, !isMissing), (SaysEnough(window), Button(window, "Next").IsEnabled, Button(window, "Run").IsEnabled));
            Assert.IsFalse(Texts(window).Contains(ToCorrect), "It is corrected here, not on the page Identification.");
        }

        AssertBasicPage(isMissing: false);
        Type(Library(), "missing.msp");
        AssertBasicPage(isMissing: true);
        Assert.AreEqual("missing.msp", Library().ToolTip);

        Show<GcmsIdentificationSettingViewModel>(window, wizard);
        Assert.AreEqual("missing.msp", Library().Text);
        Assert.IsTrue(Validation.GetHasError(Library()) && SaysMissing());
        Assert.AreEqual(missing, Library().ToolTip);
        Assert.IsFalse(Button(window, "Next").IsEnabled || Button(window, "Run").IsEnabled);
        Show<GcmsAlignmentParameterSettingViewModel>(window, wizard);
        Assert.IsTrue(Texts(window).Contains(ToCorrect) && Button(window, "Identification").IsEnabled, "The other pages name the page.");

        Show<GcmsIdentificationSettingViewModel>(window, wizard);
        Type(Library(), string.Empty);
        Assert.IsFalse(Validation.GetHasError(Library()) || SaysMissing());
        Assert.IsTrue(Button(window, "Next").IsEnabled && Button(window, "Run").IsEnabled);
        Show<BasicSettingViewModel>(window, wizard);
        AssertBasicPage(isMissing: false);
        Type(Library(), typeof(BasicSettingViewTests).Assembly.Location);
        AssertBasicPage(isMissing: false);
    }, option);

    /// <summary>The alignment does not read the library, and the box cannot be changed.</summary>
    [TestMethod]
    [TestCategory("UI")]
    public void AnAlignmentOfGcmsRunsWithoutTheLibraryFile() => OnBasicPage(MachineCategory.GCMS, TargetOmics.Metabolomics, (window, wizard) => {
        var identification = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<GcmsIdentificationSettingViewModel>().Single();
        identification.UseRT.Value = true;
        identification.MspFilePath.Value = "missing.msp";
        Update(window);
        Assert.IsFalse(Box(window, "TextBox_MspFilePath").IsEnabled);
        Assert.IsFalse(Validation.GetHasError(Box(window, "TextBox_MspFilePath")), "Nothing is wrong with this run.");
        Assert.IsTrue(Button(window, "Next").IsEnabled && Button(window, "Run").IsEnabled);
        Assert.IsFalse(Texts(window).Contains(ToCorrect));
        Show<GcmsIdentificationSettingViewModel>(window, wizard);
        Assert.AreEqual(("missing.msp", false, false), (Box(window, "TextBox_MspFilePath").Text, Box(window, "TextBox_MspFilePath").IsEnabled, Validation.GetHasError(Box(window, "TextBox_MspFilePath"))));
    }, ProcessOption.Alignment);

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(12d)]
    [DataRow(18d)]
    public void TheOtherPagesFollowBelowAHeaderThatIsNoPage(double fontSize) => OnBasicPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        window.FontSize = fontSize;
        Update(window);
        CollectionAssert.AreEqual(
            new[] { "Project parameters", "Raw measurement files", "Measurement parameters", "Basic settings", "Data collection", "Peak detection", "Spectrum deconvolution", "Identification", "Mass recalibration", "Adduct ion", "Alignment parameters", "Isotope tracking" },
            Labels(window));

        var list = List(window);
        double Top(FrameworkElement element) => element.TranslatePoint(new Point(), list).Y;
        ListBoxItem Item(int index) => (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(wizard.MethodSettingViewModel.Value!.SettingViewModels[index]);
        var header = Visible<TextBlock>(list).Single(text => text.Text == Header);
        Assert.IsTrue(Top(Item(0)) + Item(0).ActualHeight <= Top(header) && Top(header) + header.ActualHeight <= Top(Item(1)), "The header is between the two pages.");
        var hit = list.InputHitTest(header.TranslatePoint(new Point(header.ActualWidth / 2, header.ActualHeight / 2), list)) as DependencyObject;
        while (hit is not null and not ListBox) {
            Assert.IsNotInstanceOfType(hit, typeof(ListBoxItem), "A click on the header chooses no page.");
            hit = VisualTreeHelper.GetParent(hit);
        }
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
    public void AProteomicsProjectHasNeitherThePageNorTheHeader() => OnBasicPage(MachineCategory.LCMS, TargetOmics.Proteomics, (window, _) => {
        Assert.IsFalse(Labels(window).Contains("Basic settings"));
        Assert.IsFalse(Texts(window).Contains(Header));
    });

    [TestMethod]
    [TestCategory("UI")]
    public void TheIonMobilityPageIsReachedFromHere() => OnBasicPage(MachineCategory.LCIMMS, TargetOmics.Metabolomics, (window, wizard) => {
        Press(window, "Mobility parameters");
        Assert.IsInstanceOfType(wizard.SelectedSettingViewModel.Value, typeof(MobilitySettingViewModel));
    });

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(ProcessOption.Identification | ProcessOption.Alignment, false, true)]
    [DataRow(ProcessOption.Alignment, false, false)]
    public void WhatAReanalysisDoesNotRepeatCannotBeChangedHere(ProcessOption option, bool canChangePeaks, bool canChangeLibrary) => OnBasicPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, _) => {
        foreach (var id in new[] { "TextBox_MinimumPeakHeight", "TextBox_MsmsAbundanceCutOff", "TextBox_Ms1Tolerance", "TextBox_Ms2Tolerance" }) {
            Assert.AreEqual(canChangePeaks, Box(window, id).IsEnabled, id);
        }
        Assert.AreEqual(canChangePeaks, Visible<ComboBox>(window).Single(box => AutomationProperties.GetAutomationId(box) == "ComboBox_InstrumentTolerance").IsEnabled);
        Assert.AreEqual(canChangeLibrary, Button(window, "Browse").IsEnabled);
        Assert.IsTrue(Visible<SettingHelpMark>(window).All(mark => mark.IsVisible), "The help stays.");
        Assert.IsTrue(Texts(window).Contains("The grey settings belong to the first run and cannot be changed here."));
        Assert.IsTrue(Texts(window).Contains("Chosen when the project was made. It cannot be changed any more."));
        Assert.AreEqual(canChangeLibrary, SaysEnough(window));
    }, option);

    private static void OnBasicPage(MachineCategory category, TargetOmics omics, Action<Window, ProcessSettingViewModel> check, ProcessOption option = ProcessOption.All) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            // The window names its style files without an assembly.
            Application.ResourceAssembly = typeof(ProjectSettingDialog).Assembly;
            var file = Path.GetTempFileName();
            var broker = new MessageBroker();
            var dataset = new DatasetSettingModel(option != ProcessOption.All, new ProjectDataStorage(new ProjectParameter(DateTime.Now, Path.GetTempPath(), "sample.mdproject")), _ => { }, broker);
            var project = new ProjectSettingModel(_ => Task.CompletedTask, broker);
            project.ProjectParameterSettingModel.ProjectFolderPath = Path.GetTempPath();
            using var wizard = new ProcessSettingViewModel(project, dataset, BasicSettingTestProject.Create(category, omics, option));
            dataset.DatasetFileSettingModel.SetFiles([file]);
            var window = new ProjectSettingDialog { DataContext = wizard, };
            try {
                window.Show();
                wizard.SelectedSettingViewModel.Value = wizard.MethodSettingViewModel.Value!.SettingViewModels[0];
                Update(window);
                check(window, wizard);
            }
            finally {
                window.Close();
                File.Delete(file);
            }
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static void Show<TPage>(Window window, ProcessSettingViewModel wizard) where TPage : ISettingViewModel {
        List(window).SelectedItem = wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<TPage>().Single();
        Update(window);
    }

    private static ListBox List(Window window) => Visible<ListBox>(window).First(list => list.Items.Contains(((ProcessSettingViewModel)window.DataContext).SelectedSettingViewModel.Value));

    private static string[] Labels(Window window) => Visible<ListBoxItem>(List(window)).Select(item => (string)Visible<Label>(item).Single().Content).ToArray();

    private static LabeledContent[] Rows(Window window) => Visible<BasicSettingView>(window).SelectMany(Visible<LabeledContent>).ToArray();

    private static string[] Texts(Window window) => Visible<TextBlock>(window).Select(block => new TextRange(block.ContentStart, block.ContentEnd).Text).ToArray();

    private static bool SaysEnough(Window window) => Texts(window).Any(text => text.StartsWith("This is enough to run."));

    private static TextBox Box(Window window, string id) => Visible<TextBox>(window).Single(box => AutomationProperties.GetAutomationId(box) == id);

    private static Button Button(Window window, string name) => Visible<Button>(window).Single(button => Equals(button.Content, name));

    private static void Type(TextBox box, string text) {
        box.Text = text;
        box.GetBindingExpression(TextBox.TextProperty).UpdateSource();
        Update(Window.GetWindow(box));
    }

    private static void Press(Window window, string name) {
        ((IInvokeProvider)new ButtonAutomationPeer(Button(window, name)).GetPattern(PatternInterface.Invoke)).Invoke();
        Update(window);
    }

    private static void Choose(Window window, string name) {
        ((ISelectionItemProvider)new RadioButtonAutomationPeer(Visible<RadioButton>(window).Single(button => Equals(button.Content, name))).GetPattern(PatternInterface.SelectionItem)).Select();
        Update(window);
    }

    private static void Update(Window window) {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static IEnumerable<T> Visible<T>(DependencyObject root) where T : UIElement {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T { IsVisible: true } element) {
                yield return element;
            }
            foreach (var descendant in Visible<T>(child)) {
                yield return descendant;
            }
        }
    }
}
