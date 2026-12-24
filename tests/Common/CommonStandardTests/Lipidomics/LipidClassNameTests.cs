using CompMs.Common.Algorithm.Scoring;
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
    public class LipidClassNameTests
    {
        [DataTestMethod]
        [DataRow(LbmClass.NATau, "NATau", "NAT", "8:0")]
        [DataRow(LbmClass.PEtOH, "PEtOH", "PEth", "8:0_8:0")]
        [DataRow(LbmClass.MLCL, "MLCL", "LCL", "12:0/12:0_12:0")]
        [DataRow(LbmClass.LDGTS, "LDGTS", "MGTS", "8:0")]
        [DataRow(LbmClass.LDGCC, "LDGCC", "MGCC", "18:1")]
        [DataRow(LbmClass.LDGTA, "LDGTA", "MGTA", "18:1")]
        [DataRow(LbmClass.PMeOH, "PMeOH", "PMe", "16:0_18:1")]
        [DataRow(LbmClass.PBtOH, "PBtOH", "PBut", "16:0_18:1")]
        [DataRow(LbmClass.BisMeLPA, "BisMeLPA", "LPA-Me2", "18:1")]
        [DataRow(LbmClass.bmPC, "bmPC", "PC-betaMe", "16:0_18:1")]
        [DataRow(LbmClass.HexCer_NS, "HexCer", "Hex-Cer", "16:1;O2/12:0")]
        [DataRow(LbmClass.HexCer_NDS, "HexCer", "Hex-Cer", "16:0;O2/12:0")]
        [DataRow(LbmClass.HexCer_AP, "HexCer", "Hex-Cer", "16:1;O3/12:0(2OH)")]
        [DataRow(LbmClass.HexCer_HS, "HexCer", "Hex-Cer", "16:1;O2/12:0;O")]
        [DataRow(LbmClass.HexCer_HDS, "HexCer", "Hex-Cer", "16:0;O2/12:0;O")]
        [DataRow(LbmClass.HexCer_EOS, "HexCer", "Hex-Cer", "12:1;O2/24:1;O2")]
        [DataRow(LbmClass.SHexCer, "SHexCer", "SHex-Cer", "24:1;O3")]
        [DataRow(LbmClass.AHexCer, "AHexCer", "AHex-Cer", "(O-12:0)12:1;O2/12:0;O")]
        [DataRow(LbmClass.ASHexCer, "ASHexCer", "ASHex-Cer", "(O-12:0)24:1;O3")]
        [DataRow(LbmClass.PE_Cer, "PE-Cer", "CerPE", "12:1;O2/12:0;O")]
        [DataRow(LbmClass.PI_Cer, "PI-Cer", "IPC", "12:1;O2/12:0;O")]
        [DataRow(LbmClass.MMPE, "MMPE", "PE-NMe", "5:0_5:0")]
        [DataRow(LbmClass.DMPE, "DMPE", "PE-NMe2", "5:0_5:0")]
        [DataRow(LbmClass.PC_d5, "PC_d5", "PC[D5]", "8:0_8:0")]
        [DataRow(LbmClass.PE_d5, "PE_d5", "PE[D5]", "8:0_8:0")]
        [DataRow(LbmClass.PG_d5, "PG_d5", "PG[D5]", "8:0_8:0")]
        [DataRow(LbmClass.PS_d5, "PS_d5", "PS[D5]", "8:0_8:0")]
        [DataRow(LbmClass.PI_d5, "PI_d5", "PI[D5]", "8:0_8:0")]
        [DataRow(LbmClass.DG_d5, "DG_d5", "DG[D5]", "16:0")]
        [DataRow(LbmClass.TG_d5, "TG_d5", "TG[D5]", "8:0_8:0_8:0")]
        [DataRow(LbmClass.SM_d9, "SM_d9", "SM[D9]", "12:1;O2/8:0")]
        [DataRow(LbmClass.CE_d7, "CE_d7", "CE[D7]", "8:0")]
        [DataRow(LbmClass.LPC_d5, "LPC_d5", "LPC[D5]", "8:0")]
        [DataRow(LbmClass.LPE_d5, "LPE_d5", "LPE[D5]", "8:0")]
        [DataRow(LbmClass.LPG_d5, "LPG_d5", "LPG[D5]", "8:0")]
        [DataRow(LbmClass.LPS_d5, "LPS_d5", "LPS[D5]", "8:0")]
        [DataRow(LbmClass.LPI_d5, "LPI_d5", "LPI[D5]", "8:0")]
        public void AnnotationAndLibraryNamesKeepTheSameClass(LbmClass lipidClass, string legacy, string display, string chains)
        {
            var result = returnAnnotationResult(legacy, lipidClass, "", 700, AdductIon.GetAdductIon("[M+H]+"),
                34, 1, 0, null, 2);

            Assert.AreEqual(lipidClass, result.LipidClass);
            Assert.AreEqual(display + " 34:1", result.SublevelLipidName);
            Assert.AreEqual(result.SublevelLipidName, result.LipidName);
            Assert.AreEqual(result.LipidName, LipidClassName.FormatAnnotation(result));
            Assert.AreEqual(legacy + " 34:1", LipidClassName.ToParserName(result.LipidName));

            var reference = new MoleculeMsReference {
                Name = legacy + " " + chains, CompoundClass = lipidClass.ToString(),
                AdductType = AdductIon.GetAdductIon("[M+H]+"),
            };
            var annotation = MsScanMatching.GetLipidNameFromReference(reference);
            StringAssert.StartsWith(annotation, display + " ");
            var displayChains = lipidClass == LbmClass.HexCer_AP ? "16:1;O3/12:0;2OH" : chains;
            StringAssert.EndsWith(annotation, display + " " + displayChains);
            Assert.AreEqual(legacy + " " + chains, reference.Name);

            reference.Name = display + " " + displayChains;
            Assert.AreEqual(annotation, MsScanMatching.GetLipidNameFromReference(reference));

            var displayClass = legacy == "HexCer" ? display + "-" + lipidClass.ToString().Substring("HexCer_".Length) : display;
            Assert.AreEqual(lipidClass, LipidomicsConverter.ConvertMsdialClassDefinitionToLbmClassEnumVS2(displayClass));
            Assert.AreEqual(LipidomicsConverter.ConvertMsdialClassDefinitionToSuperClassVS2(lipidClass.ToString()),
                LipidomicsConverter.ConvertMsdialClassDefinitionToSuperClassVS2(displayClass));
            reference.CompoundClass = displayClass;
            reference.Name = annotation;
            var parsed = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
            Assert.IsTrue(parsed.IsValidatedFormat);
            Assert.AreEqual(lipidClass, parsed.LipidClass);
            Assert.AreEqual(annotation, LipidClassName.FormatAnnotation(parsed));
            Assert.AreEqual(annotation, reference.Name);
            Assert.AreEqual(displayClass, reference.CompoundClass);
        }

        [DataTestMethod]
        [DataRow("PC[D5]", "PC_d5 34:1 | PC[D5] 16:0/18:1", "PC[D5] 34:1|PC[D5] 16:0/18:1")]
        [DataRow("PC_d5", "PC[D5] 34:1|PC_d5 16:0/18:1", "PC[D5] 34:1|PC[D5] 16:0/18:1")]
        [DataRow("LPE-N[FA]", "LPE-N (FA)34:1|LPE-N (FA 18:1)16:0", "LPE-N[FA] 34:1|LPE-N[FA 18:1] 16:0")]
        [DataRow("LPS-N", "LPS-N[FA] 34:1|LPS-N[FA 18:1] 16:0", "LPS-N[FA] 34:1|LPS-N[FA 18:1] 16:0")]
        [DataRow("Cer_NS_d7", "Cer_d7 34:1;O2|Cer 18:1;O2[D7]/16:0", "Cer 34:1;O2[D7]|Cer 18:1;O2[D7]/16:0")]
        [DataRow("Cer_AH_d9", "Cer_d9 42:1;O4|Cer_d9 18:1;O3/24:0(2OH)", "Cer 42:1;O4[D9]|Cer 18:1;O3/24:0;2OH[D9]")]
        [DataRow("ASM", "SM 58:1;O2|SM 18:1;O2/24:0(FA 16:0)", "SM 58:2;O3|SM 18:1;O2(FA16:0)/24:0")]
        [DataRow("FAHFA", "FAHFA 34:2;O|FAHFA 16:0/18:1;O", "FAHFA 34:1;O|FAHFA 16:0/18:1;O")]
        [DataRow("Hex-Cer_AP", "HexCer 42:0;O4|Hex-Cer 18:0;O3/24:0;2OH", "Hex-Cer 42:0;O4|Hex-Cer 18:0;O3/24:0;2OH")]
        public void SavedResultsParseFromEitherNotation(string ontology, string saved, string expected)
        {
            foreach (var name in new[] { saved, expected })
            {
                var parsed = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(name, ontology);
                Assert.IsTrue(parsed.IsValidatedFormat);
                Assert.AreEqual(expected, LipidClassName.FormatAnnotation(parsed));
                Assert.IsTrue(parsed.Sn1CarbonCount > 0 && parsed.Sn2CarbonCount > 0);
            }
        }

        [DataTestMethod]
        [DataRow("Cer_NS", "Cer 33:1;O2(d7)|Cer 18:1;O2/15:0(d7)")]
        [DataRow("SM", "SM 36:2;O2(d9)|SM 18:1;O2/18:1(d9)")]
        public void SplashKeepsTheLabelOnBothHalves(string ontology, string name)
        {
            var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(name, ontology);
            Assert.IsTrue(molecule.IsValidatedFormat);
            Assert.AreEqual(2, molecule.TotalOxidizedCount);
            Assert.AreEqual(name, LipidClassName.FormatAnnotation(molecule));
        }

        [DataTestMethod]
        [DataRow("no MS2: PC[D5] 34:1")]
        [DataRow("Unsettled: low score: PC_d5 34:1")]
        [DataRow("w/o MS2: PC_d5 34:1")]
        public void SavedSuggestionPrefixesAreNotPartOfTheChain(string name)
        {
            var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(name, "PC[D5]");
            Assert.AreEqual(34, molecule.TotalCarbonCount);
            Assert.AreEqual("PC[D5] 34:1", LipidClassName.FormatAnnotation(molecule));
        }

        [TestMethod]
        public void ClassAliasesDoNotGuessASubclassOrMatchPartialTokens()
        {
            foreach (var token in new[] { "Hex-Cer", "HexCer", "PC[D50]", "PE-NMe3", "NATx", null })
            {
                Assert.AreEqual(LbmClass.Undefined, LipidomicsConverter.ConvertMsdialClassDefinitionToLbmClassEnumVS2(token));
            }
        }

        [DataTestMethod]
        [DataRow(LbmClass.FAHFA, "FAHFA", 0, 0)]
        [DataRow(LbmClass.FAHFA, "FAHFA", 0, 1)]
        [DataRow(LbmClass.FAHFA, "AAHFA", 0, 1)]
        [DataRow(LbmClass.DMEDFAHFA, "DMEDFAHFA", 4, 1)]
        public void FahfaDisplaysOnlyChainDoubleBonds(LbmClass lipidClass, string header, int first, int second)
        {
            var species = $"{header} 34:{first + second};O";
            var detail = $"{header} 16:{first}/18:{second};O";
            var candidate = getFahfaMoleculeObjAsLevel2_0(header, lipidClass, 16, first, 18, second, 42);
            Assert.AreEqual(first + second + 1, candidate.TotalDoubleBondCount);
            Assert.AreEqual(species, candidate.SublevelLipidName);
            Assert.AreEqual(detail, candidate.LipidName);
            var reference = new MoleculeMsReference {
                Name = detail, CompoundClass = lipidClass.ToString(),
                AdductType = AdductIon.GetAdductIon(lipidClass == LbmClass.FAHFA ? "[M-H]-" : "[M+H]+"),
            };
            var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
            Assert.AreEqual(first + second, molecule.TotalDoubleBondCount);
            Assert.AreEqual(species + "|" + detail, MsScanMatching.GetLipidNameFromReference(reference));
        }

        [DataTestMethod]
        [DataRow(LbmClass.Cer_EOS, "Cer", "Cer")]
        [DataRow(LbmClass.HexCer_EOS, "HexCer", "Hex-Cer")]
        public void EosReferenceMatchesMsmsWithSeparateOrCombinedEster(LbmClass lipidClass, string header, string display)
        {
            var separate = getEsterceramideMoleculeObjAsLevel2_0(header, lipidClass, "d", 44, 1, 18, 1, 42);
            var combined = getEsterceramideMoleculeObjAsLevel2_1(header, lipidClass, "d", 18, 1, 44, 2, 42);
            foreach (var candidate in new[] { separate, combined }) {
                var reference = new MoleculeMsReference {
                    Name = candidate.LipidName,
                    CompoundClass = lipidClass.ToString(),
                    AdductType = AdductIon.GetAdductIon("[M-H]-"),
                };
                var expected = LipidClassName.FormatAnnotation(candidate);
                StringAssert.StartsWith(expected, display + " 62:3;O4|");
                Assert.AreEqual(expected, MsScanMatching.GetLipidNameFromReference(reference));
            }
        }

        [TestMethod]
        public void TgEstReferencesMatchMsmsWithSeparateOrCombinedEster()
        {
            const string species = "TG 68:3;O2";
            const string separate = "TG 18:1_18:1_16:0;O(FA 16:0)";
            const string combined = "TG 18:1_18:1_32:1;O2";
            var candidate = getFahfaTriacylglycerolMoleculeObjAsLevel2("TG", LbmClass.TG_EST,
                18, 1, 18, 1, 16, 0, 16, 0, 2, 42);
            Assert.AreEqual(species + "|" + separate, LipidClassName.FormatAnnotation(candidate));

            foreach (var detail in new[] { separate, combined }) {
                var reference = new MoleculeMsReference {
                    Name = detail,
                    CompoundClass = LbmClass.TG_EST.ToString(),
                    AdductType = AdductIon.GetAdductIon("[M+NH4]+"),
                };
                Assert.AreEqual(species + "|" + detail, MsScanMatching.GetLipidNameFromReference(reference));
            }
        }

        [TestMethod]
        public void AsmSpeciesMatchesForResolvedAndPartialChainsAndReferences()
        {
            const string species = "SM 54:3;O3";
            var resolved = getAsmMoleculeObjAsLevel2("SM", LbmClass.ASM, "d", 12, 1, 24, 0, 18, 1, 42);
            var partial = getAsmMoleculeObjAsLevel2_0("SM", LbmClass.ASM, "d", 36, 1, 18, 1, 42);
            Assert.AreEqual(2, resolved.TotalDoubleBondCount);
            Assert.AreEqual(species + "|SM 12:1;O2(FA18:1)/24:0", LipidClassName.FormatAnnotation(resolved));
            Assert.AreEqual(species + "|SM 36:1;O2(FA18:1)", LipidClassName.FormatAnnotation(partial));

            foreach (var candidate in new[] { resolved, partial }) {
                var reference = new MoleculeMsReference {
                    Name = candidate.LipidName,
                    CompoundClass = LbmClass.ASM.ToString(),
                    AdductType = AdductIon.GetAdductIon("[M+HCOO]-"),
                };
                Assert.AreEqual(LipidClassName.FormatAnnotation(candidate), MsScanMatching.GetLipidNameFromReference(reference));
            }
        }

        [TestMethod]
        public void AsmSpeciesIncludesEsterCarbonylWhenNoChainsAreAssigned()
        {
            var result = returnAnnotationResult("SM", LbmClass.ASM, "d", 1000, AdductIon.GetAdductIon("[M+HCOO]-"),
                58, 1, 0, new List<LipidMolecule>(), 3);
            Assert.AreEqual(1, result.AnnotationLevel);
            Assert.AreEqual(1, result.TotalDoubleBondCount);
            Assert.AreEqual("SM 58:2;O3", result.SublevelLipidName);
            Assert.AreEqual(result.SublevelLipidName, result.LipidName);
        }

        [DataTestMethod]
        [DataRow("PA 16:0_18:1;O", "PA 34:1;O|PA 16:0_18:1;O", 1)]
        [DataRow("PA 16:0/18:1;O2", "PA 34:1;O2|PA 16:0/18:1;O2", 2)]
        [DataRow("PA 34:1;O", "PA 34:1;O", 1)]
        public void OxPaReferencePreservesOxidationAndUsesPaHeader(string name, string expected, int oxygenCount)
        {
            var reference = new MoleculeMsReference {
                Name = name,
                CompoundClass = "OxPA",
                AdductType = AdductIon.GetAdductIon("[M-H]-"),
            };
            var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
            Assert.IsTrue(molecule.IsValidatedFormat);
            Assert.AreEqual(LbmClass.OxPA, molecule.LipidClass);
            Assert.AreEqual("OxPA", LipidomicsConverter.ConvertLbmClassEnumToMsdialClassDefinitionVS2(molecule.LipidClass));
            Assert.AreEqual("Glycerophospholipids", molecule.LipidCategory);
            Assert.AreEqual(oxygenCount, molecule.TotalOxidizedCount);
            Assert.AreEqual(expected, MsScanMatching.GetLipidNameFromReference(reference));
        }

        [DataTestMethod]
        [DataRow(LbmClass.CSPHex, "27:1")]
        [DataRow(LbmClass.BRSPHex, "28:2")]
        [DataRow(LbmClass.CASPHex, "28:1")]
        [DataRow(LbmClass.SISPHex, "29:1")]
        [DataRow(LbmClass.STSPHex, "29:2")]
        public void SterolPaSpeciesKeepTheSterolHeader(LbmClass lipidClass, string core)
        {
            var header = $"SG {core};O;Hex;PA";
            var species = header + " 34:1";
            foreach (var chains in new[] { "16:0_18:1", "16:0/18:1" })
            {
                var detail = header + " " + chains;
                var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(detail, lipidClass.ToString());
                Assert.AreEqual(species, molecule.SublevelLipidName);
                Assert.AreEqual(detail, molecule.LipidName);
                Assert.AreEqual(34, molecule.TotalCarbonCount);
                Assert.AreEqual(1, molecule.TotalDoubleBondCount);

                var reference = new MoleculeMsReference {
                    Name = detail, CompoundClass = lipidClass.ToString(),
                    AdductType = AdductIon.GetAdductIon("[M+NH4]+"),
                };
                Assert.AreEqual(species + "|" + detail, MsScanMatching.GetLipidNameFromReference(reference));
            }
        }

        [DataTestMethod]
        [DataRow(LbmClass.AHexBRS, "28:2")]
        [DataRow(LbmClass.AHexCAS, "28:1")]
        [DataRow(LbmClass.AHexCS, "27:1")]
        [DataRow(LbmClass.AHexSIS, "29:1")]
        [DataRow(LbmClass.AHexSTS, "29:2")]
        public void AsgNamesKeepTheSterolAndFattyAcidSeparate(LbmClass lipidClass, string core)
        {
            var legacy = $"ASG {core};O;Hex;FA 18:1";
            var display = $"ASG {core};O;Hex;FA18:1";
            var candidate = getSteroidalEtherMoleculeObj("ASG", lipidClass, core, "AHex", 18, 1);
            Assert.AreEqual(display, candidate.SublevelLipidName);
            Assert.AreEqual(display, candidate.LipidName);
            foreach (var name in new[] { legacy, display })
            {
                var reference = new MoleculeMsReference {
                    Name = name, CompoundClass = lipidClass.ToString(),
                    AdductType = AdductIon.GetAdductIon("[M+NH4]+"),
                };
                var molecule = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
                Assert.IsTrue(molecule.IsValidatedFormat);
                Assert.AreEqual(lipidClass, molecule.LipidClass);
                Assert.AreEqual(18, molecule.TotalCarbonCount);
                Assert.AreEqual(1, molecule.TotalDoubleBondCount);
                Assert.AreEqual(display, MsScanMatching.GetLipidNameFromReference(reference));
                Assert.AreEqual(name, reference.Name);
            }
        }

        [TestMethod]
        public void CeramideD7LabelsTheBaseAndPreservesTheParserMass()
        {
            const string species = "Cer 34:1;O2[D7]";
            const string detail = "Cer 18:1;O2[D7]/16:0";
            const string legacy = "Cer_d7 18:1;O2/16:0";
            var candidate = getCeramideMoleculeObjAsLevel2("Cer_d7", LbmClass.Cer_NS_d7, "d", 18, 1, 16, 0, 42);
            var adduct = AdductIon.GetAdductIon("[M+H]+");
            var result = returnAnnotationResult("Cer_d7", LbmClass.Cer_NS_d7, "d", 700, adduct,
                34, 1, 0, new List<LipidMolecule> { candidate }, 2);
            Assert.AreEqual(species, result.SublevelLipidName);
            Assert.AreEqual(detail, result.LipidName);
            var annotation = species + "|" + detail;
            Assert.AreEqual(annotation, LipidClassName.FormatAnnotation(result));
            var parser = new CeramideNsD7LipidParser();
            Assert.AreEqual(parser.Parse(legacy).Mass, parser.Parse(detail).Mass);
            Assert.AreEqual(LbmClass.Cer_NS_d7, FacadeLipidParser.Default.Parse(annotation).LipidClass);
            foreach (var name in new[] { legacy, detail })
            {
                var reference = new MoleculeMsReference { Name = name, CompoundClass = "Cer_NS_d7", AdductType = adduct };
                Assert.AreEqual(annotation, MsScanMatching.GetLipidNameFromReference(reference));
            }
        }

        [DataTestMethod]
        [DataRow(LbmClass.LDGTA, "LDGTS 18:1")]
        [DataRow(LbmClass.DGTS, "DGTS 16:0_18:1")]
        [DataRow(LbmClass.Hex2Cer, "Hex2Cer 42:1;O2")]
        [DataRow(LbmClass.Hex3Cer, "Hex3Cer 42:1;O2")]
        [DataRow(LbmClass.Cer_AH, "Cer 42:1;O4")]
        [DataRow(LbmClass.Cer_NH, "Cer 42:1;O3")]
        [DataRow(LbmClass.PC, "PC_d5 34:1")]
        [DataRow(LbmClass.PC_d5, "[D5]PC 34:1")]
        [DataRow(LbmClass.MMPE, "MMPE2 34:1")]
        public void UnrelatedNamesArePreserved(LbmClass lipidClass, string name)
        {
            Assert.AreEqual(name, LipidClassName.ToDisplayName(lipidClass, name));
        }

        [DataTestMethod]
        [DataRow(LbmClass.LNAPE, "LPE-N")]
        [DataRow(LbmClass.LNAPS, "LPS-N")]
        public void NAcylAnnotationsKeepTheSubstituentAndMainChainDistinct(LbmClass lipidClass, string header)
        {
            var species = header + "[FA] 34:1";
            var detail = header + "[FA 18:1] 16:0";
            var adduct = AdductIon.GetAdductIon("[M-H]-");
            var candidate = getNacylphospholipidMoleculeObjAsLevel2(lipidClass.ToString(), lipidClass, 16, 0, 18, 1, 42);
            Assert.AreEqual(species, candidate.SublevelLipidName);
            Assert.AreEqual(detail, candidate.LipidName);
            Assert.AreEqual(42d, candidate.Score);
            var total = returnAnnotationResult(lipidClass.ToString(), lipidClass, "", 700, adduct, 34, 1, 0, null, 2);
            Assert.AreEqual(species, total.LipidName);
            Assert.AreEqual(1, total.AnnotationLevel);

            foreach (var name in new[] { header + " (FA 18:1)16:0", detail, header + " (FA)34:1", species })
            {
                var reference = new MoleculeMsReference { Name = name, CompoundClass = lipidClass.ToString(), AdductType = adduct };
                var lipid = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
                Assert.IsTrue(lipid.IsValidatedFormat, name);
                Assert.AreEqual(lipidClass, lipid.LipidClass);
                Assert.AreEqual(34, lipid.TotalCarbonCount);
                Assert.AreEqual(1, lipid.TotalDoubleBondCount);
                if (name.Contains("18:1"))
                {
                    Assert.AreEqual("16:0", lipid.Sn1AcylChainString);
                    Assert.AreEqual("18:1", lipid.Sn2AcylChainString);
                    Assert.AreEqual(species + "|" + detail, MsScanMatching.GetLipidNameFromReference(reference));
                }
                else
                {
                    Assert.AreEqual(species, MsScanMatching.GetLipidNameFromReference(reference));
                }
                Assert.AreEqual(name, reference.Name);
            }
        }

        [DataTestMethod]
        [DataRow(LbmClass.LNAPE, "LPE-N")]
        [DataRow(LbmClass.LNAPS, "LPS-N")]
        public void ShorterNAcylChainStaysInBracketsAfterCandidateSelection(LbmClass lipidClass, string header)
        {
            var adduct = AdductIon.GetAdductIon("[M-H]-");
            var candidate = getNacylphospholipidMoleculeObjAsLevel2(lipidClass.ToString(), lipidClass, 20, 5, 16, 0, 42);
            var result = returnAnnotationResult(lipidClass.ToString(), lipidClass, "", 700, adduct, 36, 5, 0,
                new List<LipidMolecule> { candidate }, 2);

            Assert.AreEqual(lipidClass, result.LipidClass);
            Assert.AreEqual(2, result.AnnotationLevel);
            Assert.AreEqual(header + "[FA] 36:5|" + header + "[FA 16:0] 20:5", LipidClassName.FormatAnnotation(result));
            var parsed = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(result.LipidName, lipidClass.ToString());
            Assert.IsTrue(parsed.IsValidatedFormat);
            Assert.AreEqual("20:5", parsed.Sn1AcylChainString);
            Assert.AreEqual("16:0", parsed.Sn2AcylChainString);
        }

        [DataTestMethod]
        [DataRow(LbmClass.Cer_ADS, 1, ";2OH")]
        [DataRow(LbmClass.Cer_BDS, 1, ";3OH")]
        [DataRow(LbmClass.Cer_AP, 1, ";2OH")]
        [DataRow(LbmClass.Cer_AH, 1, ";2OH")]
        [DataRow(LbmClass.Cer_AS, 1, ";2OH")]
        [DataRow(LbmClass.Cer_BS, 1, ";3OH")]
        [DataRow(LbmClass.Cer_ABP, 2, ";2OH,3OH")]
        [DataRow(LbmClass.Cer_HS, 1, ";O")]
        public void HydroxylPositionsAreSeparatedFromTheAcylChain(LbmClass lipidClass, int count, string suffix)
        {
            var lipid = getCeramideoxMoleculeObjAsLevel2("Cer", lipidClass, "t", 18, 0, 24, 0, count, 42);
            Assert.AreEqual("Cer 18:0;O3/24:0" + suffix, lipid.LipidName);
            Assert.AreEqual("24:0" + suffix, lipid.Sn2AcylChainString);
            Assert.AreEqual("Cer 42:0;O" + (3 + count), lipid.SublevelLipidName);
        }

        [TestMethod]
        public void PositionedEsterUsesOxygenWithoutHydrogen()
        {
            var ester = getEsterceramideMoleculeObjAsLevel2("Cer", LbmClass.Cer_EBDS, "d", 18, 0, 26, 0, 18, 1, 42);
            Assert.AreEqual("Cer 18:0;O2/26:0;3O(FA 18:1)", ester.LipidName);
            Assert.AreEqual("Cer 62:2;O4", ester.SublevelLipidName);
            var unknown = getEsterceramideMoleculeObjAsLevel2("Cer", LbmClass.Cer_EODS, "d", 18, 0, 26, 0, 18, 1, 42);
            Assert.AreEqual("Cer 18:0;O2/26:0;O(FA 18:1)", unknown.LipidName);
            Assert.AreEqual("FA 18:0;2OH", getAlphaOxfaMoleculeObjAsLevel1("FA", LbmClass.OxFA, 18, 0, 1, 42).LipidName);
        }

        [DataTestMethod]
        [DataRow("Cer_EBDS", "Cer 18:0;O2/26:0(3OH)(FA 18:1)", "Cer 18:0;O2/26:0;3O(FA 18:1)", "Cer 62:2;O4", 1)]
        [DataRow("Cer_ABP", "Cer 18:0;O3/24:0(2OH,3OH)", "Cer 18:0;O3/24:0;2OH,3OH", "Cer 42:0;O5", 2)]
        [DataRow("HexCer_AP", "HexCer 18:0;O3/24:0(2OH)", "Hex-Cer 18:0;O3/24:0;2OH", "Hex-Cer 42:0;O4", 1)]
        [DataRow("Cer_HS", "Cer 18:1;O2/24:0;3O", "Cer 18:1;O2/24:0;3O", "Cer 42:1;O5", 3)]
        public void OxygenPositionsDoNotChangeTheComposition(string ontology, string legacy, string display, string species, int count)
        {
            foreach (var name in new[] { legacy, display })
            {
                var reference = new MoleculeMsReference { Name = name, CompoundClass = ontology, AdductType = AdductIon.GetAdductIon("[M-H]-") };
                var parsed = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
                Assert.IsTrue(parsed.IsValidatedFormat, name);
                Assert.AreEqual(count, parsed.Sn2Oxidizedount);
                Assert.AreEqual(species + "|" + display, MsScanMatching.GetLipidNameFromReference(reference));
                Assert.AreEqual(name, reference.Name);
            }
        }

        [DataTestMethod]
        [DataRow(LbmClass.Cer_AH_d9, 1, "Cer_d9 18:1;O3/24:0(2OH)", "Cer 18:1;O3/24:0;2OH[D9]", "Cer 42:1;O4[D9]")]
        [DataRow(LbmClass.Cer_NH_d9, 0, "Cer_d9 18:1;O3/24:0", "Cer 18:1;O3/24:0[D9]", "Cer 42:1;O3[D9]")]
        public void CeramideD9LabelsTheAcylChainOrSpecies(LbmClass lipidClass, int acylOxygen, string legacy, string detail, string species)
        {
            var adduct = AdductIon.GetAdductIon("[M-H]-");
            var total = returnAnnotationResult("Cer_d9", lipidClass, "t", 700, adduct, 42, 1, acylOxygen, null, 2);
            Assert.AreEqual(species, LipidClassName.FormatAnnotation(total));
            Assert.AreEqual(1, total.AnnotationLevel);
            Assert.AreEqual(lipidClass, total.LipidClass);

            foreach (var name in new[] { legacy, detail, legacy.Replace("(2OH)", ";2OH") })
            {
                var reference = new MoleculeMsReference { Name = name, CompoundClass = lipidClass.ToString(), AdductType = adduct };
                var parsed = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
                Assert.IsTrue(parsed.IsValidatedFormat);
                Assert.AreEqual(lipidClass, parsed.LipidClass);
                Assert.AreEqual(24, parsed.Sn2CarbonCount);
                Assert.AreEqual(acylOxygen, parsed.Sn2Oxidizedount);
                Assert.AreEqual(species + "|" + detail, MsScanMatching.GetLipidNameFromReference(reference));
                Assert.AreEqual(name, reference.Name);
            }
            var parsedTotal = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(species, lipidClass.ToString());
            Assert.IsTrue(parsedTotal.IsValidatedFormat);
            Assert.AreEqual(3 + acylOxygen, parsedTotal.TotalOxidizedCount);
            Assert.AreEqual(species, LipidClassName.FormatAnnotation(parsedTotal));
        }

        [DataTestMethod]
        [DataRow(LbmClass.GDCAE, "BA 24:1;O4;G", "BA 24:1;O3;G", "BA 24:1;O3;Gly", 430.29628, 414.30027)]
        [DataRow(LbmClass.GLCAE, "BA 24:1;O3;G", "BA 24:1;O2;G", "BA 24:1;O2;Gly", 414.30137, 416.31592)]
        [DataRow(LbmClass.TDCAE, "BA 24:1;O4;T", "BA 24:1;O3;T", "BA 24:1;O3;Tau", 480.27892, 464.28291)]
        [DataRow(LbmClass.TLCAE, "BA 24:1;O3;T", "BA 24:1;O2;T", "BA 24:1;O2;Tau", 464.28400, 466.29856)]
        [DataRow(LbmClass.KDCAE, "SE 24:2;O5", "SE 24:2;O5", "SE 24:2;O5", 387.254084, 371.2580718)]
        [DataRow(LbmClass.KLCAE, "SE 24:2;O4", "SE 24:2;O4", "SE 24:2;O4", 371.2591694, 373.2737222)]
        public void BileAcidConjugatesUseTheSameCoreForLibraryAndBothIonModes(
            LbmClass lipidClass, string oldLibrary, string oldAnnotation, string header, double negativeMz, double positiveMz)
        {
            Assert.AreEqual(header, LipidClassDictionary.Default.LbmItems[lipidClass].DisplayName);
            foreach (var prefix in new[] { oldLibrary, oldAnnotation, header })
            {
                var reference = new MoleculeMsReference {
                    Name = prefix + "/18:1;O", CompoundClass = lipidClass.ToString(), AdductType = AdductIon.GetAdductIon("[M-H]-"),
                };
                Assert.AreEqual(header + "/18:1;O", MsScanMatching.GetLipidNameFromReference(reference));
                Assert.AreEqual(prefix + "/18:1;O", reference.Name);
            }

            foreach (var ion in new[] { "[M-H]-", "[M+NH4]+" })
            {
                var adduct = AdductIon.GetAdductIon(ion);
                var scan = new MSScanProperty {
                    Spectrum = new List<SpectrumPeak> {
                        new SpectrumPeak(fattyacidProductIon(18, 1), 50),
                        new SpectrumPeak(ion == "[M-H]-" ? negativeMz : positiveMz, 100),
                    },
                };
                var result = lipidClass switch {
                    LbmClass.GDCAE => LipidMsmsCharacterization.JudgeIfGdcae(scan, 0.01, 700, 18, 1, adduct, 0),
                    LbmClass.GLCAE => LipidMsmsCharacterization.JudgeIfGlcae(scan, 0.01, 700, 18, 1, adduct, 0),
                    LbmClass.TDCAE => LipidMsmsCharacterization.JudgeIfTdcae(scan, 0.01, 700, 18, 1, adduct, 0),
                    LbmClass.TLCAE => LipidMsmsCharacterization.JudgeIfTlcae(scan, 0.01, 700, 18, 1, adduct, 0),
                    LbmClass.KDCAE => LipidMsmsCharacterization.JudgeIfKdcae(scan, 0.01, 700, 18, 1, adduct, 0),
                    LbmClass.KLCAE => LipidMsmsCharacterization.JudgeIfKlcae(scan, 0.01, 700, 18, 1, adduct, 0),
                    _ => throw new System.ArgumentOutOfRangeException(nameof(lipidClass)),
                };
                Assert.IsNotNull(result, ion);
                Assert.AreEqual(lipidClass, result.LipidClass);
                Assert.AreEqual(header + "/18:1", result.LipidName);
                Assert.AreEqual(result.LipidName, result.SublevelLipidName);
            }
        }

        [TestMethod]
        public void SelectedCandidateKeepsItsScoreAndLinkedChains()
        {
            var candidate = new LipidMolecule {
                LipidClass = LbmClass.AHexCer, Score = 42, AnnotationLevel = 2,
                SublevelLipidName = "AHexCer 58:1;O2", LipidName = "AHexCer (O-16:0)18:1;O2/24:0",
            };
            var result = returnAnnotationResult("AHexCer", LbmClass.AHexCer, "d", 950, AdductIon.GetAdductIon("[M+H]+"),
                58, 1, 0, new List<LipidMolecule> { new LipidMolecule { Score = 10 }, candidate }, 3);

            Assert.AreSame(candidate, result);
            Assert.AreEqual(42d, result.Score);
            Assert.AreEqual("AHex-Cer 58:1;O2", result.SublevelLipidName);
            Assert.AreEqual("AHex-Cer (O-16:0)18:1;O2/24:0", result.LipidName);
        }

        [DataTestMethod]
        [DataRow("MMPE", "MMPE 16:0_18:1", "PE-NMe 34:1|PE-NMe 16:0_18:1")]
        [DataRow("PC_d5", "PC_d5 16:0/18:1", "PC[D5] 34:1|PC[D5] 16:0/18:1")]
        [DataRow("PC_d5", "PC[D5] 16:0/18:1", "PC[D5] 34:1|PC[D5] 16:0/18:1")]
        [DataRow("NATau", "NATau 18:1", "NAT 18:1")]
        public void ReferenceRemainsUnchanged(string compoundClass, string name, string expected)
        {
            var reference = new MoleculeMsReference {
                Name = name, CompoundClass = compoundClass, AdductType = AdductIon.GetAdductIon("[M+H]+"),
            };
            Assert.AreEqual(expected, MsScanMatching.GetLipidNameFromReference(reference));
            Assert.AreEqual(expected.Substring(expected.LastIndexOf('|') + 1), MsScanMatching.GetLipidReferenceDisplayName(reference));
            Assert.AreEqual(name, reference.Name);
            Assert.AreEqual(compoundClass, reference.CompoundClass);
        }

        [DataTestMethod]
        [DataRow("LDGTS 18:1", "MGTS 18:1")]
        [DataRow("LDGTA 18:1", "MGTA 18:1")]
        [DataRow("HexCer 18:1;O2/24:0", "Hex-Cer 18:1;O2/24:0")]
        [DataRow("SHexCer 18:1;O2/18:1", "SHex-Cer 18:1;O2/18:1")]
        [DataRow("PC_d5 16:0_18:1", "PC[D5] 34:1|PC[D5] 16:0_18:1")]
        public void DisplayAndLegacyNamesResolveToTheSameEadKey(string legacy, string display)
        {
            var original = FacadeLipidParser.Default.Parse(legacy);
            var parsed = FacadeLipidParser.Default.Parse(display);
            Assert.IsNotNull(original);
            Assert.IsNotNull(parsed);
            Assert.AreEqual(original.LipidClass, parsed.LipidClass);
            Assert.AreEqual(original.Name, parsed.Name);
            Assert.AreEqual(original.Mass, parsed.Mass);
        }

        [TestMethod]
        public void LabelledPcUsesTheSamePrefixAcrossAcquisitionMethods()
        {
            const double precursor = 765.616;
            var adduct = AdductIon.GetAdductIon("[M+H]+");
            var scan = new MSScanProperty {
                Spectrum = new List<SpectrumPeak> {
                    new SpectrumPeak(184.07332, 100),
                    new SpectrumPeak(precursor - acylCainMass(18, 0) + MassDiffDictionary.HydrogenMass, 40),
                    new SpectrumPeak(precursor - acylCainMass(16, 1) + MassDiffDictionary.HydrogenMass, 20),
                },
            };
            var results = new[] {
                LipidMsmsCharacterization.JudgeIfPhosphatidylcholineD5(scan, 0.01, precursor, 34, 1, 18, 18, 0, 0, adduct),
                LipidEieioMsmsCharacterization.JudgeIfPhosphatidylcholineD5(scan, 0.01, precursor, 34, 1, 18, 16, 0, 1, adduct),
                LipidOadMsmsCharacterization.JudgeIfPhosphatidylcholineD5(scan, 0.01, precursor, 34, 1, 18, 16, 0, 1, adduct),
            };
            foreach (var result in results)
            {
                Assert.IsNotNull(result);
                Assert.AreEqual(LbmClass.PC_d5, result.LipidClass);
                Assert.AreEqual("PC[D5] 34:1", result.SublevelLipidName);
                Assert.AreEqual("PC[D5] 16:1_18:0", result.LipidName);
                Assert.AreEqual(2, result.AnnotationLevel);
                Assert.AreEqual(15d, result.Score);
            }
        }
    }
}
