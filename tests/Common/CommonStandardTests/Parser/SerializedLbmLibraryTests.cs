using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.Common.MessagePack;
using CompMs.Common.Query;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.Common.Parser.Tests;

[TestClass]
public class SerializedLbmLibraryTests
{
    /// <summary>The records are checked before they are made; the result is that of making all records and checking them then.</summary>
    [DataTestMethod]
    [DataRow(IonMode.Positive, SolventType.CH3COONH4)]
    [DataRow(IonMode.Negative, SolventType.CH3COONH4)]
    [DataRow(IonMode.Negative, SolventType.HCOONH4)]
    [DataRow(IonMode.Negative, SolventType.NH4HCO3)]
    public void SelectedRecordsAreThoseOfTheWholeLibrary(IonMode ionMode, SolventType solventType) {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".lbm2");
        try {
            MoleculeMsRefMethods.SaveMspToFile(Records().ToList(), path);
            var queries = new List<LbmQuery> {
                Query(LbmClass.PC, "[M+H]+", true), Query(LbmClass.PC, "[M+Na]+", false), Query(LbmClass.PE, "[M+H]+", true),
                Query(LbmClass.PC, "[M+CH3COO]-", true), Query(LbmClass.PC, "[M+HCOO]-", true), Query(LbmClass.PC, "[M+HCO3]-", true), Query(LbmClass.PE, "[M-H]-", true),
            };
            var names = new HashSet<string>(queries.Where(q => q.IsSelected).Select(q => q.LbmClass + "_" + q.AdductType.AdductIonName));
            var expected = MspFileParser.ReadSerializedMspObject(path).Where(r => MspFileParser.queryCheck(r, names, ionMode, solventType, CollisionType.CID)).ToList();
            for (int i = 0; i < expected.Count; i++) {
                expected[i].ScanID = i;
            }
            Assert.IsTrue(expected.Count > 4096, "The test needs more records than one thread takes at once.");
            Assert.IsTrue(expected.Any(r => r.CompoundClass == "Others"));

            foreach (var (compactSpectra, numThreads) in new[] { (false, 1), (true, 1), (false, 4), (true, 4) }) {
                var actual = MspFileParser.ReadSerializedLbmLibrary(path, queries, ionMode, solventType, CollisionType.CID, compactSpectra, numThreads);
                Assert.AreEqual(expected.Count, actual.Count);
                for (int i = 0; i < expected.Count; i++) {
                    Assert.AreEqual(compactSpectra && expected[i].Spectrum.Count > 0 && expected[i].Spectrum[0].Comment is null, actual[i].IsSpectrumCompact);
                    CollectionAssert.AreEqual(MessagePackSerializer.Serialize(expected[i]), MessagePackSerializer.Serialize(actual[i].CreateSerializationCopy()));
                }
            }
        }
        finally {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void NoSelectedClassGivesNoRecords() {
        var queries = new List<LbmQuery> { Query(LbmClass.PC, "[M+H]+", false), };
        Assert.AreEqual(0, MspFileParser.ReadSerializedLbmLibrary("no file is read", queries, IonMode.Positive, SolventType.HCOONH4, CollisionType.CID).Count);
    }

    private static LbmQuery Query(LbmClass lbmClass, string adduct, bool isSelected) {
        var adductIon = AdductIon.GetAdductIon(adduct);
        return new LbmQuery { LbmClass = lbmClass, AdductType = adductIon, IonMode = adductIon.IonMode, IsSelected = isSelected, };
    }

    private static IEnumerable<MoleculeMsReference> Records() {
        var adducts = new[] { "[M+H]+", "[M+Na]+", "[M+CH3COO]-", "[M+Hac-H]-", "[M+HCOO]-", "[M+HCO3]-", "[M-H]-", }.Select(AdductIon.GetAdductIon).ToArray();
        var classes = new[] { "PC", "PE", "PS", "Others", "Unknown", "SPLASH", };
        for (int i = 0; i < 42 * 700; i++) {
            var adduct = adducts[i % adducts.Length];
            yield return new MoleculeMsReference {
                ScanID = i, Name = $"Record {i}", PrecursorMz = 400 + i * 0.01, IonMode = adduct.IonMode, AdductType = adduct,
                CompoundClass = classes[i / adducts.Length % classes.Length],
                Formula = FormulaStringParcer.OrganicElementsReader($"C{30 + i % 20}H{60 + i % 40}NO8P"),
                IsotopicPeaks = new List<IsotopicPeak> { new IsotopicPeak { RelativeAbundance = 100, }, new IsotopicPeak { RelativeAbundance = 1, }, },
                Spectrum = Enumerable.Range(0, i % 5).Select(j => new SpectrumPeak(100 + j, 10 + j) { Comment = i % 11 == 0 ? "a comment" : null, }).ToList(),
            };
        }
    }
}
