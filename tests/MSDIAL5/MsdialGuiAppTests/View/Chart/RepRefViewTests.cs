using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.App.Msdial.ViewModel.Chart;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace CompMs.App.Msdial.View.Chart.Tests;

[TestClass]
public class RepRefViewTests
{
    [TestMethod]
    public void TheSampleSwitcherDrawsTheChosenSampleWithItsRepresentativeMark() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var files = new[] { "A", "B" }.Select((name, i) => new AnalysisFileBeanModel(new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = name })).ToArray();
            var choices = new Ms2FileChoices(files, new Reactive.Bindings.ReactivePropertySlim<AnalysisFileBeanModel?>());
            choices.Apply(new SpotMs2Acquisition(1, new[] { 1 }));
            var view = new RepRefView();
            var switcher = LogicalDescendants(view).OfType<ComboBox>().Single(box => BindingOperations.GetBinding(box, ItemsControl.ItemsSourceProperty)?.Path.Path == "Ms2SpectrumViewModel.FileChoices.View");
            switcher.ItemsSource = choices.View;
            switcher.SelectedItem = choices.Items[1];

            // The chosen sample is drawn in the closed switcher with the same template as in its list.
            view.Measure(new Size(400, 600));
            view.Arrange(new Rect(0, 0, 400, 600));
            view.UpdateLayout();

            Assert.AreSame(files[1], ((Ms2FileChoice)switcher.SelectedItem).File);
            CollectionAssert.Contains(Drawn(switcher), "B");
            CollectionAssert.Contains(Drawn(switcher), "Rep");
            // The representative badge of the MS2 spectrum list viewer: white on orange.
            var mark = VisualDescendants(switcher).OfType<TextBlock>().Single(text => text.Text == "Rep");
            Assert.AreEqual(Colors.White, ((SolidColorBrush)mark.Foreground).Color);
            Assert.AreEqual(Colors.DarkOrange, ((SolidColorBrush)((Border)VisualTreeHelper.GetParent(mark)).Background).Color);
        });
        TestApplication.WaitForBackgroundWork();
    }

    [TestMethod]
    public void RightClickingTheSwitcherOffersToMakeTheShownSampleTheRepresentativeWhereTheMethodOffersIt() {
        TestApplication.Ensure();
        var dispatcher = Application.Current.Dispatcher;
        var made = new List<string>();
        var (window, switcher, choices) = dispatcher.Invoke(() => {
            var files = new[] { "20261210_s12_POS_1", "20261210_s12_POS_2", "20261210_s12_POS_3" }.Select((name, i) => new AnalysisFileBeanModel(new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = name })).ToArray();
            var c = new Ms2FileChoices(files, new Reactive.Bindings.ReactivePropertySlim<AnalysisFileBeanModel?>(files[0]), file => { made.Add(file.AnalysisFileName); return System.Threading.Tasks.Task.CompletedTask; });
            c.Apply(new SpotMs2Acquisition(0, new[] { 0, 1 }));
            var (w, box) = Show(c);
            return (w, box, c);
        });
        try {
            TestApplication.WaitForBackgroundWork();
            // The representative POS_1 is shown: nothing to do.
            var shown = dispatcher.Invoke(() => Describe(OpenMenu(switcher)), System.Windows.Threading.DispatcherPriority.ContextIdle);
            Assert.AreEqual(("Set 20261210_s12_POS_1 as representative", false), shown);

            // POS_2, with MS2, is switched to.
            dispatcher.Invoke(() => { CloseMenu(switcher); switcher.SelectedItem = choices.Items[1]; });
            TestApplication.WaitForBackgroundWork();
            var menuItem = dispatcher.Invoke(() => OpenMenu(switcher));
            TestApplication.WaitForBackgroundWork();
            shown = dispatcher.Invoke(() => Describe(menuItem), System.Windows.Threading.DispatcherPriority.ContextIdle);
            Assert.AreEqual(("Set 20261210_s12_POS_2 as representative", true), shown, "the whole name, its underscores kept");
            dispatcher.Invoke(() => menuItem.Command.Execute(menuItem.CommandParameter));
            CollectionAssert.AreEqual(new[] { "20261210_s12_POS_2" }, made);
            dispatcher.Invoke(() => CloseMenu(switcher));
        }
        finally {
            dispatcher.Invoke(() => window.Close());
        }

        var notOffered = dispatcher.Invoke(() => {
            var files = new[] { "A" }.Select((name, i) => new AnalysisFileBeanModel(new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = name })).ToArray();
            var (w, box) = Show(new Ms2FileChoices(files, new Reactive.Bindings.ReactivePropertySlim<AnalysisFileBeanModel?>(files[0])));
            var menu = box.ContextMenu;
            w.Close();
            return menu;
        });
        Assert.IsNull(notOffered, "no menu where the method does not offer it, such as GC-MS");
    }

    // The text a menu item draws, and whether it can be chosen.
    private static (string, bool) Describe(MenuItem item) {
        item.UpdateLayout();
        var text = VisualDescendants(item).OfType<TextBlock>().First(t => t.Inlines.Count > 1);
        return (string.Concat(text.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text)), item.IsEnabled);
    }

    [TestMethod]
    public void TheSpectrumsRightClickMenuOffersToMakeTheShownSampleTheRepresentativeToo() {
        TestApplication.Ensure();
        var dispatcher = Application.Current.Dispatcher;
        var made = new List<string>();
        // Match App.xaml's theme brushes without starting the application's main window.
        var theme = new ResourceDictionary {
            ["MainThemeColor"] = Brushes.LightBlue,
            ["SubThemeColor"] = Brushes.DarkGreen,
            ["AccentColor"] = Brushes.DeepPink,
        };
        var windows = dispatcher.Invoke(() => {
            Application.Current.Resources.MergedDictionaries.Add(theme);
            var files = new[] { "A", "B", "C" }.Select((name, i) => new AnalysisFileBeanModel(new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = name })).ToArray();
            // C is shown, A is the representative.
            var offered = new Ms2FileChoices(files, new Reactive.Bindings.ReactivePropertySlim<AnalysisFileBeanModel?>(files[2]), file => { made.Add(file.AnalysisFileName); return System.Threading.Tasks.Task.CompletedTask; });
            offered.Apply(new SpotMs2Acquisition(0, new[] { 0, 2 }));
            var notOffered = new Ms2FileChoices(files, new Reactive.Bindings.ReactivePropertySlim<AnalysisFileBeanModel?>(files[0]));
            return new[] { offered, notOffered }.Select(c => {
                var w = new Window { Content = new AlignmentMs2SpectrumView { DataContext = new HostedMs2(c), }, Width = 400, Height = 400, Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false, };
                w.Show();
                return w;
            }).ToArray();
        });
        try {
            TestApplication.WaitForBackgroundWork();
            var items = dispatcher.Invoke(() => windows.Select(w => OpenSetRepresentative((AlignmentMs2SpectrumView)w.Content)).ToArray());
            TestApplication.WaitForBackgroundWork();
            var (shown, visible, notOfferedVisible) = dispatcher.Invoke(() => (Describe(items[0]), items[0].Visibility, items[1].Visibility), System.Windows.Threading.DispatcherPriority.ContextIdle);
            Assert.AreEqual(("Set C as representative", true), shown);
            Assert.AreEqual(Visibility.Visible, visible);
            dispatcher.Invoke(() => items[0].Command.Execute(items[0].CommandParameter));
            CollectionAssert.AreEqual(new[] { "C" }, made);
            Assert.AreEqual(Visibility.Collapsed, notOfferedVisible, "not where the method does not offer it, such as GC-MS");
        }
        finally {
            dispatcher.Invoke(() => {
                foreach (var w in windows) {
                    foreach (var m in LogicalDescendants((DependencyObject)w.Content).OfType<FrameworkElement>().Select(e => e.ContextMenu).Where(m => m is not null)) {
                        m.IsOpen = false;
                    }
                    w.Close();
                }
                Application.Current.Resources.MergedDictionaries.Remove(theme);
            });
        }

        // As a right-click opens it.
        static MenuItem OpenSetRepresentative(AlignmentMs2SpectrumView view) {
            var chart = LogicalDescendants(view).OfType<FrameworkElement>().First(element => element.ContextMenu is not null);
            var menu = chart.ContextMenu;
            menu.PlacementTarget = chart;
            menu.IsOpen = true;
            menu.UpdateLayout();
            return menu.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == "MenuItem_SetShownSampleAsRepresentative");
        }
    }

    private static (Window, ComboBox) Show(Ms2FileChoices choices) {
        var view = new RepRefView { DataContext = new Host(choices), };
        var window = new Window { Content = view, Width = 500, Height = 400, Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false, };
        window.Show();
        return (window, LogicalDescendants(view).OfType<ComboBox>().Single(b => BindingOperations.GetBinding(b, ItemsControl.ItemsSourceProperty)?.Path.Path == "Ms2SpectrumViewModel.FileChoices.View"));
    }

    // As a right-click opens it: the menu takes the switcher's data and is laid out.
    private static MenuItem OpenMenu(ComboBox switcher) {
        var menu = switcher.ContextMenu;
        Assert.IsNotNull(menu, "the switcher has a right-click menu");
        menu.PlacementTarget = switcher;
        menu.IsOpen = true;
        menu.UpdateLayout();
        return menu.Items.OfType<MenuItem>().Single();
    }

    private static void CloseMenu(ComboBox switcher) => switcher.ContextMenu.IsOpen = false;

    [DataTestMethod]
    [DataRow(true, DisplayName = "the representative has MS2")]
    [DataRow(false, DisplayName = "the representative has no MS2")]
    public void TheFirstSpotsRepresentativeIsShownInTheClosedSwitcher(bool representativeHasMs2) {
        TestApplication.Ensure();
        var dispatcher = Application.Current.Dispatcher;
        var (window, switcher, choices, selected) = dispatcher.Invoke(() => {
            var files = new[] { "A", "B", "C" }.Select((name, i) => new AnalysisFileBeanModel(new AnalysisFileBean { AnalysisFileId = i, AnalysisFileName = name })).ToArray();
            // As the MS2 model starts: no spot, the first sample drawn.
            var selectedFile = new Reactive.Bindings.ReactivePropertySlim<AnalysisFileBeanModel?>(files[0]);
            var c = new Ms2FileChoices(files, selectedFile);
            var view = new RepRefView { DataContext = new Host(c), };
            var w = new Window { Content = view, Width = 500, Height = 400, Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false, };
            w.Show();
            var box = LogicalDescendants(view).OfType<ComboBox>().Single(b => BindingOperations.GetBinding(b, ItemsControl.ItemsSourceProperty)?.Path.Path == "Ms2SpectrumViewModel.FileChoices.View");
            return (w, box, c, selectedFile);
        });
        try {
            TestApplication.WaitForBackgroundWork();
            // The first spot is chosen: its representative B is drawn at once, which samples have MS2 is told when its peaks load.
            dispatcher.Invoke(() => selected.Value = choices.Items[1].File);
            TestApplication.WaitForBackgroundWork();
            choices.Tell(new SpotMs2Acquisition(1, representativeHasMs2 ? new[] { 1, 2 } : new[] { 0, 2 }));
            TestApplication.WaitForBackgroundWork();

            var shown = dispatcher.Invoke(() => {
                window.UpdateLayout();
                return (Selected: (switcher.SelectedItem as Ms2FileChoice)?.File.AnalysisFileName,
                    Box: (switcher.SelectionBoxItem as Ms2FileChoice)?.File.AnalysisFileName,
                    Texts: string.Join(",", Drawn(switcher)));
            }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            Assert.AreEqual("B", shown.Selected, shown.ToString());
            Assert.AreEqual("B", shown.Box, shown.ToString());
            StringAssert.Contains(shown.Texts, "B", shown.ToString());
            // Only a representative with MS2 is marked: without MS2 it has no spectrum to stand for the spot.
            Assert.AreEqual(representativeHasMs2, shown.Texts.Split(',').Contains("Rep"), shown.ToString());
        }
        finally {
            dispatcher.Invoke(() => window.Close());
        }
    }

    private sealed class Host(Ms2FileChoices choices)
    {
        public HostedMs2 Ms2SpectrumViewModel { get; } = new HostedMs2(choices);
    }

    private sealed class HostedMs2(Ms2FileChoices choices)
    {
        public Ms2FileChoices FileChoices { get; } = choices;
    }

    [TestMethod]
    public void TheSwitcherShowsHowEachSampleWasAcquiredAndKeepsTheEndOfALongName() {
        TestApplication.Ensure();
        var dispatcher = Application.Current.Dispatcher;
        var (window, switcher) = dispatcher.Invoke(() => {
            var files = new[]
            {
                new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "20261222_SPA_x1000_Target_lowCE_NEG_1", AcquisitionType = CompMs.Common.Enum.AcquisitionType.DDA },
                new AnalysisFileBean { AnalysisFileId = 1, AnalysisFileName = "20261222_SPA_x1000_Target_lowCE_NEG_2", AcquisitionType = CompMs.Common.Enum.AcquisitionType.SWATH },
            }.Select(file => new AnalysisFileBeanModel(file)).ToArray();
            var c = new Ms2FileChoices(files, new Reactive.Bindings.ReactivePropertySlim<AnalysisFileBeanModel?>(files[1]));
            c.Apply(new SpotMs2Acquisition(1, new[] { 0, 1 }));
            var (w, box) = Show(c);
            // A wide panel: the switcher stays compact beside the buttons all the same.
            w.Width = 1200;
            return (w, box);
        });
        try {
            TestApplication.WaitForBackgroundWork();
            var drawn = dispatcher.Invoke(() => { window.UpdateLayout(); return Drawn(switcher); }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            CollectionAssert.Contains(drawn, "SWATH", string.Join(",", drawn));
            CollectionAssert.Contains(drawn, "Rep", string.Join(",", drawn));
            var name = drawn.Single(text => text.EndsWith("NEG_2"));
            StringAssert.StartsWith(name, LeadingTrimmedText.Ellipsis, "a name that does not fit gives up its start: " + name);
            var width = dispatcher.Invoke(() => switcher.ActualWidth);
            Assert.IsTrue(width <= 300, $"the switcher is {width} wide");
        }
        finally {
            dispatcher.Invoke(() => window.Close());
        }
    }

    [TestMethod]
    public void ALeadingTrimmedTextKeepsTheEndThatFits() {
        TestApplication.Ensure();
        Application.Current.Dispatcher.Invoke(() => {
            var text = new LeadingTrimmedText { Text = "20261222_SPA_x1000_Target_lowCE_NEG_2" };
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            text.Arrange(new Rect(text.DesiredSize));
            Assert.AreEqual("20261222_SPA_x1000_Target_lowCE_NEG_2", text.DisplayedText, "the whole name where it fits");
            var whole = text.DesiredSize.Width;

            text.Measure(new Size(whole / 2, 30));
            text.Arrange(new Rect(0, 0, whole / 2, 30));
            StringAssert.StartsWith(text.DisplayedText, LeadingTrimmedText.Ellipsis);
            StringAssert.EndsWith(text.DisplayedText, "_NEG_2");
            Assert.IsTrue(text.DesiredSize.Width <= whole / 2);

            text.Measure(new Size(0, 30));
            text.Arrange(new Rect(0, 0, 0, 30));
            Assert.AreEqual(LeadingTrimmedText.Ellipsis, text.DisplayedText, "no room: the ellipsis alone");
        });
    }

    // The texts drawn in the closed switcher, the name as it fits.
    private static List<string> Drawn(ComboBox switcher) {
        return VisualDescendants(switcher)
            .OfType<UIElement>()
            .Where(element => IsShownIn(element, switcher))
            .Select(element => element switch {
                LeadingTrimmedText name => name.DisplayedText,
                TextBlock text => text.Text,
                _ => null,
            })
            .Where(text => !string.IsNullOrEmpty(text))
            .Select(text => text!)
            .ToList();
    }

    private static bool IsShownIn(UIElement element, UIElement root) {
        for (DependencyObject? e = element; e is not null && !ReferenceEquals(e, root); e = VisualTreeHelper.GetParent(e)) {
            if (e is UIElement { Visibility: not Visibility.Visible }) {
                return false;
            }
        }
        return true;
    }

    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject parent) {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()) {
            yield return child;
            foreach (var descendant in LogicalDescendants(child)) {
                yield return descendant;
            }
        }
    }

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject parent) {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in VisualDescendants(child)) {
                yield return descendant;
            }
        }
    }
}
