using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.Common.Lipidomics.Tests;

[TestClass()]
public class LipidomicsConverterTests
{
    [TestMethod()]
    public void ConvertMsdialLipidnameToLipidMoleculeObjectVS2Test() {
        var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2("PC 16:0_18:2", "PC");
        Assert.AreEqual("Glycerophospholipids", molecule.LipidCategory);
        Assert.AreEqual(LbmClass.PC, molecule.LipidClass);
        Assert.AreEqual("PC", molecule.LipidSubclass);
        Assert.AreEqual("PC 16:0_18:2", molecule.LipidName);
        Assert.AreEqual("16:0", molecule.Sn1AcylChainString);
        Assert.AreEqual(16, molecule.Sn1CarbonCount);
        Assert.AreEqual(0, molecule.Sn1DoubleBondCount);
        Assert.AreEqual(0, molecule.Sn1Oxidizedount);
        Assert.AreEqual("18:2", molecule.Sn2AcylChainString);
        Assert.AreEqual(18, molecule.Sn2CarbonCount);
        Assert.AreEqual(2, molecule.Sn2DoubleBondCount);
        Assert.AreEqual(0, molecule.Sn2Oxidizedount);
        Assert.AreEqual("PC 34:2", molecule.SublevelLipidName);
        Assert.AreEqual("34:2", molecule.TotalChainString);
        Assert.AreEqual(34, molecule.TotalCarbonCount);
        Assert.AreEqual(2, molecule.TotalDoubleBondCount);
        Assert.AreEqual(0, molecule.TotalOxidizedCount);
    }

    [DataTestMethod()]
    [DataRow("FA 18:1", "FA", 0)]
    [DataRow("FA 18:1;O", "FA", 1)]
    [DataRow("FA 18:1;O2", "FA", 2)]
    public void EstimateOxidizeTest(string lipidname, string ontology, int expected) {
        var lipid = new LipidMolecule();
        LipidomicsConverter.SetLipidAcylChainProperties(lipid, lipidname, ontology);
        Assert.AreEqual(expected, lipid.TotalOxidizedCount);
    }

    // Names a user can register by mistake. Each one used to throw inside the converter;
    // it must come back as an unvalidated molecule so the reference is scored by spectrum only.
    [DataTestMethod()]
    [DataRow("Cholesterol d7", "ST")] // mono chain token without ':'
    [DataRow("CE 18.1", "CE")]
    [DataRow("PC 34", "PC")]
    [DataRow("Cer 18:1;2O/16", "Cer_NS")] // second of two chains without ':'
    [DataRow("TG 16:0_18:1_18", "TG")] // third of three
    [DataRow("CL 16:0_18:1_18:1_18", "CL")] // fourth of four
    [DataRow("Q1", "CoQ")] // CoQ name shorter than "CoQ"
    [DataRow(null, "PC")]
    public void ConvertMsdialLipidnameToLipidMoleculeObjectVS2_MisregisteredReference_IsNotValidated(string name, string compoundClass) {
        var reference = new MoleculeMsReference
        {
            Name = name,
            CompoundClass = compoundClass,
            AdductType = AdductIon.GetAdductIon("[M+H]+"),
            IonMode = IonMode.Positive,
        };
        var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
        Assert.IsFalse(molecule.IsValidatedFormat);
        Assert.IsNull(molecule.LipidName);
    }

    [DataTestMethod()]
    [DataRow("Cholesterol d7", "ST")]
    [DataRow("Cer 18:1;2O/16", "Cer_NS")]
    [DataRow("Q1", "CoQ")]
    [DataRow(null, "PC")]
    public void ConvertMsdialLipidnameToLipidMoleculeObjectVS2_MisregisteredName_IsNotValidated(string name, string ontology) {
        var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(name, ontology);
        Assert.IsFalse(molecule.IsValidatedFormat);
        Assert.AreEqual(0, molecule.TotalCarbonCount);
    }

    // The MSP parser leaves Formula null for FORMULA: "", "Unknown" or "null". The name still parses.
    [TestMethod()]
    public void ConvertMsdialLipidnameToLipidMoleculeObjectVS2_NullFormula_KeepsLipidName() {
        var reference = new MoleculeMsReference
        {
            Name = "PC 16:0_18:1",
            CompoundClass = "PC",
            Formula = null,
            AdductType = AdductIon.GetAdductIon("[M+H]+"),
            IonMode = IonMode.Positive,
        };
        var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
        Assert.IsTrue(molecule.IsValidatedFormat);
        Assert.AreEqual("PC 16:0_18:1", molecule.LipidName);
        Assert.AreEqual(string.Empty, molecule.Formula);
    }

    [DataTestMethod]
    [DataRow("OxFA", "FA 18:0;2OH", "FA 18:0;O", "18:0;2OH", 1, null, 0, null, null)]
    [DataRow("DMEDOxFA", "DMEDFA 18:1(9Z);2OH", "DMEDFA 18:1;O", "18:1(9Z);2OH", 1, null, 0, null, null)]
    [DataRow("OxPC", "PC 16:1;O2_18:0", "PC 34:1;O2", "16:1;O2", 2, "18:0", 0, null, null)]
    [DataRow("Cer_ABP", "Cer 18:0;O3/24:0;2OH,3OH", "Cer 42:0;O5", "18:0;O3", 3, "24:0;2OH,3OH", 2, null, null)]
    [DataRow("Cer_EBDS", "Cer 18:0;O2/26:0;3O(FA 18:1)", "Cer 62:2;O4", "18:0;O2", 2, "26:0;3O", 1, "18:1", null)]
    [DataRow("Cer_NS_d7", "Cer 18:1;O2[D7]/16:0", "Cer 34:1;O2[D7]", "18:1;O2[D7]", 2, "16:0", 0, null, null)]
    [DataRow("Cer_AH_d9", "Cer 18:1;O3/24:0;2OH[D9]", "Cer 42:1;O4[D9]", "18:1;O3", 3, "24:0;2OH[D9]", 1, null, null)]
    [DataRow("Cer_NH_d9", "Cer 18:1;O3/24:0[D9]", "Cer 42:1;O3[D9]", "18:1;O3", 3, "24:0[D9]", 0, null, null)]
    [DataRow("LNAPE", "LPE-N[FA 18:1] 16:0", "LPE-N[FA] 34:1", "16:0", 0, "18:1", 0, null, null)]
    [DataRow("ASM", "SM 18:1;O2(FA16:0)/24:0", "SM 58:2;O3", "18:1;O2", 2, "24:0", 0, "16:0", null)]
    [DataRow("HexCer_EOS", "Hex-Cer 44:1;O3(FA 18:1)", "Hex-Cer 62:3;O4", "44:1;O3", 3, "18:1", 0, null, null)]
    [DataRow("ASHexCer", "ASHex-Cer (O-16:0)42:1;O2", "ASHex-Cer 58:1;O2", "O-16:0", 0, "42:1;O2", 2, null, null)]
    [DataRow("MLCL", "LCL 16:0/18:1_18:1", "LCL 52:2", "16:0", 0, "18:1", 0, "18:1", null)]
    [DataRow("TG_EST", "TG 18:1_18:1_16:0;O(FA 16:0)", "TG 68:3;O2", "18:1", 0, "18:1", 0, "16:0;O", "16:0")]
    [DataRow("TG_EST", "TG 18:1_18:1_32:1;O2", "TG 68:3;O2", "18:1", 0, "18:1", 0, "32:1;O2", null)]
    public void ReadsReviewedChains(string ontology, string detail, string species,
        string first, int firstO, string second, int secondO, string third, string fourth) {
        var reference = new MoleculeMsReference {
            Name = species + "|" + detail, CompoundClass = ontology, AdductType = AdductIon.GetAdductIon("[M+H]+"),
        };
        foreach (var lipid in new[] {
            LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(detail, ontology),
            LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference),
        }) {
            Assert.IsTrue(lipid.IsValidatedFormat);
            Assert.AreEqual(detail, lipid.LipidName);
            Assert.AreEqual(species, lipid.SublevelLipidName);
            Assert.AreEqual(first, lipid.Sn1AcylChainString);
            Assert.AreEqual(second, lipid.Sn2AcylChainString);
            Assert.AreEqual(third, lipid.Sn3AcylChainString);
            Assert.AreEqual(fourth, lipid.Sn4AcylChainString);
            Assert.AreEqual(firstO, lipid.Sn1Oxidizedount);
            Assert.AreEqual(secondO, lipid.Sn2Oxidizedount);
            Assert.AreEqual(lipid.Sn1CarbonCount + lipid.Sn2CarbonCount + lipid.Sn3CarbonCount + lipid.Sn4CarbonCount, lipid.TotalCarbonCount);
            Assert.AreEqual(lipid.Sn1DoubleBondCount + lipid.Sn2DoubleBondCount + lipid.Sn3DoubleBondCount + lipid.Sn4DoubleBondCount, lipid.TotalDoubleBondCount);
            Assert.AreEqual(firstO + secondO + lipid.Sn3Oxidizedount + lipid.Sn4Oxidizedount, lipid.TotalOxidizedCount);
        }
    }

    [DataTestMethod]
    [DataRow("PC 34:1", 1, null)]
    [DataRow("PC 16:1_18:0", 2, "16:1")]
    [DataRow("PC 18:0/16:1", 3, "18:0")]
    public void ResolutionFollowsTheSuppliedChains(string name, int level, string first) {
        var lipid = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(name, "PC");
        Assert.IsTrue(lipid.IsValidatedFormat);
        Assert.AreEqual(level, lipid.AnnotationLevel);
        Assert.AreEqual(first, lipid.Sn1AcylChainString);
        Assert.AreEqual(34, lipid.TotalCarbonCount);
        Assert.AreEqual(1, lipid.TotalDoubleBondCount);
    }

    [DataTestMethod]
    [DataRow("PC 16:0_18:x")]
    [DataRow("PC 16:0_x:1")]
    [DataRow("PC 16:0__18:1")]
    [DataRow("PC 16:0_18:1;O2junk")]
    [DataRow("PC 16:0_18:1_8:0_8:0_8:0")]
    [DataRow("PC 16:0_18:1(FA 16:0")]
    public void MalformedChainsLeaveNoPartialComposition(string name) {
        var lipid = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(name, "PC");
        Assert.IsFalse(lipid.IsValidatedFormat);
        Assert.IsNull(lipid.Sn1AcylChainString);
        Assert.AreEqual(0, lipid.TotalCarbonCount);
    }

    [DataTestMethod]
    [DataRow("SPE", "ST 27:1;O;PE")]
    [DataRow("SPEHex", "SG 27:1;O;Hex;PE")]
    [DataRow("SPGHex", "SG 27:1;O;Hex;PG")]
    public void SterolHeadgroupsAreNotPartOfTheChain(string ontology, string name) {
        var lipid = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(name, ontology);
        Assert.IsTrue(lipid.IsValidatedFormat);
        Assert.AreEqual(name, lipid.LipidName);
        Assert.AreEqual(27, lipid.TotalCarbonCount);
        Assert.AreEqual(1, lipid.TotalOxidizedCount);
    }

    [DataTestMethod]
    [DataRow("OxPC", "PC 8:0_2:0;O", "PC 2:0;O_8:0")]
    [DataRow("OxTG", "TG 15:3_22:5_14:2;O", "TG 14:2;O_15:3_22:5")]
    [DataRow("OxTG", "TG 15:3_22:5_14:2;O", "TG 15:3_14:2;O_22:5")]
    public void OxidationFollowsTheChainThroughScoring(string ontology, string legacy, string reordered) {
        var pc = ontology == "OxPC";
        var reference = new MoleculeMsReference {
            Name = legacy, CompoundClass = ontology,
            PrecursorMz = pc ? 486.211 : 862.6555,
            AdductType = AdductIon.GetAdductIon(pc ? "[M+HCOO]-" : "[M+NH4]+"),
        };
        var scan = new MSScanProperty {
            Spectrum = pc
                ? new() { new SpectrumPeak(426.189842, 999), new SpectrumPeak(143.107753, 600),
                          new SpectrumPeak(75.008768, 100), new SpectrumPeak(56.998203, 100) }
                : new() { new SpectrumPeak(609.451351, 999), new SpectrumPeak(605.456437, 999),
                          new SpectrumPeak(591.440787, 500), new SpectrumPeak(515.373101, 999), new SpectrumPeak(497.362536, 500) },
        };
        var old = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
        reference.Name = reordered;
        var parsed = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
        var expected = MsScanMatching.GetLipidMoleculeAnnotationResult(scan, old, 0.025);
        Assert.IsNotNull(expected);
        foreach (var result in new[] {
            MsScanMatching.GetLipidMoleculeAnnotationResult(scan, parsed, 0.025),
            MsScanMatching.GetLipidMoleculerSpeciesLevelAnnotationResultForEIEIO(scan, parsed, 0.025),
            MsScanMatching.GetLipidMoleculerSpeciesLevelAnnotationResultForOAD(scan, parsed, 0.025),
        }) {
            Assert.IsNotNull(result);
            Assert.AreEqual(expected.LipidName, result.LipidName);
            Assert.AreEqual(expected.Score, result.Score, 1e-8);
        }
        Assert.AreEqual(reordered, parsed.LipidName);
        Assert.AreEqual(reordered.Split(' ')[1].Split('_')[0], parsed.Sn1AcylChainString);
    }
}
