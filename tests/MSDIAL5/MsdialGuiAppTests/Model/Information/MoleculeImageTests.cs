using CompMs.Common.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Windows.Media;

namespace CompMs.App.Msdial.Model.Information.Tests;

[TestClass]
public class MoleculeImageTests
{
    [TestMethod]
    public void ValidMoleculeYieldsFrozenDrawingImageWithContent() {
        var molecule = new MoleculeProperty { SMILES = "CCCCCCCCCCCCCCCC(=O)O" };
        var target = new MoleculeImage(molecule);

        var image = target.Image.Result;

        Assert.IsNotNull(image);
        Assert.IsTrue(image.IsFrozen);
        Assert.IsInstanceOfType(image, typeof(DrawingImage));
        var drawing = ((DrawingImage)image).Drawing;
        Assert.IsNotNull(drawing);
        Assert.IsTrue(drawing.IsFrozen);
        Assert.IsTrue(drawing.Bounds.Width > 0);
        Assert.IsTrue(drawing.Bounds.Height > 0);
        var group = drawing as DrawingGroup;
        Assert.IsNotNull(group);
        Assert.IsTrue(group.Children.Count > 0);
        Assert.IsFalse(target.IsFailed);
        Assert.IsFalse(target.IsLoading);
    }

    [TestMethod]
    public void InvalidSmilesYieldsNoImageAndFailureFlag() {
        var molecule = new MoleculeProperty { SMILES = "not-a-smiles" };
        var target = new MoleculeImage(molecule);

        var image = target.Image.Result;

        Assert.IsNull(image);
        Assert.IsTrue(target.IsFailed);
        Assert.IsFalse(target.IsLoading);
    }

    [TestMethod]
    public void FailedMoleculeImageHasNoImage() {
        var target = MoleculeImage.FailedMoleculeImage;

        Assert.IsNull(target.Image.Result);
        Assert.IsTrue(target.IsFailed);
    }
}
