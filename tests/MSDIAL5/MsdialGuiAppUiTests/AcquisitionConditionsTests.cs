using CompMs.App.Msdial.UiTests.Infrastructure;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace CompMs.App.Msdial.UiTests;

/// <summary>
/// The "MS conditions" button of the View tab opens its window for the selected analysis file and
/// shows the scan cycle worked out from the spectra; "LC conditions" is off for a format without an LC method.
/// </summary>
[TestClass, TestCategory("UI"), DoNotParallelize]
public sealed class AcquisitionConditionsTests {
    private const string LcTitle = "LC conditions";
    private const string MsTitle = "MS conditions";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void ViewTabShowsTheScanCycleOfTheSelectedFile() {
        var exe = RunParameters.RequireMsdialExe(TestContext);
        var project = new CurationProject(TestContext);
        using var session = MsdialSession.Launch(TestContext, exe);
        Workflow.OpenProject(session, project.ProjectFile);
        var file = session.ById(session.MainWindow, "ListBox_FileName").AsListBox().Items[0];
        session.MainWindow.BringToFront();
        file.DoubleClick();
        session.Settle("opening the first analysis file", title => title.StartsWith("Progress"));
        Workflow.SelectRibbonTab(session, "View");

        // mzML carries no LC method, so there is nothing for the LC button to show.
        Assert.IsFalse(session.ButtonNamed(session.MainWindow, LcTitle).IsEnabled, "LC conditions should be disabled for mzML.");

        session.Press(session.ButtonNamed(session.MainWindow, MsTitle), MsTitle);
        var ms = session.WaitForWindow(MsTitle, Timeout);
        // The spectra are read in the background; the scan events appear when they are.
        var events = session.WaitFor("the scan events being shown",
            () => ms.FindFirstDescendant(cf => cf.ByName("Scan events").And(cf.ByControlType(ControlType.Group))) is { IsOffscreen: false } group ? group : null,
            Timeout,
            title => title == MsTitle);
        var grid = events.FindFirstDescendant(cf => cf.ByControlType(ControlType.DataGrid))?.AsDataGridView();
        Assert.IsNotNull(grid, "The scan events table is missing.");
        // The synthetic project has MS1 scans only, so the cycle is one MS1 event.
        Assert.AreEqual(1, grid!.Rows.Length, "Expected one MS1 event.");
        Assert.AreEqual("MS1", grid.Rows[0].Cells[1].Value);
        var msText = session.ReadText(ms);
        StringAssert.Contains(msText, "Cycle time");
        Assert.IsTrue(ms.FindAllDescendants(cf => cf.ByControlType(ControlType.Group)).Any(g => g.Name == "Scan cycle"), "The scan cycle is missing.");
        session.SaveCapture(ms, "ms-conditions");
        ms.Close();
        session.Settle("closing the MS conditions");

        session.Close();
        project.Delete();
    }
}
