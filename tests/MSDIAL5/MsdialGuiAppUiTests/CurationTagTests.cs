using CompMs.App.Msdial.UiTests.Infrastructure;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace CompMs.App.Msdial.UiTests;

[TestClass, TestCategory("UI"), DoNotParallelize]
public sealed class CurationTagTests {
    private const string Title = "CompMs.App.Msdial.ViewModel.Lcms.Lcms";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(25);
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TagFilterGroupsActionsOnBothTables(bool alignment) {
        var exe = RunParameters.RequireMsdialExe(TestContext);
        var project = new CurationProject(TestContext);
        using var session = MsdialSession.Launch(TestContext, exe);
        Workflow.OpenProject(session, project.ProjectFile);
        string mode = alignment ? "alignment" : "analysis";
        var table = OpenTable(session, alignment);
        var grid = Required(table, "PeakSpotView");
        var section = Required(table, "BasicTagFilter");
        Assert.AreEqual("Tag filter", section.Name);

        var header = Required(section, "HeaderSite");
        Assert.AreEqual(ExpandCollapseState.Expanded, section.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value);
        Click(Required(section, "IncludeTag-6"));
        AssertRows(session, table, grid, 1);
        AssertToolsVisible();
        Click(header);
        session.WaitFor("collapsing Tag filter",
            () => section.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value == ExpandCollapseState.Collapsed ? section : null,
            Timeout, title => title == table.Title);
        foreach (var id in new[] { "Button_ProjectCurationTags", "PeakSpotTagLayout", "ClearTagFilters" }) {
            Assert.IsTrue(Find(table, id) is not { } button || button.Properties.IsOffscreen.ValueOrDefault, id);
        }
        foreach (var name in new[] { "Mark all as confirmed", "Mark all as unconfirmed" }) {
            Assert.IsTrue(table.FindFirstDescendant(c => c.ByName(name)) is not { } button || button.Properties.IsOffscreen.ValueOrDefault, name);
        }
        Assert.IsFalse(table.FindFirstDescendant(c => c.ByName("Reset filter"))!.Properties.IsOffscreen.ValueOrDefault);
        AssertRows(session, table, grid, 1);
        Click(header);
        AssertToolsVisible();
        Assert.AreEqual(ToggleState.On, State(Required(section, "IncludeTag-6")));
        var projectTags = Required(section, "Button_ProjectCurationTags");
        Click(projectTags);
        FindPopup(session, table, "List_ProjectCurationTags");
        Click(projectTags);
        Assert.AreEqual(ToggleState.Off, State(projectTags));
        if (table.Patterns.Transform.IsSupported && table.Patterns.Transform.Pattern.CanResize.Value) {
            table.Patterns.Transform.Pattern.Resize(560, 650);
            Wait.UntilInputIsProcessed();
            AssertToolsVisible();
        }
        Click(Required(section, "ClearTagFilters"));
        AssertRows(session, table, grid, 7);
        table.Close();
        session.Settle($"closing the {mode} table");

        void AssertToolsVisible() {
            foreach (var id in new[] { "Button_ProjectCurationTags", "PeakSpotTagLayout", "ClearTagFilters" }) {
                Assert.IsFalse(Required(section, id).Properties.IsOffscreen.ValueOrDefault, id);
            }
            foreach (var name in new[] { "Mark all as confirmed", "Mark all as unconfirmed" }) {
                var action = section.FindFirstDescendant(c => c.ByName(name)) ?? throw new InvalidOperationException(name);
                Assert.IsFalse(action.Properties.IsOffscreen.ValueOrDefault, name);
            }
        }
        session.Close();
        project.Delete();
    }

    [TestMethod]
    public void SettingsPopupTogglesWithMouse() {
        var exe = RunParameters.RequireMsdialExe(TestContext);
        var project = new CurationProject(TestContext);
        using var session = MsdialSession.Launch(TestContext, exe);
        Workflow.OpenProject(session, project.ProjectFile);
        var table = OpenTable(session, alignment: false);
        Check("Button_ProjectCurationTags", "List_ProjectCurationTags");
        Check("PeakSpotTagLayout", "PeakSpotTagOrder");
        table.Close();
        session.Close();
        project.Delete();

        void Check(string buttonId, string contentId) {
            var button = Required(table, buttonId);
            Click(button);
            FindPopup(session, table, contentId);
            Click(button);
            Assert.AreEqual(ToggleState.Off, State(button), buttonId + " must remain closed after its second click.");
            Click(button);
            FindPopup(session, table, contentId);
            Click(Required(table, "IncludeTag-6"));
            Assert.AreEqual(ToggleState.Off, State(button), buttonId + " must close on an outside click.");
            button.Focus();
            Keyboard.Type(VirtualKeyShort.SPACE);
            FindPopup(session, table, contentId);
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            Wait.UntilInputIsProcessed();
            Assert.AreEqual(ToggleState.Off, State(button), buttonId + " must also work from the keyboard.");
        }
    }

    [TestMethod]
    public void TagMouseClickKeepsSelectedPeak() {
        var exe = RunParameters.RequireMsdialExe(TestContext);
        var project = new CurationProject(TestContext);
        using var session = MsdialSession.Launch(TestContext, exe);
        Workflow.OpenProject(session, project.ProjectFile);
        foreach (var alignment in new[] { false, true }) {
            var table = OpenTable(session, alignment);
            var grid = session.ById(table, "PeakSpotView", table.Title);
            var rows = session.WaitFor("showing the peaks", () => grid.FindAllDescendants(cf => cf.ByControlType(ControlType.DataItem))
                .Where(row => Find(row, "PeakSpotTag1") is not null)
                .OrderBy(row => row.BoundingRectangle.Top).ToArray() is { Length: 7 } items ? items : null, Timeout, title => title == table.Title);
            var selected = rows[3];
            selected.Patterns.SelectionItem.Pattern.Select();
            Assert.IsTrue(selected.Patterns.SelectionItem.Pattern.IsSelected.Value);
            var other = Required(rows[0], "PeakSpotTag1");
            var before = State(other);
            Click(other);
            Assert.AreNotEqual(before, State(other), "The clicked row's tag must toggle.");
            Assert.IsTrue(selected.Patterns.SelectionItem.Pattern.IsSelected.Value, "Clicking another row's tag moved the peak selection.");
            var more = Required(rows[2], "PeakSpotTagPopup");
            Click(more);
            var tag = FindPopup(session, table, "PopupPeakSpotTag5");
            var checkboxBefore = State(tag);
            Click(tag);
            session.WaitFor("clicking the row popup checkbox", () =>
                State(tag) != checkboxBefore ? tag : null, TimeSpan.FromSeconds(5), title => title == table.Title);
            Assert.IsTrue(selected.Patterns.SelectionItem.Pattern.IsSelected.Value, "Editing another row's tag popup moved the peak selection.");
            Click(more);
            Assert.AreEqual(ToggleState.Off, State(more), "The popup should close when its row button is clicked again.");
            table.Close();
        }
        session.Close();
        project.Delete();
    }

    [TestMethod]
    public void ManualTagChangesActiveFilter() {
        var exe = RunParameters.RequireMsdialExe(TestContext);
        var project = new CurationProject(TestContext);
        using var session = MsdialSession.Launch(TestContext, exe);
        Workflow.OpenProject(session, project.ProjectFile);
        var table = OpenTable(session, alignment: false);
        var grid = Required(table, "PeakSpotView");
        var includeConfirmed = Required(table, "IncludeTag-1");
        Click(includeConfirmed);
        AssertRows(session, table, grid, 2);
        var target = grid.FindAllDescendants(cf => cf.ByAutomationId("PeakSpotTag1"))
            .OrderBy(item => item.BoundingRectangle.Top).First();
        Assert.AreEqual(ToggleState.On, State(target));
        Click(target);
        session.Settle("waiting after removing Confirmed", title => title == table.Title);
        AssertRows(session, table, grid, 1);
        Click(includeConfirmed);
        AssertRows(session, table, grid, 7);
        Click(includeConfirmed);
        AssertRows(session, table, grid, 1);
        table.Close();
        session.Close();
        project.Delete();
    }

    private static void AssertRows(MsdialSession session, Window table, AutomationElement grid, int count) =>
        session.WaitFor($"showing {count} grid rows", () => grid.Patterns.Grid.Pattern.RowCount.Value == count ? grid : null,
            Timeout, title => title == table.Title);

    private static AutomationElement FindPopup(MsdialSession session, Window table, string id) =>
        session.WaitFor($"finding popup element {id}", () => {
            var windows = session.Automation.GetDesktop().FindAllChildren(cf => cf.ByProcessId(table.Properties.ProcessId.Value));
            return windows.Select(window => Find(window, id)).FirstOrDefault(item => item is not null);
        }, Timeout, title => title == table.Title);

    private static Window OpenTable(MsdialSession session, bool alignment) {
        if (alignment) {
            var alignments = session.ById(session.MainWindow, "ListBox_AlignedFiles").AsListBox();
            session.MainWindow.BringToFront();
            var item = alignments.Items[0];
            item.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
            var alignmentLabel = item.FindFirstDescendant(c => c.ByControlType(ControlType.Text)) ?? item;
            alignmentLabel.DoubleClick();
            session.Settle("loading the alignment", title => title.StartsWith("Progress", StringComparison.Ordinal));
            Workflow.SelectRibbonTab(session, "Data visualization");
            session.WaitFor("confirming the alignment context",
                () => session.MainWindow.FindFirstDescendant(c => c.ByName("Normalization").And(c.ByControlType(ControlType.Button)))
                    is { IsEnabled: true } button ? button : null,
                TimeSpan.FromSeconds(12), title => title.StartsWith("Progress", StringComparison.Ordinal));
        }
        else {
            var file = session.ById(session.MainWindow, "ListBox_FileName").AsListBox().Items[0];
            session.MainWindow.BringToFront();
            file.DoubleClick();
            session.Settle("opening analysis", title => title.StartsWith("Progress", StringComparison.Ordinal));
        }
        var opener = session.WaitFor("finding the visible ion table command", () => session.MainWindow
            .FindAllDescendants(cf => cf.ByAutomationId("Button_TableViewer"))
            .FirstOrDefault(control => control.IsEnabled && !control.Properties.IsOffscreen.ValueOrDefault), Timeout);
        opener.AsButton().Invoke();
        var table = session.WaitForWindow(Title, Timeout);
        table.BringToFront();

        if (alignment) {
            StringAssert.Contains(table.Title, "Alignment");
        }
        return table;
    }

    private static AutomationElement? Find(AutomationElement root, string id) => root.FindFirstDescendant(cf => cf.ByAutomationId(id));
    private static AutomationElement Required(AutomationElement root, string id) => Find(root, id) ?? throw new InvalidOperationException($"Missing {id} under {root}.");
    private static ToggleState State(AutomationElement element) => element.Patterns.Toggle.Pattern.ToggleState.Value;
    private static void Click(AutomationElement element) {
        Assert.IsTrue(element.IsEnabled, $"Element {element} is disabled.");
        Assert.IsFalse(element.Properties.IsOffscreen.ValueOrDefault, $"Element {element} is offscreen.");
        var point = element.GetClickablePoint();
        var target = element.Automation.FromPoint(point);
        Assert.AreEqual(element.Properties.ProcessId.Value, target.Properties.ProcessId.Value,
            $"The click point for {element} belongs to {target}.");
        element.Click();
        Wait.UntilInputIsProcessed();
    }
}
