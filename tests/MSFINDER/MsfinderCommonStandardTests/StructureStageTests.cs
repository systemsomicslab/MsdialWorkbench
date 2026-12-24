#nullable enable
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rfx.Riken.OsakaUniv;
using Riken.Metabolomics.StructureFinder;
using Riken.Metabolomics.StructureFinder.Fragmenter;
using Riken.Metabolomics.StructureFinder.Parser;
using Riken.Metabolomics.StructureFinder.Property;
using Riken.Metabolomics.StructureFinder.Utility;
using System.Collections.Generic;
using System.Linq;

namespace Riken.Metabolomics.MsfinderCommon.Tests;

/// <summary>
/// Structures are made one by one while they are scored, and their fragments keep atoms and bonds in a compact form.
/// Neither may show in the results.
/// </summary>
[TestClass]
public class StructureStageTests
{
    private const string Rutin = "CC1OC(OCC2OC(OC3=C(OC4=CC(O)=CC(O)=C4C3=O)C3=CC=C(O)C(O)=C3)C(O)C(O)C2O)C(O)C(O)C1O";
    private const string Phenylalanine = "NC(CC1=CC=CC=C1)C(O)=O";
    private const string Tripalmitin = "CCCCCCCCCCCCCCCC(=O)OCC(COC(=O)CCCCCCCCCCCCCCC)OC(=O)CCCCCCCCCCCCCCC";
    private const string AdenosineTriphosphate = "NC1=NC=NC2=C1N=CN2C1OC(COP(O)(=O)OP(O)(=O)OP(O)(O)=O)C(O)C1O";

    [DataTestMethod]
    [DataRow(Rutin)]
    [DataRow(Tripalmitin)]
    [DataRow(AdenosineTriphosphate)]
    public void FragmentsHaveTheAtomsAndBondsTheyWereMadeFrom(string smiles) {
        var structure = MoleculeConverter.SmilesToStructure(smiles, out _);
        var fragments = FragmentGenerator.GetFragmentCandidates(structure, 2, 50);

        Assert.IsTrue(fragments.Count > 50);
        foreach (var fragment in fragments.Where(n => n.TreeDepth > 0)) {
            // The same fragment generated alone, in dictionaries of its own, from the atom next to a cleaved bond.
            var expected = FragmentGenerator.RecFragmentGerenator(new Fragment(), fragment.CleavedAtomDictionary.Values.First(),
                fragment.CleavedBondDictionary.Values.ToList(), structure.AtomDictionary, structure.BondDictionary);

            CollectionAssert.AreEquivalent(HeavyAtoms(expected), HeavyAtoms(fragment));
            Assert.AreEqual(expected.AtomDictionary.Count, fragment.AtomDictionary.Count);
            CollectionAssert.AreEquivalent(expected.BondDictionary.Keys.Where(structure.BondDictionary.ContainsKey).ToList(),
                fragment.BondDictionary.Keys.Where(structure.BondDictionary.ContainsKey).ToList());
            Assert.AreEqual(expected.BondDictionary.Count, fragment.BondDictionary.Count);
            CollectionAssert.AreEquivalent(expected.CleavedBondDictionary.Keys, fragment.CleavedBondDictionary.Keys);
            Assert.IsTrue(fragment.AtomDictionary.All(n => n.Key == n.Value.AtomID));
            Assert.IsTrue(fragment.BondDictionary.All(n => n.Key == n.Value.BondID));
            Assert.AreEqual(fragment.AtomDictionary.Values.Sum(n => n.AtomMass), fragment.ExactMass);
            Assert.AreEqual(BondEnergyCalculator.TotalBondEnergy(fragment.CleavedBondDictionary), fragment.BondDissociationEnergy);
        }
    }

    private static List<int> HeavyAtoms(Fragment fragment) => fragment.AtomDictionary.Where(n => n.Value.AtomString != "H").Select(n => n.Key).ToList();

    [TestMethod]
    public void StructuresOfEqualScoreAreRankedInTheOrderOfTheQueries() {
        // The same structure under 40 names: all scores are equal, and 25 are reported.
        var queries = Enumerable.Range(0, 40).Select(i => Query("compound " + i, i % 8 == 3 ? "not a structure" : Phenylalanine)).ToList();
        var expected = queries.Where(n => n.Smiles == Phenylalanine).Take(25).Select(n => n.Title).ToList();

        for (int i = 0; i < 5; i++) {
            var results = Fragmenter(queries, reportNumber: 25);

            CollectionAssert.AreEqual(expected, results.Select(n => n.Title).ToList());
            Assert.AreEqual(1, results.Select(n => n.TotalScore).Distinct().Count());
        }
    }

    [TestMethod]
    public void MakingStructuresWhileScoringGivesTheResultsOfAReadyMadeList() {
        var queries = new[] { Rutin, Tripalmitin, AdenosineTriphosphate, "CCO", "OC1=CC(O)=C2C(=O)C(O)=C(OC2=C1)C1=CC=C(O)C(O)=C1" }.Select((n, i) => Query("compound " + i, n)).ToList();
        var param = CreateParameter(100);
        var databases = string.Concat(typeof(DatabaseQuery).GetProperties().Where(n => (bool)n.GetValue(param.DatabaseQuery)!).Select(n => n.Name + ";"));
        var structures = queries.Select(n => MoleculeConverter.ExistStructureQueryToStructure(n, databases, out _)).ToList();
        var expected = MainProcess.FragmenterResults(structures, new RawData(), Peaks(), Peaks(), Adduct, CreateFormulaResult(), param, null, new List<FragmentOntology>())
            .OrderByDescending(n => n.TotalScore).ToList();

        var actual = Fragmenter(queries, 100);

        CollectionAssert.AreEqual(expected.Select(Describe).ToList(), actual.Select(Describe).ToList());
        Assert.IsTrue(actual.Sum(n => n.FragmentPics.Count) > 5);
    }

    private static string Describe(Riken.Metabolomics.StructureFinder.Result.FragmenterResult n) => string.Join("|", n.Title, n.TotalScore, n.TotalHrLikelihood, n.TotalFlLikelihood, n.TotalBeLikelihood,
        string.Join(",", n.FragmentPics.Select(p => string.Join(":", p.Peak.Mz, p.MatchedFragmentInfo.Smiles, p.MatchedFragmentInfo.Formula, p.MatchedFragmentInfo.TotalLikelihood))));

    private static readonly AdductIon Adduct = AdductIonParcer.GetAdductIonBean("[M-H]-");

    private static List<Riken.Metabolomics.StructureFinder.Result.FragmenterResult> Fragmenter(List<ExistStructureQuery> queries, int reportNumber)
        => MainProcess.Fragmenter(queries, new RawData(), Peaks(), Peaks(), Adduct, CreateFormulaResult(), CreateParameter(reportNumber), null, new List<FragmentOntology>());

    private static List<Peak> Peaks() => new[] { 78.9591, 121.0295, 134.0472, 151.0037, 178.9986, 255.2330, 271.0248, 300.0276, 301.0354, 343.0459, 447.0933, 463.0882, 609.1461 }
        .Select((n, i) => new Peak { Mz = n, Intensity = 100 + i, Comment = "M" }).ToList();

    private static FormulaResult CreateFormulaResult() => new FormulaResult { Formula = FormulaStringParcer.OrganicElementsReader("C27H30O16"), TotalScore = 3 };

    private static AnalysisParamOfMsfinder CreateParameter(int reportNumber) => new AnalysisParamOfMsfinder {
        MassTolType = MassToleranceType.Da, Mass2Tolerance = 0.01, TreeDepth = 2, StructureMaximumReportNumber = reportNumber, StructureScoreCutOff = 0, StructurePredictionTimeOut = -1,
    };

    private static ExistStructureQuery Query(string title, string smiles)
        => new ExistStructureQuery(title, "INCHIKEY", "INCHIKEY", new List<int>(), new Formula(), smiles, "PubChem", 1, new DatabaseQuery());
}
