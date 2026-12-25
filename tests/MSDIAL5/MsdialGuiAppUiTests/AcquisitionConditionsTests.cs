using CompMs.App.Msdial.UiTests.Infrastructure;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace CompMs.App.Msdial.UiTests;

/// <summary>
/// The "LC conditions" and "MS conditions" buttons of the View tab open their windows for the
/// selected analysis file, and the MS window shows the scan cycle worked out from the spectra.
/// </summary>
[TestClass, TestCategory("UI"), DoNotParallelize]
public sealed class AcquisitionConditionsTests {
    private const string LcTitle = "LC conditions";
    private const string MsTitle = "MS conditions";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void ViewTabButtonsShowTheConditionsOfTheSelectedFile() {
        var exe = RunParameters.RequireMsdialExe(TestContext);
        var project = new CurationProject(TestContext);
        using var session = MsdialSession.Launch(TestContext, exe);
        Workflow.OpenProject(session, project.ProjectFile);
        var file = session.ById(session.MainWindow, "ListBox_FileName").AsListBox().Items[0];
        session.MainWindow.BringToFront();
        file.DoubleClick();
        session.Settle("opening the first analysis file", title => title.StartsWith("Progress"));
        Workflow.SelectRibbonTab(session, "View");

        // mzML carries no LC method: the window opens and says which formats it reads.
        session.Press(session.ButtonNamed(session.MainWindow, LcTitle), LcTitle);
        var lc = session.WaitForWindow(LcTitle, Timeout);
        var lcText = session.ReadText(lc);
        StringAssert.Contains(lcText, "sample-a");
        StringAssert.Contains(lcText, "Method settings are not read from");
        lc.Close();
        session.Settle("closing the LC conditions");

        session.Press(session.ButtonNamed(session.MainWindow, MsTitle), MsTitle);
        var ms = session.WaitForWindow(MsTitle, Timeout);
        // The spectra are read in the background; the scan events appear when they are.
        var events = session.WaitFor("the scan events being shown",
            () => ms.FindFirstDescendant(cf => cf.ByName("Scan events").And(cf.ByControlType(ControlType.Group))) is { IsOffscreen: false } group ? group : null,
            Timeout,
            title => title == MsTitle);
        var grid = events.FindFirstDescendant(cf => cf.ByControlType(ControlType.DataGrid))?.AsDataGridView();
        Assert.IsNotNull(grid, "The scan events table is missing.");
        Assert.IsTrue(grid!.Rows.Length >= 2, $"Expected an MS1 and an MS/MS event, found {grid.Rows.Length} rows.");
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
