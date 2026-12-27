using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.View.Help;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.App.Msdial.ViewModel.Setting.Tests;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using static CompMs.App.Msdial.View.Setting.Tests.SettingDialogDriver;

namespace CompMs.App.Msdial.View.Setting.Tests;

/// <summary>The page "Annotation" as a person sees and uses it: a few rows on top, and every setting below them.</summary>
[TestClass]
public class AnnotationSettingViewTests
{
    private const string ToCorrect = "Correct these pages before you press Run:";
    private const string CorrectBelow = "A value in here has to be corrected.";
    private const string Tolerances = "|Accurate mass tolerance (MS1):|Accurate mass tolerance (MS2):", RetentionTime = "|Use retention time for filtering:";

    private const string SetBelow = "Set them below, in \"All annotation settings\". Between two names of the same kind, the method higher in the list wins.";
    private const string ShownTwice = "The rows above are here once more. A change in one place changes both.";

    private static string _folder = string.Empty;

    [ClassInitialize]
    public static void CreateFolder(TestContext _) => _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;

    [ClassCleanup]
    public static void DeleteFolder() => Directory.Delete(_folder, recursive: true);

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(MachineCategory.LCMS, TargetOmics.Metabolomics, "Library:", Tolerances + RetentionTime)]
    [DataRow(MachineCategory.LCMS, TargetOmics.Lipidomics, "Lipid classes and solvent type:", Tolerances + RetentionTime)]
    [DataRow(MachineCategory.LCIMMS, TargetOmics.Metabolomics, "Library:", Tolerances + RetentionTime)]
    [DataRow(MachineCategory.LCIMMS, TargetOmics.Lipidomics, "Lipid classes and solvent type:", Tolerances + RetentionTime)]
    [DataRow(MachineCategory.IFMS, TargetOmics.Metabolomics, "Library:", Tolerances)]
    [DataRow(MachineCategory.IMMS, TargetOmics.Lipidomics, "Lipid classes and solvent type:", Tolerances)]
    [DataRow(MachineCategory.IDIMS, TargetOmics.Lipidomics, "Lipid classes and solvent type:", Tolerances)]
    [DataRow(MachineCategory.IIMMS, TargetOmics.Metabolomics, "Library:", Tolerances)]
    public void TheTolerancesComeWithTheLibrary(MachineCategory category, TargetOmics omics, string library, string search) => OnAnnotationPage(category, omics, (window, wizard) => {
        RemoveLibraries(window, wizard);
        AssertRows(window, library);
        var isLipidomics = omics == TargetOmics.Lipidomics;
        Assert.AreEqual($"You can run without a library, but then no {(isLipidomics ? "lipid" : "compound")} gets a name. All other settings come with Next.", RunHint(window));
        Assert.IsTrue(Button(window, "Run").IsEnabled, "A run without a library is a choice.");
        Assert.AreEqual(isLipidomics, AllSettings(window).IsExpanded, "The lipid library is added below, the other one in its row.");
        Expand(window, isExpanded: false);
        AddLibrary(window, wizard, CreateFile(omics == TargetOmics.Lipidomics ? "lipids.lbm2" : "library.msp"));
        AssertRows(window, library + search);
        Assert.IsTrue(SaysEnough(window) && Button(window, "Run").IsEnabled && Button(window, "Next").IsEnabled);
        Assert.IsFalse(AllSettings(window).IsExpanded);
        RemoveLibraries(window, wizard);
        AssertRows(window, library);
    });

    [TestMethod]
    [TestCategory("UI")]
    public void ATextLibraryHasNoMs2Tolerance() => OnAnnotationPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        AddLibrary(window, wizard, CreateFile("list.txt"));
        AssertRows(window, "Library:|Accurate mass tolerance (MS1):|Use retention time for filtering:");
    });

    [TestMethod]
    [TestCategory("UI")]
    public void GcmsAsksForTheIndexFileOnlyWithRi() => OnAnnotationPage(MachineCategory.GCMS, TargetOmics.Metabolomics, (window, wizard) => {
        AssertRows(window, "MSP file:|RI or RT:|Index file:|Retention index tolerance:|Use retention information for scoring:");
        Assert.IsTrue(Texts(window).Contains("Missing: press Set, or choose RT."));
        Assert.IsFalse(Texts(window).Contains(ToCorrect) || Texts(window).Contains(CorrectBelow), "It is corrected here.");
        Assert.IsFalse(RunHint(window).Length > 0 || Button(window, "Next").IsEnabled);
        Choose(window, "Retention time (RT)");
        AssertRows(window, "MSP file:|RI or RT:|Retention time tolerance:|Use retention information for scoring:");
        Assert.IsTrue(SaysNoLibrary(window) && Button(window, "Next").IsEnabled && Button(window, "Run").IsEnabled);

        var library = Box(window, "TextBox_MspFilePath");
        Assert.IsFalse(ToolTipService.GetIsEnabled(library), "An empty box has no tool tip.");
        Type(library, "my_library.msp");
        Assert.AreEqual(("my_library.msp", true), (library.ToolTip, ToolTipService.GetIsEnabled(library)));
        Type(library, CreateFile("ei_library.msp"));
        Assert.IsTrue(SaysEnough(window));

        Type(Box(window, "TextBox_AnnotationRtTolerance"), "0.7");
        Assert.AreEqual("0.7", Page<GcmsIdentificationSettingViewModel>(wizard).SearchParameter.RtTolerance.Value);
    });

    /// <summary>The rows on top are the boxes of the part below, shown a second time.</summary>
    [TestMethod]
    [TestCategory("UI")]
    public void AValueTypedOnTopIsTheOneOfThePartBelowAndBack() => OnAnnotationPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        AddLibrary(window, wizard, CreateFile("library.msp"));
        Expand(window);
        foreach (var (id, label) in new[] {
            ("TextBox_AnnotationMs1Tolerance", "Accurate mass tolerance (MS1):"), ("TextBox_AnnotationMs2Tolerance", "Accurate mass tolerance (MS2):"), ("TextBox_AnnotationRtTolerance", "Retention time tolerance:"),
        }) {
            var top = Box(window, id);
            var below = Visible<LabeledContent>(AllSettings(window)).Where(row => Equals(row.PrependLabel, label)).SelectMany(Visible<TextBox>).Single();
            Assert.AreEqual(top.Text, below.Text, label);
            top.Text = "0.1 Da";
            Update(window);
            Assert.IsTrue(Validation.GetHasError(top) && !Button(window, "Run").IsEnabled, $"{label} is checked while it is typed.");
            Type(top, "0.123");
            Assert.AreEqual("0.123", below.Text, label);
            Assert.IsTrue(SaysEnough(window));
            Type(below, "wide");
            Assert.AreEqual("wide", top.Text, label);
            Assert.IsTrue(Validation.GetHasError(top) && Validation.GetHasError(below), label);
            Assert.IsFalse(SaysEnough(window) || Button(window, "Run").IsEnabled || Button(window, "Next").IsEnabled, label);
            Expand(window, isExpanded: false);
            Assert.IsFalse(Texts(window).Contains(CorrectBelow), "The row on top marks it.");
            Expand(window);
            Type(Box(window, id), "0.2");
            Assert.IsTrue(SaysEnough(window) && Button(window, "Run").IsEnabled, label);
        }

        var parameter = Page<IdentifySettingViewModel>(wizard).AnnotatorViewModels.Single().ParameterViewModel;
        var filter = Visible<CheckBox>(window).Single(box => AutomationProperties.GetAutomationId(box) == "CheckBox_AnnotationRtFiltering");
        Assert.AreEqual((false, false), (filter.IsChecked, parameter.IsUseTimeForAnnotationFiltering.Value));
        filter.IsChecked = true;
        Assert.IsTrue(parameter.IsUseTimeForAnnotationFiltering.Value);
        parameter.IsUseTimeForAnnotationFiltering.Value = false;
        Update(window);
        Assert.AreEqual(false, filter.IsChecked);
    });

    [TestMethod]
    [TestCategory("UI")]
    public void WhatIsWrongOnlyBelowIsSaidOnTheFoldedPart() => OnAnnotationPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        AddLibrary(window, wizard, CreateFile("library.msp"));
        var parameter = Page<IdentifySettingViewModel>(wizard).AnnotatorViewModels.Single().ParameterViewModel;
        parameter.MassRangeBegin.Value = "low";
        Update(window);
        Assert.IsTrue(Texts(window).Contains(CorrectBelow));
        Assert.IsFalse(SaysEnough(window) || Button(window, "Run").IsEnabled || Texts(window).Contains(ToCorrect));
        Expand(window);
        Assert.IsFalse(Texts(window).Contains(CorrectBelow), "The box marks it.");
        Show<BasicSettingViewModel>(window, wizard);
        Assert.IsTrue(Texts(window).Contains(ToCorrect));
        Press(window, "Annotation");
        Assert.IsTrue(AllSettings(window).IsExpanded, "The page is as it was left.");
        parameter.MassRangeBegin.Value = "0";
        Expand(window, isExpanded: false);
        Assert.IsTrue(SaysEnough(window) && Button(window, "Run").IsEnabled && !Texts(window).Contains(CorrectBelow));
    });

    [TestMethod]
    [TestCategory("UI")]
    public void SeveralLibrariesAreNamedAndSetBelow() => OnAnnotationPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        AddLibrary(window, wizard, CreateFile("first.msp"));
        Assert.IsFalse(AllSettings(window).IsExpanded);
        AddLibrary(window, wizard, CreateFile("second.msp"));
        AssertRows(window, "Libraries:");
        Assert.AreEqual(1, Texts(window).Count(text => text == SetBelow));
        var page = Page<IdentifySettingViewModel>(wizard);
        string Text(string id) => Visible<TextBlock>(window).Single(text => AutomationProperties.GetAutomationId(text) == id).Text;
        Assert.AreEqual("first, second", Text("TextBlock_Library"));
        Assert.IsTrue(AllSettings(window).IsExpanded);
        Assert.IsTrue(SaysEnough(window));
        Assert.IsFalse(Texts(window).Contains(ShownTwice), "The rows on top are not in the part below.");

        page.DataBaseViewModel.Value = page.DataBaseViewModels.First();
        page.RemoveDataBaseCommand.Execute();
        Update(window);
        AssertRows(window, "Library:" + Tolerances + RetentionTime);
        Assert.IsTrue(Texts(window).Contains(ShownTwice) && !Texts(window).Contains(SetBelow));

        // The only library is searched in two ways.
        page.AddAnnotatorCommand.Execute();
        WaitFor(window, () => page.AnnotatorViewModels.Count == 2);
        AssertRows(window, "Library:|Annotation methods:");
        Assert.AreEqual(1, Texts(window).Count(text => text == SetBelow));
        var last = page.AnnotatorViewModels.Last();
        page.AnnotatorViewModel.Value = last;
        page.MoveUpAnnotatorCommand.Execute();
        last.AnnotatorID.Value = "own standards";
        Update(window);
        StringAssert.StartsWith(Text("TextBlock_AnnotationMethods"), "own standards, second");
    });

    /// <summary>The run leaves out a library without a method and says nothing about it, so the page has to.</summary>
    [TestMethod]
    [TestCategory("UI")]
    public void ALibraryWithoutAMethodIsNotEnough() => OnAnnotationPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        const string notSearched = "A library has no annotation method, so it is not searched. Select it below and add a method with the + on the right.";
        var page = Page<IdentifySettingViewModel>(wizard);
        AddLibrary(window, wizard, CreateFile("library.msp"));
        Assert.IsFalse(WaitFor(window, () => Texts(window).Contains(notSearched), 1000), "The method came with the library.");
        Assert.IsTrue(SaysEnough(window) && !AllSettings(window).IsExpanded);
        page.RemoveAnnotatorCommand.Execute();
        Assert.IsTrue(WaitFor(window, () => Texts(window).Contains(notSearched)));
        Assert.IsTrue(AllSettings(window).IsExpanded && RunHint(window).Length == 0);
        page.AddAnnotatorCommand.Execute();
        Assert.IsTrue(WaitFor(window, () => !Texts(window).Contains(notSearched)) && SaysEnough(window));
    });

    /// <summary>What the last run searched with can be read, and the page says how to search with something else where that is possible.</summary>
    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(TargetOmics.Metabolomics, ProcessOption.IdentificationPlusAlignment, "The library of the last run. To use another one, select it below, remove it with - and add the new one with +.")]
    [DataRow(TargetOmics.Lipidomics, ProcessOption.IdentificationPlusAlignment, "The library and the classes of the last run. To change them, select the library below, remove it with - and add it again with +.")]
    [DataRow(TargetOmics.Metabolomics, ProcessOption.Alignment, null)]
    [DataRow(TargetOmics.Lipidomics, ProcessOption.Alignment, null)]
    public void TheLibraryOfTheLastRunIsNamedWithTheWayToChangeIt(TargetOmics omics, ProcessOption option, string? hint) => OnAnnotationPageOf(() => ProjectWithResult(omics, "library"), (window, wizard) => {
        var page = Page<IdentifySettingViewModel>(wizard);
        Assert.IsInstanceOfType(page.DataBaseViewModels.Single(), typeof(LoadedDataBaseSettingViewModel));
        AssertRows(window, (omics == TargetOmics.Lipidomics ? "Lipid classes and solvent type:" : "Library:") + Tolerances + RetentionTime);
        Assert.AreEqual((hint is not null, hint is not null), (AllSettings(window).IsExpanded, SaysEnough(window)));
        Assert.IsFalse(Texts(window).Any(text => text.StartsWith("Change it below") || text == SetBelow || text.StartsWith("Your library") || text.StartsWith("Keep only")));
        if (hint is null) {
            Assert.IsFalse(Texts(window).Any(text => text.Contains("last run")), "Nothing can be changed.");
            Expand(window);
            Assert.IsFalse(Texts(window).Contains(ShownTwice), "Nor above or below.");
            return;
        }
        Assert.AreEqual(1, Texts(window).Count(text => text == hint));
        Assert.IsFalse(Texts(window).Contains(ShownTwice), "No method is selected, so its rows are only on top.");
        page.AnnotatorViewModel.Value = page.AnnotatorViewModels.Single();
        Update(window);
        Assert.IsTrue(Texts(window).Contains(ShownTwice));
        page.DataBaseViewModel.Value = page.DataBaseViewModels.Single();
        page.RemoveDataBaseCommand.Execute();
        Update(window);
        AddLibrary(window, wizard, CreateFile(omics == TargetOmics.Lipidomics ? "lipids.lbm2" : "library.msp"));
        Assert.IsFalse(Texts(window).Contains(hint));
    }, option);

    [TestMethod]
    [TestCategory("UI")]
    public void NothingIsToldToBeSetWhereSeveralLibrariesCannotBeChanged() => OnAnnotationPageOf(() => ProjectWithResult(TargetOmics.Metabolomics, "first", "second"), (window, _) => {
        AssertRows(window, "Libraries:");
        Assert.IsFalse(Texts(window).Contains(SetBelow));
    }, ProcessOption.Alignment);

    /// <summary>A window that is new for the kind of the measurement has the values that a user starts from.</summary>
    [TestMethod]
    [TestCategory("UI")]
    public void ANewGcmsProjectStartsWithTheseValuesOnTop() => OnAnnotationPageOf(() => new(SeparationType.Chromatography, TargetOmics.Metabolomics, Ionization.EI), (window, wizard) => {
        var search = Page<GcmsIdentificationSettingViewModel>(wizard).SearchParameter;
        CheckBox Scoring() => Visible<CheckBox>(window).Single(box => AutomationProperties.GetAutomationId(box) == "CheckBox_AnnotationRetentionScoring");
        AssertRows(window, "MSP file:|RI or RT:|Index file:|Retention index tolerance:|Use retention information for scoring:");
        Assert.AreEqual(("20", true, false), (Box(window, "TextBox_AnnotationRiTolerance").Text, Scoring().IsChecked, search.IsUseTimeForAnnotationFiltering.Value));
        Choose(window, "Retention time (RT)");
        Assert.AreEqual(("0.5", true), (Box(window, "TextBox_AnnotationRtTolerance").Text, Scoring().IsChecked));

        Scoring().IsChecked = false;
        Update(window);
        Assert.IsFalse(search.IsUseTimeForAnnotationScoring.Value);
        Expand(window);
        var below = Visible<LabeledContent>(AllSettings(window)).Where(row => Equals(row.PrependLabel, "Use retention information for scoring:")).SelectMany(Visible<CheckBox>).Single();
        Assert.AreEqual(false, below.IsChecked);
        below.IsChecked = true;
        Update(window);
        Assert.AreEqual(true, Scoring().IsChecked);
        Assert.IsTrue(Texts(window).Contains(ShownTwice));
    });

    [TestMethod]
    [TestCategory("UI")]
    public void NothingOfTheGcmsRowsIsCutOffWithLargeText() => OnAnnotationPageOf(() => new(SeparationType.Chromatography, TargetOmics.Metabolomics, Ionization.EI), (window, _) => {
        Expand(window);
        window.FontSize = 18;
        window.Width = 1000;
        Update(window);
        foreach (var row in Visible<LabeledContent>(window)) {
            foreach (var part in Visible<TextBlock>(row).Cast<FrameworkElement>().Concat(Visible<RadioButton>(row))) {
                for (var element = part; element != row; element = (FrameworkElement)VisualTreeHelper.GetParent(element)) {
                    var end = part.TransformToAncestor(element).Transform(new Point(part.ActualWidth, 0)).X;
                    Assert.IsTrue(LayoutInformation.GetLayoutClip(element) is not { } clip || end <= clip.Bounds.Right + 1, $"{row.PrependLabel} {(part as TextBlock)?.Text}");
                }
            }
        }
    });

    /// <summary>The window lets a person choose this pair, and there are no rows on top for it.</summary>
    [TestMethod]
    [TestCategory("UI")]
    public void AGcmsProjectWithoutBasicPagesHasEverySettingAsBefore() => OnAnnotationPageOf(() => new(SeparationType.Chromatography, TargetOmics.Proteomics, Ionization.EI), (window, wizard) => {
        Assert.IsNull(wizard.MethodSettingViewModel.Value!.BasicAnnotation);
        Assert.IsFalse(Visible<AnnotationSettingView>(window).Any());
        Assert.IsTrue(Visible<GcmsIdentificationSettingView>(window).Single().IsEnabled);
        Assert.IsTrue(Box(window, "TextBox_MspFilePath").IsEnabled);
        Assert.IsFalse(Button(window, "Run").IsEnabled, "The index file is missing.");
        Choose(window, "Retention time (RT)");
        Assert.IsTrue(Button(window, "Run").IsEnabled);
    });

    /// <summary>A library of lipids and another one: the classes are still chosen on top, and the other one is named.</summary>
    [TestMethod]
    [TestCategory("UI")]
    public void AnotherLibraryBesideTheLipidsIsNamed() => OnAnnotationPage(MachineCategory.LCMS, TargetOmics.Lipidomics, (window, wizard) => {
        RemoveLibraries(window, wizard);
        AddLibrary(window, wizard, CreateFile("lipids.lbm2"));
        AddLibrary(window, wizard, CreateFile("standards.txt"));
        AssertRows(window, "Lipid classes and solvent type:|Other libraries:");
        Assert.IsTrue(Texts(window).Contains("standards"));
        Assert.AreEqual(1, Texts(window).Count(text => text == SetBelow));
        Assert.IsTrue(Texts(window).Contains("Library file: lipids.lbm2. Another one can be chosen below."));
        Assert.IsTrue(AllSettings(window).IsExpanded);
    });

    /// <summary>The part below has lists and boxes with scroll viewers of their own.</summary>
    [TestMethod]
    [TestCategory("UI")]
    public void TheMouseWheelMovesThePageWhereverItIs() => OnAnnotationPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        window.Height = 400;
        AddLibrary(window, wizard, CreateFile("library.msp"));
        Expand(window);
        var view = Visible<IdentifySettingView>(window).Single();
        var page = Parents(view).OfType<ScrollViewer>().Single();
        Assert.IsTrue(page.ScrollableHeight > 100);
        CollectionAssert.AreEqual(Array.Empty<double>(), Visible<ScrollViewer>(view).Select(inner => inner.ScrollableHeight).Where(height => height > 0d).ToArray(), "Nothing scrolls inside the page.");
        Assert.IsFalse(Visible<ScrollViewer>(view).Any(inner => inner.ComputedVerticalScrollBarVisibility == Visibility.Visible), "Nor has it another scroll bar.");
        foreach (var element in Visible<ListBoxItem>(view).Concat<UIElement>(Visible<TextBox>(view)).Concat(Visible<GroupBox>(view))) {
            page.ScrollToTop();
            Update(window);
            Roll(element, down: true);
            Update(window);
            Assert.IsTrue(page.VerticalOffset > 0d, $"{element} keeps the mouse wheel.");
        }
        void Roll(UIElement element, bool down) {
            var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, down ? -Mouse.MouseWheelDeltaForOneLine : Mouse.MouseWheelDeltaForOneLine) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            element.RaiseEvent(preview);
            if (!preview.Handled) {
                element.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, preview.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
            }
        }
    });

    [TestMethod]
    [TestCategory("UI")]
    public void TheRowOfTheLibrarySaysWhatIsWrongWithTheFile() => OnAnnotationPage(MachineCategory.LCMS, TargetOmics.Metabolomics, (window, wizard) => {
        const string unknown = "MS-DIAL does not know this file type. Choose an MSP or text file, or set the database type below, in \"All annotation settings\".", missing = "This file was not found.";
        var identification = Page<IdentifySettingViewModel>(wizard);
        TextBlock Name() => Visible<TextBlock>(window).Single(text => AutomationProperties.GetAutomationId(text) == "TextBlock_Library");
        Assert.AreEqual(("None", null), (Name().Text, Name().ToolTip));

        // An existing file, whose ending is not one of a library.
        var file = CreateFile("library.unknown");
        identification.AddDataBase(file);
        Update(window);
        Assert.AreEqual(("library.unknown", file), (Name().Text, Name().ToolTip));
        Assert.IsTrue(Texts(window).Contains(unknown) && !Texts(window).Contains(missing));
        Assert.IsFalse(RunHint(window).Length > 0 || Texts(window).Contains(ToCorrect) || Texts(window).Contains(CorrectBelow));
        Assert.IsTrue(WaitFor(window, () => AllSettings(window).IsExpanded), "The database type is there.");
        var type = Visible<ComboBox>(window).Single(box => box.ItemsSource is IEnumerable<DataBaseSource>);
        type.SelectedItem = DataBaseSource.Msp;
        Update(window);
        Assert.IsTrue(SaysEnough(window) && !Texts(window).Contains(unknown));
        Expand(window, isExpanded: false);

        ((DataBaseSettingViewModel)identification.DataBaseViewModels.Single()).DataBasePath.Value = "missing.msp";
        Update(window);
        Assert.IsTrue(Texts(window).Contains(missing) && !Texts(window).Contains(unknown));
        Press(window, "Remove");
        Assert.AreEqual("None", Name().Text);
        Assert.IsTrue(SaysNoLibrary(window) && !Texts(window).Contains(missing));
    });

    [TestMethod]
    [TestCategory("UI")]
    public void AFastaLibraryIsNamedAsOneThatIsNotSearched() => OnAnnotationPage(MachineCategory.LCIMMS, TargetOmics.Metabolomics, (window, wizard) => {
        const string notSearched = "A FASTA library is searched only in LC-MS without ion mobility. Choose another library, or remove this one.";
        var identification = Page<IdentifySettingViewModel>(wizard);
        identification.AddDataBase(CreateFile("proteins.fasta"));
        Update(window);
        Assert.AreEqual(1, Texts(window).Count(text => text == notSearched));
        Assert.IsFalse(Texts(window).Any(text => text.StartsWith("MS-DIAL does not know this file type.") || text == "This file was not found." || text == ToCorrect));
        Assert.IsFalse(SaysEnough(window) || Button(window, "Run").IsEnabled);

        Expand(window);
        Assert.AreEqual(2, Texts(window).Count(text => text == notSearched), "The part below says it too.");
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
    });

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(ProcessOption.All)]
    [DataRow(ProcessOption.Identification | ProcessOption.Alignment)]
    public void TheLibraryFileOfGcmsThatIsNotThereIsMarkedInBothParts(ProcessOption option) => OnAnnotationPage(MachineCategory.GCMS, TargetOmics.Metabolomics, (window, wizard) => {
        const string missing = "This file was not found.", sentence = "Your library of EI spectra.";
        Page<GcmsIdentificationSettingViewModel>(wizard).UseRT.Value = true;
        Update(window);
        TextBox[] Libraries() => Visible<TextBox>(window).Where(box => AutomationProperties.GetAutomationId(box) == "TextBox_MspFilePath").ToArray();
        int CountMissing() => Visible<TextBlock>(AdornerLayer.GetAdornerLayer(Libraries()[0])).Count(text => text.Text == missing && text.Foreground == Brushes.Red);
        void AssertPage(bool isMissing) {
            foreach (var isExpanded in new[] { false, true }) {
                Expand(window, isExpanded);
                Assert.AreEqual(isExpanded ? 2 : 1, Libraries().Length);
                Assert.IsTrue(Libraries().All(box => Validation.GetHasError(box) == isMissing));
                Assert.AreEqual(isMissing ? Libraries().Length : 0, CountMissing(), $"Open: {isExpanded}");
                Assert.AreEqual((!isMissing, !isMissing, !isMissing, !isMissing), (Texts(window).Any(text => text.StartsWith(sentence)), RunHint(window).Length > 0, Button(window, "Next").IsEnabled, Button(window, "Run").IsEnabled));
                Assert.IsFalse(Texts(window).Contains(ToCorrect) || Texts(window).Contains(CorrectBelow), "It is corrected here.");
            }
        }

        AssertPage(isMissing: false);
        Type(Libraries()[0], "missing.msp");
        AssertPage(isMissing: true);
        CollectionAssert.AreEqual(new[] { ("missing.msp", (object)"missing.msp"), ("missing.msp", missing) }, Libraries().Select(box => (box.Text, box.ToolTip)).ToArray());

        Show<GcmsAlignmentParameterSettingViewModel>(window, wizard);
        Assert.IsTrue(Texts(window).Contains(ToCorrect) && Button(window, "Annotation").IsEnabled, "The other pages name the page.");
        Press(window, "Annotation");
        Type(Libraries()[1], string.Empty);
        AssertPage(isMissing: false);
        Type(Libraries()[0], CreateFile("library.msp"));
        AssertPage(isMissing: false);
    }, option);

    /// <summary>The alignment does not read the library, and the boxes cannot be changed.</summary>
    [TestMethod]
    [TestCategory("UI")]
    public void AnAlignmentOfGcmsRunsWithoutTheLibraryFile() => OnAnnotationPage(MachineCategory.GCMS, TargetOmics.Metabolomics, (window, wizard) => {
        var identification = Page<GcmsIdentificationSettingViewModel>(wizard);
        identification.UseRT.Value = true;
        identification.MspFilePath.Value = "missing.msp";
        Expand(window);
        var libraries = Visible<TextBox>(window).Where(box => AutomationProperties.GetAutomationId(box) == "TextBox_MspFilePath").ToArray();
        Assert.AreEqual(2, libraries.Length);
        foreach (var library in libraries) {
            Assert.AreEqual(("missing.msp", false, false), (library.Text, library.IsEnabled, Validation.GetHasError(library)), "Nothing is wrong with this run.");
        }
        Assert.IsTrue(Button(window, "Next").IsEnabled && Button(window, "Run").IsEnabled);
        Assert.IsFalse(Texts(window).Contains(ToCorrect) || SaysEnough(window));
    }, ProcessOption.Alignment);

    [TestMethod]
    [TestCategory("UI")]
    [DynamicData(nameof(ReanalysisOfEachKind))]
    public void WhatAReanalysisDoesNotRepeatCanBeReadButNotChanged(MachineCategory category, TargetOmics omics, ProcessOption option) => OnAnnotationPage(category, omics, (window, wizard) => {
        var canChange = option != ProcessOption.Alignment;
        Expand(window);
        Assert.IsTrue(AllSettings(window).IsEnabled, "The part below can always be opened.");
        var boxes = Visible<ButtonBase>(window).Where(button => IsOnPage(button) && button.IsHitTestVisible && button is not SettingHelpMark).ToArray();
        Assert.AreNotEqual(0, boxes.Length);
        Assert.AreEqual(canChange, boxes.Any(button => button.IsEnabled), string.Join(", ", boxes.Where(button => button.IsEnabled).Select(button => button.ToString())));
        Assert.AreEqual(!canChange, Texts(window).Contains("The grey settings belong to the first run and cannot be changed here."));
        Assert.IsTrue(Visible<SettingHelpMark>(window).All(mark => mark.IsEnabled || !canChange), "The help stays.");
        Assert.AreNotEqual(0, Visible<SettingHelpMark>(window).Count());
        if (!canChange) {
            Assert.IsFalse(SaysEnough(window));
        }
        Expand(window, isExpanded: false);
        Assert.IsFalse(AllSettings(window).IsExpanded);

        bool IsOnPage(DependencyObject element) => Parents(element).Any(parent => parent is IdentifySettingView or GcmsIdentificationSettingView || parent is FrameworkElement { Name: "Rows" });
    }, option);

    public static IEnumerable<object[]> ReanalysisOfEachKind =>
        new[]
        {
            (MachineCategory.LCMS, TargetOmics.Metabolomics), (MachineCategory.LCMS, TargetOmics.Lipidomics), (MachineCategory.LCIMMS, TargetOmics.Metabolomics), (MachineCategory.IFMS, TargetOmics.Metabolomics),
            (MachineCategory.IMMS, TargetOmics.Lipidomics), (MachineCategory.IDIMS, TargetOmics.Lipidomics), (MachineCategory.IIMMS, TargetOmics.Metabolomics), (MachineCategory.GCMS, TargetOmics.Metabolomics),
        }.SelectMany(_ => new[] { ProcessOption.All, ProcessOption.IdentificationPlusAlignment, ProcessOption.Alignment }, (kind, option) => new object[] { kind.Item1, kind.Item2, option });

    /// <summary>A proteomics project has no basic settings: its page is the one it had before, under the new name.</summary>
    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(ProcessOption.All)]
    [DataRow(ProcessOption.Alignment)]
    public void AProteomicsProjectHasThePageWithEverySettingOnly(ProcessOption option) => OnAnnotationPage(MachineCategory.LCMS, TargetOmics.Proteomics, (window, _) => {
        Assert.IsFalse(Visible<AnnotationSettingView>(window).Any());
        var view = Visible<IdentifySettingView>(window).Single();
        Assert.AreEqual(option == ProcessOption.All, view.IsEnabled);
        Assert.AreEqual(1, Parents(view).OfType<ScrollViewer>().Count());
        Assert.IsTrue(Texts(window).Any(text => text.StartsWith("Libraries (databases)")));
    }, option);

    private static string CreateFile(string name) {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    /// <summary>A project whose first run read these libraries. Each has one compound.</summary>
    private static SettingWindowTestProject ProjectWithResult(TargetOmics omics, params string[] libraries) {
        var project = new SettingWindowTestProject(SeparationType.Chromatography, omics);
        var identification = (IdentifySettingModel)project.Method.Model.IdentifySettingModel!;
        foreach (var library in identification.DataBaseModels.ToArray()) {
            identification.RemoveDataBase(library);
        }
        foreach (var name in libraries) {
            var library = identification.AddDataBase();
            library.DataBasePath = project.CreateFile($"{name}.msp", "NAME: A\r\nPRECURSORMZ: 100.0\r\nPRECURSORTYPE: [M+H]+\r\nIONMODE: Positive\r\nNum Peaks: 1\r\n50.0\t100\r\n\r\n");
            (library.DBSource, library.DataBaseID) = (DataBaseSource.Msp, name);
            identification.AddAnnotator(library);
        }
        project.StoreLibraries();
        return project;
    }

    private static T Page<T>(ProcessSettingViewModel wizard) => wizard.MethodSettingViewModel.Value!.SettingViewModels.OfType<T>().Single();

    private static void RemoveLibraries(Window window, ProcessSettingViewModel wizard) {
        var page = Page<IdentifySettingViewModel>(wizard);
        foreach (var library in page.DataBaseViewModels.ToArray()) {
            page.DataBaseViewModel.Value = library;
            page.RemoveDataBaseCommand.Execute();
        }
        // The page follows the change in a later step of the dispatcher.
        Update(window);
        Assert.AreEqual(0, page.DataBaseViewModels.Count);
    }

    private static void AssertRows(Window window, string rows) {
        Assert.AreEqual(rows, string.Join("|", Rows(window).Select(row => row.PrependLabel)));
        foreach (var row in Rows(window)) {
            Assert.IsNotNull(SettingHelp.GetSlug(row), $"{row.PrependLabel} has no help mark.");
        }
    }

    private static IEnumerable<DependencyObject> Parents(DependencyObject element) {
        for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent)) {
            yield return parent;
        }
    }
}
