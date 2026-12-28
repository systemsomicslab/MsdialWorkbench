using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.App.Msdial.View.Information.Tests;

[TestClass]
public class ZoomableMoleculeStructureViewTests
{
    [STATestMethod]
    public void TheViewCanBeInstantiated() {
        // Instantiating parses the control XAML; a malformed Resources block or a broken
        // style reference fails here instead of crashing the application on startup.
        var target = new ZoomableMoleculeStructureView();
        Assert.IsNotNull(target);
        Assert.IsNotNull(target.FindResource("OverlayButton"));
    }
}
