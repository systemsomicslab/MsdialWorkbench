using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.Common.Lipidomics.Tests
{
    [TestClass]
    public class HBMPEidSpectrumGeneratorTests
    {
        [DataTestMethod]
        [DataRow("[M+H]+", 6)]
        [DataRow("[M+NH4]+", 8)]
        public void Generate_SpeciesLevelHBMP_ReturnsOnlyPrecursorAndClassPeaks(string adductName, int expectedCount)
        {
            var lipid = (Lipid)FacadeLipidParser.Default.Parse("HBMP 52:2");
            Assert.IsInstanceOfType(lipid.Chains, typeof(TotalChain));
            var adduct = AdductIon.GetAdductIon(adductName);
            var generator = FacadeLipidSpectrumGenerator.EidLipidGenerator;

            Assert.IsTrue(generator.CanGenerate(lipid, adduct));
            var peaks = generator.Generate(lipid, adduct, null).Spectrum;

            Assert.AreEqual(expectedCount, peaks.Count);
            Assert.IsTrue(peaks.Any(p => p.SpectrumComment == SpectrumComment.precursor));
            Assert.IsTrue(peaks.Any(p => p.SpectrumComment == SpectrumComment.metaboliteclass));
            Assert.IsTrue(peaks.All(p => p.SpectrumComment == SpectrumComment.precursor
                || p.SpectrumComment == SpectrumComment.metaboliteclass));
        }
    }
}
