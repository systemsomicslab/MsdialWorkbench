using CompMs.Common.DataObj.Property;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.MsdialCore.Algorithm.Tests;

[TestClass]
public class IsotopeLabelFormsTests
{
    private static readonly Formula Glutathione = new(10, 17, 3, 6, 0, 1, 0, 0, 0, 0, 0);

    [TestMethod]
    [DataRow("13C", 1, 10, 10 * 1.003354838)]
    [DataRow("15N", 1, 3, 3 * .997034893)]
    [DataRow("34S", 1, 1, 1.9957959)]
    [DataRow("18O", 1, 6, 6 * 2.00424638)]
    [DataRow("Deuterium", 1, 17, 17 * 1.006276745)]
    [DataRow("13C+15N", 1, 13, 10 * 1.003354838 + 3 * .997034893)]
    [DataRow("13C+34S", 1, 11, 10 * 1.003354838 + 1.9957959)]
    [DataRow("15N+34S", 1, 4, 3 * .997034893 + 1.9957959)]
    [DataRow("13C+15N+34S", 1, 14, 10 * 1.003354838 + 3 * .997034893 + 1.9957959)]
    [DataRow("13C", 2, 20, 20 * 1.003354838)]
    public void AFormulaGivesTheNumberAndTheMassOfTheFullLabel(string label, int molecules, int count, double massShift) {
        var forms = IsotopeLabelForms.OfFormula(Glutathione, molecules, Element(label));

        Assert.AreEqual(count, forms.MaxCount);
        Assert.AreEqual(massShift, forms.MaxMassShift, 1e-5);
        Assert.AreEqual(count, forms.Nearest(massShift).Count);
        Assert.AreEqual(massShift, forms.Nearest(massShift).MassShift, 1e-5);
        // Nothing is heavier than the full label.
        Assert.AreEqual(count, forms.Nearest(massShift + 3).Count);
    }

    /// <summary>The atoms of each element are counted separately. An atom of 34S and two atoms of 13C differ by 11 mDa.</summary>
    [TestMethod]
    [DataRow("13C+15N", 4 * 1.003354838 + 2 * .997034893, 6)]
    [DataRow("13C+34S", 2 * 1.003354838, 2)]
    [DataRow("13C+34S", 1.9957959, 1)]
    [DataRow("13C+15N+34S", 9 * 1.003354838 + 3 * .997034893 + 1.9957959, 13)]
    [DataRow("13C+15N", .3, 0)]
    public void TheNearestFormOfALabelOfSeveralElementsIsFound(string label, double massShift, int count) {
        Assert.AreEqual(count, IsotopeLabelForms.OfFormula(Glutathione, 1, Element(label)).Nearest(massShift).Count);
    }

    [TestMethod]
    public void WithoutAFormulaTheNumberFollowsFromTheMassAndTheCharge() {
        Assert.AreEqual(50, IsotopeLabelForms.OfUnknown(600.3, 1, Element("13C")).MaxCount);
        Assert.AreEqual(100, IsotopeLabelForms.OfUnknown(600.3, 2, Element("13C")).MaxCount);
        Assert.AreEqual(6, IsotopeLabelForms.OfUnknown(600.3, 1, Element("15N")).MaxCount);
        Assert.AreEqual(4, IsotopeLabelForms.OfUnknown(600.3, 1, Element("34S")).MaxCount);
        Assert.IsFalse(IsotopeLabelForms.NeedsFormula(Element("13C")));
        Assert.IsTrue(IsotopeLabelForms.NeedsFormula(Element("13C+15N")));
    }

    private static IsotopeElement Element(string label) => new IsotopeTrackingDictionary().IsotopeElements.Find(element => element.ElementName == label);
}
