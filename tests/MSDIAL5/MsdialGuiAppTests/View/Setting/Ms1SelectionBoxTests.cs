using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Setting;
using CompMs.App.Msdial.ViewModel.Setting.Tests;
using CompMs.Common.Enum;
using CompMs.Graphics.UI;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialImmsCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Setting.Tests;

/// <summary>
/// The boxes of "MS1 selection method" on the page "Data collection": the time range of the MS1 scans, and how wide the
/// m/z and the drift time are that go into one value of the averaged spectrum. Direct infusion and ion mobility have them.
/// </summary>
[TestClass]
public class Ms1SelectionBoxTests
{
    private const SeparationType DirectInfusion = SeparationType.Infusion;
    private const SeparationType InfusionIonMobility = SeparationType.Infusion | SeparationType.IonMobility;
    private const SeparationType ImagingIonMobility = SeparationType.Imaging | SeparationType.IonMobility;
    private const string TimeRange = "MS1 scan time range";
    private const string DriftWidth = "Width of drift time to average";

    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(DirectInfusion)]
    [DataRow(InfusionIonMobility)]
    [DataRow(ImagingIonMobility)]
    [DataRow(SeparationType.Imaging)]
    [DataRow(SeparationType.Chromatography)]
    [DataRow(SeparationType.Chromatography | SeparationType.IonMobility)]
    public void LettersInAnyBoxOfThePageHoldRun(SeparationType separation) => OnPage(separation, (window, project) => {
        ChooseAverage(window);
        foreach (var box in Visible<TextBox>(window).Where(box => box.IsEnabled && !box.IsReadOnly).ToArray()) {
            var stored = box.Text;
            foreach (var wrong in new[] { "letters", string.Empty }) {
                Type(box, wrong);
                Assert.IsTrue(Validation.GetHasError(box), $"{Name(box)}, \"{wrong}\": the box is marked.");
                Assert.IsFalse(project.Window.RunCommand.CanExecute(), $"{Name(box)}, \"{wrong}\": Run");
                Assert.IsFalse(project.Window.ContinueCommand.CanExecute(), $"{Name(box)}, \"{wrong}\": Next");
            }
            Type(box, stored);
            Assert.IsFalse(Validation.GetHasError(box), Name(box));
            Assert.IsTrue(project.Window.RunCommand.CanExecute(), $"{Name(box)}: Run, corrected");
        }
    });

    /// <summary>A width of 0 puts every ion, or every drift time, into one value. The other numbers are used as they are.</summary>
    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(DirectInfusion)]
    [DataRow(InfusionIonMobility)]
    public void OnlyWhatCannotBeUsedIsRefused(SeparationType separation) => OnPage(separation, (window, project) => {
        ChooseAverage(window);
        foreach (var row in Rows(window).Where(row => row.PrependLabel is TimeRange or DriftWidth || IsMassWidth(row))) {
            foreach (var box in Visible<TextBox>(row)) {
                foreach (var text in new[] { "0.02", ".5", "1E-05", "-1", "12.5", " 3 " }) {
                    Check(text, true);
                }
                foreach (var text in new[] { "1.2.3", "1,5", "NaN", "Infinity", "0.01 Da" }) {
                    Check(text, false);
                }
                Check("0", Equals(row.PrependLabel, TimeRange));
                Assert.AreEqual(row.PrependLabel switch { TimeRange => null, DriftWidth => "With a width of 0 all drift times become one.", _ => "With a width of 0 all ions become one." }, box.ToolTip);
                Check("3", true);

                void Check(string text, bool isTaken) {
                    Type(box, text);
                    Assert.AreEqual((isTaken, isTaken), (!Validation.GetHasError(box), project.Window.RunCommand.CanExecute()), $"{row.PrependLabel}, \"{text}\"");
                }
            }
        }
        Assert.IsTrue(project.Method.Model.DataCollectionSettingModel!.TryCommit());
        CollectionAssert.AreEqual(separation == DirectInfusion ? new[] { 3d, 3d, 3d } : [3d, 3d, 3d, 3d], Stored(project.Dataset.Storage.Parameter));
    });

    /// <summary>A grey box cannot be corrected, and its value is not used.</summary>
    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(DirectInfusion, "TIC(total ion current)|BPI(base peak intensity)", "Average MS1 spectra by m/z|Sum MS1 spectra by m/z")]
    [DataRow(InfusionIonMobility, "TIC(total ion current)", "Average(average all ms1 spectrums)")]
    public void AWidthCountsWhereTheChosenMethodUsesIt(SeparationType separation, string oneScan, string allScans) => OnPage(separation, (window, project) => {
        foreach (var row in Rows(window).Where(row => Equals(row.PrependLabel, DriftWidth) || IsMassWidth(row)).ToArray()) {
            Choose(window, allScans.Split('|')[0]);
            var box = Visible<TextBox>(row).Single();
            var stored = box.Text;
            Type(box, "wide");
            foreach (var (method, isUsed) in oneScan.Split('|').Select(method => (method, false)).Concat(allScans.Split('|').Select(method => (method, true)))) {
                Choose(window, method);
                Assert.AreEqual("wide", box.Text);
                Assert.AreEqual((isUsed, !isUsed), (box.IsEnabled, project.Window.RunCommand.CanExecute()), $"{row.PrependLabel}, {method}");
            }
            Type(box, stored);
            Assert.IsTrue(project.Window.RunCommand.CanExecute());
        }
    });

    /// <summary>A box shows 15 digits. A stored number with more, or one that is written as no box shows it, stays as it is.</summary>
    [DataTestMethod]
    [TestCategory("UI")]
    [DataRow(DirectInfusion)]
    [DataRow(InfusionIonMobility)]
    public void AStoredValueStaysAsItIs(SeparationType separation) {
        double[] values = [double.MinValue, double.MaxValue, 0.1 + 0.2, 1d / 3000], other = [1d / 3, 7d, 0.012345678901234567, 0.002];
        OnPage(separation, (window, project) => {
            var model = project.Method.Model.DataCollectionSettingModel!;
            Assert.IsTrue(project.Window.RunCommand.CanExecute());
            CollectionAssert.AreEqual(Texts(values), Boxes(window).Select(box => box.Text).ToArray());
            foreach (var box in Boxes(window)) {
                var shown = box.Text;
                Type(box, "letters");
                Type(box, shown);
                Assert.IsFalse(Validation.GetHasError(box), $"{Name(box)}, {shown}");
            }
            Assert.IsTrue(model.TryCommit());
            CollectionAssert.AreEqual(Used(values), Stored(project.Dataset.Storage.Parameter));

            // Other numbers in a parameter file take the place of what is in the boxes, also of a text that is no number.
            Type(Boxes(window)[1], "late");
            Assert.IsFalse(project.Window.RunCommand.CanExecute());
            model.LoadParameter(CreateParameter(separation, other));
            Update(window);
            CollectionAssert.AreEqual(Texts(other), Boxes(window).Select(box => box.Text).ToArray());
            Assert.IsTrue(project.Window.RunCommand.CanExecute());
            Assert.IsTrue(model.TryCommit());
            CollectionAssert.AreEqual(Used(other), Stored(project.Dataset.Storage.Parameter));
        }, CreateParameter(separation, values));

        double[] Used(double[] all) => separation == DirectInfusion ? [.. all.Take(3)] : all;
        string[] Texts(double[] all) => Used(all).Select(value => value.ToString(CultureInfo.InvariantCulture)).ToArray();
    }

    /// <summary>An earlier version stored a width of 0. The page has to be corrected only where the scans are read again.</summary>
    [DataTestMethod]
    [DataRow(DirectInfusion, ProcessOption.All)]
    [DataRow(DirectInfusion, ProcessOption.IdentificationPlusAlignment)]
    [DataRow(DirectInfusion, ProcessOption.Alignment)]
    [DataRow(InfusionIonMobility, ProcessOption.All)]
    [DataRow(InfusionIonMobility, ProcessOption.IdentificationPlusAlignment)]
    [DataRow(InfusionIonMobility, ProcessOption.Alignment)]
    [DataRow(ImagingIonMobility, ProcessOption.Alignment)]
    public void AStoredWidthOfZeroHoldsOnlyTheRunThatUsesIt(SeparationType separation, ProcessOption option) {
        using var project = new SettingWindowTestProject(separation, TargetOmics.Metabolomics);
        Store(project.Dataset.Storage.Parameter, CreateParameter(separation, [0d, 100d, 0d, 0.002]));
        using var window = project.OpenAgain(option);
        Assert.AreEqual(option != ProcessOption.All, window.RunCommand.CanExecute());
    }

    private static ParameterBase CreateParameter(SeparationType separation, double[] values) => separation == DirectInfusion
        ? new MsdialDimsParameter { ProviderFactoryParameter = new DimsAverageDataProviderFactoryParameter(values[0], values[1], values[2]) }
        : new MsdialImmsParameter { ProviderFactoryParameter = new ImmsAverageDataProviderFactoryParameter(values[2], values[3], values[0], values[1]) };

    private static void Store(ParameterBase parameter, ParameterBase source) {
        if (parameter is MsdialDimsParameter dims) {
            dims.ProviderFactoryParameter = ((MsdialDimsParameter)source).ProviderFactoryParameter;
        }
        else {
            ((MsdialImmsParameter)parameter).ProviderFactoryParameter = ((MsdialImmsParameter)source).ProviderFactoryParameter;
        }
    }

    /// <summary>The stored numbers, in the order of the page.</summary>
    private static double[] Stored(ParameterBase parameter) => parameter switch
    {
        MsdialDimsParameter { ProviderFactoryParameter: DimsAverageDataProviderFactoryParameter average } => [average.TimeBegin, average.TimeEnd, average.MassTolerance],
        MsdialImmsParameter { ProviderFactoryParameter: ImmsAverageDataProviderFactoryParameter average } => [average.TimeBegin, average.TimeEnd, average.MassTolerance, average.DriftTolerance],
        _ => throw new ArgumentException(parameter.GetType().Name),
    };

    private static void OnPage(SeparationType separation, Action<Window, SettingWindowTestProject> check, ParameterBase? stored = null) {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            using var project = new SettingWindowTestProject(separation, TargetOmics.Metabolomics);
            var page = project.Method.SettingViewModels.OfType<DataCollectionSettingViewModel>().Single();
            if (stored is not null) {
                page.Model.LoadParameter(stored);
            }
            project.Window.SelectedSettingViewModel.Value = page;
            var window = new Window
            {
                Content = new DataCollectionSettingView { DataContext = page },
                Width = 1000, Height = 1200, Left = -3000, Top = -3000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
            };
            try {
                window.Show();
                Update(window);
                Visible<Expander>(window).Single().IsExpanded = true;
                Update(window);
                check(window, project);
            }
            finally {
                window.Close();
            }
        });
        TestApplication.WaitForBackgroundWork();
    }

    private static bool IsMassWidth(LabeledContent row) => row.PrependLabel is "Width of mz to average" or "Width of m/z to average";

    private static LabeledContent[] Rows(Window window) => Visible<LabeledContent>(window).ToArray();

    /// <summary>The boxes of "MS1 selection method", in the order of the page.</summary>
    private static TextBox[] Boxes(Window window) => Rows(window)
        .Where(row => row.PrependLabel is TimeRange or DriftWidth || IsMassWidth(row)).SelectMany(Visible<TextBox>).ToArray();

    private static string Name(TextBox box) {
        DependencyObject parent = box;
        while (parent is not LabeledContent) {
            parent = VisualTreeHelper.GetParent(parent);
        }
        return $"{((LabeledContent)parent).PrependLabel}";
    }

    private static void ChooseAverage(Window window) {
        if (Visible<RadioButton>(window).FirstOrDefault(button => ((string)button.Content).StartsWith("Average")) is { } average) {
            average.IsChecked = true;
            Update(window);
        }
    }

    private static void Choose(Window window, string method) {
        Visible<RadioButton>(window).Single(button => Equals(button.Content, method)).IsChecked = true;
        Update(window);
    }

    private static void Type(TextBox box, string text) {
        box.Text = text;
        box.GetBindingExpression(TextBox.TextProperty).UpdateSource();
        Update(Window.GetWindow(box));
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
