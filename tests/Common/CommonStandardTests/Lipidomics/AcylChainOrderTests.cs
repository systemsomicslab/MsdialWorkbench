using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using static CompMs.Common.Lipidomics.LipidMsmsCharacterizationUtility;

namespace CompMs.Common.Lipidomics.Tests
{
    [TestClass]
    public class AcylChainOrderTests
    {
        [DataTestMethod]
        [DataRow(LbmClass.PA)]
        [DataRow(LbmClass.PC)]
        [DataRow(LbmClass.PE)]
        [DataRow(LbmClass.PG)]
        [DataRow(LbmClass.PI)]
        [DataRow(LbmClass.PS)]
        [DataRow(LbmClass.PT)]
        [DataRow(LbmClass.BMP)]
        [DataRow(LbmClass.MGDG)]
        [DataRow(LbmClass.DGDG)]
        [DataRow(LbmClass.SQDG)]
        [DataRow(LbmClass.DGTS)]
        [DataRow(LbmClass.DGTA)]
        [DataRow(LbmClass.DGCC)]
        [DataRow(LbmClass.PC_d5)]
        [DataRow(LbmClass.PEtOH)]
        [DataRow(LbmClass.MMPE)]
        [DataRow(LbmClass.DMPE)]
        [DataRow(LbmClass.PMeOH)]
        [DataRow(LbmClass.PBtOH)]
        [DataRow(LbmClass.DGGA)]
        [DataRow(LbmClass.SMGDG)]
        [DataRow(LbmClass.bmPC)]
        [DataRow(LbmClass.CSPHex)]
        [DataRow(LbmClass.BRSPHex)]
        [DataRow(LbmClass.CASPHex)]
        [DataRow(LbmClass.SISPHex)]
        [DataRow(LbmClass.STSPHex)]
        public void UnresolvedChainsUseCarbonThenDoubleBondCount(LbmClass lipidClass)
        {
            var name = lipidClass.ToString();
            var lipid = getPhospholipidMoleculeObjAsLevel2(name, lipidClass, 18, 0, 16, 1, 42);
            Assert.AreEqual(name + " 16:1_18:0", lipid.LipidName);
            Assert.AreEqual(name + " 34:1", lipid.SublevelLipidName);
            Assert.AreEqual(lipidClass, lipid.LipidClass);
            Assert.AreEqual(16, lipid.Sn1CarbonCount);
            Assert.AreEqual(1, lipid.Sn1DoubleBondCount);
            Assert.AreEqual("18:0", lipid.Sn2AcylChainString);
            Assert.AreEqual(42d, lipid.Score);
            Assert.AreEqual(name + " 18:0_18:2",
                getPhospholipidMoleculeObjAsLevel2(name, lipidClass, 18, 2, 18, 0, 42).LipidName);
        }

        [TestMethod]
        public void MolecularSpeciesAndLegacyNamesUseTheSameOrder()
        {
            var pc = FacadeLipidParser.Default.Parse("PC 18:0_16:1");
            Assert.AreEqual("PC 16:1_18:0", pc.Name);
            Assert.AreEqual("PC 18:0/16:1", FacadeLipidParser.Default.Parse("PC 18:0/16:1").Name);
            Assert.AreEqual("TG 16:1_18:0_18:1", FacadeLipidParser.Default.Parse("TG 18:1_18:0_16:1").Name);
            Assert.AreEqual("PC O-20:0_16:1", FacadeLipidParser.Default.Parse("PC O-20:0_16:1").Name);
        }

        [TestMethod]
        public void GlycerolipidsKeepTheEtherAndResolvedPositionsFixed()
        {
            Assert.AreEqual("DG 16:1_18:0", getDiacylglycerolMoleculeObjAsLevel2("DG", LbmClass.DG, 18, 0, 16, 1, 1).LipidName);
            Assert.AreEqual("TG 16:1_18:0_18:1", getTriacylglycerolMoleculeObjAsLevel2("TG", LbmClass.TG, 18, 1, 18, 0, 16, 1, 1).LipidName);
            Assert.AreEqual("TG O-20:0_16:1_18:0", getEthertagMoleculeObjAsLevel2("TG", LbmClass.EtherTG, 20, 0, 18, 0, 16, 1, 1).LipidName);
            Assert.AreEqual("PC 18:0/16:1", getPhospholipidMoleculeObjAsLevel3("PC", LbmClass.PC, 18, 0, 16, 1, 1).LipidName);
            Assert.AreEqual("PC 18:0/16:1", LipidEieioMsmsCharacterization.getTwoChainLipidMoleculeObjAsPositionChain(
                "PC", LbmClass.PC, 18, 0, 16, 1, 1).LipidName);
            Assert.AreEqual("TG 16:1/20:2/18:0", LipidEieioMsmsCharacterization.getTriacylglycerolMoleculeObjAsPositionChain(
                "TG", LbmClass.TG, 18, 0, 20, 2, 16, 1, 1).LipidName);
        }

        [TestMethod]
        public void PartialAssignmentsKeepTheirGroups()
        {
            Assert.AreEqual("HBMP 20:0/16:1_18:0", getAcylglycerolMoleculeObjAsLevel2("HBMP", LbmClass.HBMP, 20, 0, 18, 0, 16, 1, 1).LipidName);
            Assert.AreEqual("MLCL 20:0/16:1_18:0", getLysocardiolipinMoleculeObjAsLevel2("MLCL", LbmClass.MLCL, 20, 18, 16, 0, 0, 1, 1).LipidName);
            Assert.AreEqual("CL 16:1_18:0_18:1_18:1", getCardiolipinMoleculeObjAsLevel2_1("CL", LbmClass.CL, 18, 16, 18, 18, 0, 1, 1, 1, 1).LipidName);
            Assert.AreEqual("CL 16:1_22:0_18:0_20:1", getCardiolipinMoleculeObjAsLevel2_2("CL", LbmClass.CL, 20, 18, 22, 16, 1, 0, 0, 1, 1).LipidName);
            Assert.AreEqual("CL 34:2_36:1", getCardiolipinMoleculeObjAsLevel2_0("CL", LbmClass.CL, 36, 1, 34, 2, 1).LipidName);
        }

        [TestMethod]
        public void OxygenMovesWithTheChain()
        {
            var pc = getOxydizedPhospholipidMoleculeObjAsLevel2("PC", LbmClass.OxPC, 18, 0, 16, 1, 0, 2, 1);
            Assert.AreEqual("PC 16:1;O2_18:0", pc.LipidName);
            Assert.AreEqual(2, pc.Sn1Oxidizedount);
            Assert.AreEqual(0, pc.Sn2Oxidizedount);
            var tg = getOxTriacylglycerolMoleculeObjAsLevel2("TG", LbmClass.OxTG, 18, 0, 20, 1, 16, 1, 2, 1);
            Assert.AreEqual("TG 16:1;O2_18:0_20:1", tg.LipidName);
            Assert.AreEqual("TG 54:2;O2", tg.SublevelLipidName);
            Assert.AreEqual("16:1;O2", tg.Sn1AcylChainString);
            Assert.AreEqual(2, tg.Sn1Oxidizedount);
            Assert.AreEqual(0, tg.Sn3Oxidizedount);
            Assert.AreEqual(20, tg.Sn3CarbonCount);
        }

        [TestMethod]
        public void UnresolvedChainsUseTheSameOrderWithSpecialAttachments()
        {
            Assert.AreEqual("ADGGA 16:1_18:0_20:1", getTriacylglycerolMoleculeObjAsLevel2(
                "ADGGA", LbmClass.ADGGA, 20, 1, 18, 0, 16, 1, 1).LipidName);
            Assert.AreEqual("ADGGA (O-20:1)16:1_18:0", getAdggaMoleculeObjAsLevel2(
                "ADGGA", LbmClass.ADGGA, 20, 1, 18, 0, 16, 1, 1).LipidName);
            Assert.AreEqual("DLCL 16:1_18:0", getCardiolipinMoleculeObjAsLevel2_0(
                "DLCL", LbmClass.DLCL, 18, 0, 16, 1, 1).LipidName);
            Assert.AreEqual("MLCL 16:1_36:0", getCardiolipinMoleculeObjAsLevel2_0(
                "MLCL", LbmClass.MLCL, 16, 1, 36, 0, 1).LipidName);
            Assert.AreEqual("TG 16:1_18:0_14:0;O(FA 12:0)", getFahfaTriacylglycerolMoleculeObjAsLevel2(
                "TG", LbmClass.TG_EST, 18, 0, 16, 1, 14, 0, 12, 0, 0, 1).LipidName);
            Assert.AreEqual("SG 27:1;O;Hex;PA 16:1_18:0", getPhospholipidMoleculeObjAsLevel2(
                "SG 27:1;O;Hex;PA", LbmClass.CSPHex, 18, 0, 16, 1, 1).LipidName);
        }

        [TestMethod]
        public void UnresolvedPcHasTheSameNameAndScoreAcrossAcquisitionMethods()
        {
            const double precursor = 760.585;
            var adduct = AdductIon.GetAdductIon("[M+H]+");
            // Two acyl losses, no position-specific product ions.
            var scan = new MSScanProperty {
                Spectrum = new List<SpectrumPeak> {
                    new SpectrumPeak(184.07332, 100),
                    new SpectrumPeak(precursor - acylCainMass(18, 0) + MassDiffDictionary.HydrogenMass, 40),
                    new SpectrumPeak(precursor - acylCainMass(16, 1) + MassDiffDictionary.HydrogenMass, 20),
                },
            };
            var results = new[] {
                LipidMsmsCharacterization.JudgeIfPhosphatidylcholine(scan, 0.01, precursor, 34, 1, 18, 18, 0, 0, adduct),
                LipidEieioMsmsCharacterization.JudgeIfPhosphatidylcholine(scan, 0.01, precursor, 34, 1, 18, 16, 0, 1, adduct),
                LipidOadMsmsCharacterization.JudgeIfPhosphatidylcholine(scan, 0.01, precursor, 34, 1, 18, 16, 0, 1, adduct),
            };

            foreach (var result in results)
            {
                Assert.IsNotNull(result);
                Assert.AreEqual("PC 16:1_18:0", result.LipidName);
                Assert.AreEqual("PC 34:1", result.SublevelLipidName);
                Assert.AreEqual(2, result.AnnotationLevel);
                Assert.AreEqual(15d, result.Score);
                Assert.AreEqual(34, result.TotalCarbonCount);
                Assert.AreEqual(1, result.TotalDoubleBondCount);
            }
        }
    }
}
