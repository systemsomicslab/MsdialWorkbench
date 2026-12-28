using CompMs.App.Msdial.View.Information;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Windows;

namespace CompMs.App.Msdial.View.Information.Tests;

[TestClass]
public class ZoomableMoleculeStructureViewGeometryTests
{
    private static readonly Size Viewport = new Size(600, 400);
    private static readonly Size WideSource = new Size(3000, 30);
    private static readonly Size CompactSource = new Size(800, 200);

    [TestMethod]
    public void ClampScaleLimitsTheZoomRange() {
        Assert.AreEqual(1.0, ZoomableMoleculeStructureView.ClampScale(0.5), 1e-9);
        Assert.AreEqual(2.0, ZoomableMoleculeStructureView.ClampScale(2.0), 1e-9);
        Assert.AreEqual(8.0, ZoomableMoleculeStructureView.ClampScale(10.0), 1e-9);
    }

    [TestMethod]
    public void TranslateAfterZoomKeepsTheCursorPointStationary() {
        var cursor = new Point(420, 130);
        var translate = new Vector(-120, -45);

        var next = ZoomableMoleculeStructureView.TranslateAfterZoom(2.0, 4.0, translate, cursor);

        // display = local * scale + translate must match at the cursor for both scales.
        var localX = (cursor.X - translate.X) / 2.0;
        var localY = (cursor.Y - translate.Y) / 2.0;
        Assert.AreEqual(cursor.X, localX * 4.0 + next.X, 1e-9);
        Assert.AreEqual(cursor.Y, localY * 4.0 + next.Y, 1e-9);
    }

    [TestMethod]
    public void FittedSizeFitsTheSourceIntoTheViewport() {
        Assert.AreEqual(new Size(600, 6), ZoomableMoleculeStructureView.FittedSize(WideSource, Viewport));
        Assert.AreEqual(new Size(600, 150), ZoomableMoleculeStructureView.FittedSize(CompactSource, Viewport));
        Assert.IsNull(ZoomableMoleculeStructureView.FittedSize(null, Viewport));
        Assert.IsNull(ZoomableMoleculeStructureView.FittedSize(WideSource, new Size(0, 400)));
    }

    [TestMethod]
    public void TranslateIsZeroAtFitZoom() {
        var translate = ZoomableMoleculeStructureView.ClampTranslateToViewport(1.0, new Vector(-100, 50), Viewport, null);
        Assert.AreEqual(default(Vector), translate);
    }

    [TestMethod]
    public void TranslateStaysWithinThePannableRange() {
        var fitted = new Size(600, 400); // fills the viewport exactly
        var clamped = ZoomableMoleculeStructureView.ClampTranslateToViewport(2.0, new Vector(30, -900), Viewport, fitted);
        Assert.AreEqual(new Vector(0, -400), clamped);
    }

    [TestMethod]
    public void LetterboxedStructureKeepsSlackAxisReachable() {
        // Wide source in a tall viewport: at 2x the scaled band sits below the viewport
        // (Uniform centers it first), so the offset must pull it back into view.
        var fitted = ZoomableMoleculeStructureView.FittedSize(CompactSource, Viewport);
        Assert.IsNotNull(fitted);
        var clamped = ZoomableMoleculeStructureView.ClampTranslateToViewport(2.0, new Vector(-600, 500), Viewport, fitted);
        Assert.AreEqual(-600, clamped.X, 1e-9);
        Assert.AreEqual(-150, clamped.Y, 1e-9);
    }

    [TestMethod]
    public void CenteredTranslateRecentersAroundTheViewportCenter() {
        var centered = ZoomableMoleculeStructureView.CenteredTranslate(2.0, Viewport);
        Assert.AreEqual(-300, centered.X, 1e-9);
        Assert.AreEqual(-200, centered.Y, 1e-9);
        Assert.AreEqual(default(Vector), ZoomableMoleculeStructureView.CenteredTranslate(1.0, Viewport));
    }
}
