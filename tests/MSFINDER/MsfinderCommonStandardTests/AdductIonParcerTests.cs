using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rfx.Riken.OsakaUniv;

namespace MsfinderCommonStandardTests;

[TestClass]
public sealed class AdductIonParcerTests
{
    [TestMethod]
    [DataRow("[M+H]+", "+H")]
    [DataRow("[2M-H]-", "-H")]
    [DataRow("[M]+", "")]
    [DataRow("[M+DMSO+H]+", "+DMSO+H")]
    [DataRow("[M+Mg-H]+", "+Mg-H")]
    public void GetAdductContentKeepsEveryTermAfterTheMolecule(string adduct, string expected) {
        Assert.AreEqual(expected, AdductIonParcer.GetAdductContent(adduct));
    }
}
