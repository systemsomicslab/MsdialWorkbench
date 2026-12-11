using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Lipidomics;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Annotation.Tests;

[TestClass]
public class EadLipidAnnotatorTests
{
    private static readonly AdductIon ProtonatedAdduct = AdductIon.GetAdductIon("[M+H]+");

    [TestMethod]
    [DataRow(DataBaseSource.OadLipid, "PC 16:0_18:1(9)")]
    [DataRow(DataBaseSource.EieioLipid, "PC 16:0/18:1(9)")]
    [DataRow(DataBaseSource.EidLipid, "PC 16:0/18:1(9)")]
    [DataRow(DataBaseSource.OadLipid, "PC 34:1")]
    public void SearchIncludesOneSpeciesLevelReference(DataBaseSource source, string seedName) {
        var lipid = FacadeLipidParser.Default.Parse(seedName);
        var references = SearchGeneratedReferences(source, seedName, lipid);

        var speciesReference = references.Single(reference => reference.Name == "PC 34:1");
        Assert.AreEqual(ProtonatedAdduct.ConvertToMz(lipid.Mass), speciesReference.PrecursorMz, 1e-8);
        Assert.IsTrue(speciesReference.Spectrum.Any(peak => peak.SpectrumComment.HasFlag(SpectrumComment.metaboliteclass)));
        Assert.IsFalse(speciesReference.Spectrum.Any(peak => peak.SpectrumComment.HasFlag(SpectrumComment.acylchain)));
        Assert.IsTrue(references.Any(reference => reference.Name != speciesReference.Name));
    }

    [TestMethod]
    public void SearchSkipsSpeciesLevelReferencesWhoseNamesCannotBeParsed() {
        const string seedName = "PC 34:1;O2";
        var lipid = FacadeLipidParser.Default.Parse(seedName);
        Assert.IsInstanceOfType<TotalChain>(lipid.Chains);
        Assert.IsNull(FacadeLipidParser.Default.Parse(lipid.Name));

        var references = SearchGeneratedReferences(DataBaseSource.OadLipid, seedName, lipid);

        Assert.IsFalse(references.Any(reference => reference.Name == lipid.Name));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OadScoresSpeciesLevelReferenceWithoutAcylChainPeaks(bool includeDoubleBondPeaks) {
        var lipid = FacadeLipidParser.Default.Parse("PC 16:0_18:1(9)");
        var theoretical = lipid.GenerateSpectrum(new PCOadSpectrumGenerator(), ProtonatedAdduct);
        var scan = new MoleculeMsReference {
            Name = "PC 16:0_18:1",
            AdductType = ProtonatedAdduct,
            PrecursorMz = theoretical.PrecursorMz,
            IonMode = ProtonatedAdduct.IonMode,
            Spectrum = theoretical.Spectrum.Where(peak =>
                !peak.SpectrumComment.HasFlag(SpectrumComment.acylchain)
                && (includeDoubleBondPeaks || !peak.SpectrumComment.HasFlag(SpectrumComment.doublebond))).ToList(),
        };
        var parameter = new MsRefSearchParameterBase();
        using var database = new EadLipidDatabase(string.Empty, "generated", LipidDatabaseFormat.Dictionary, DataBaseSource.OadLipid);
        var annotator = new EadLipidAnnotator(database, "generated", 0, parameter);
        var query = new AnnotationQuery(scan, scan, [], new IonFeatureCharacter(), parameter, null);

        var candidates = annotator.FindCandidates((query, scan));
        var speciesMatch = candidates.Single(candidate => annotator.Refer(candidate).Name == "PC 34:1");
        Assert.IsTrue(speciesMatch.IsReferenceMatched);
        Assert.AreEqual("PC 34:1", speciesMatch.Name);
        Assert.IsFalse(speciesMatch.IsLipidChainsMatch);

        if (!includeDoubleBondPeaks) {
            var results = new MsScanMatchResultContainer();
            results.AddResults(annotator.FilterByThreshold(candidates));
            Assert.AreSame(speciesMatch, results.Representative);
        }
    }

    private static List<MoleculeMsReference> SearchGeneratedReferences(DataBaseSource source, string seedName, ILipid lipid) {
        var seed = new MoleculeMsReference {
            Name = seedName,
            AdductType = ProtonatedAdduct,
            PrecursorMz = ProtonatedAdduct.ConvertToMz(lipid.Mass),
        };
        var parameter = new MsRefSearchParameterBase();
        using var database = new EadLipidDatabase(string.Empty, "generated", LipidDatabaseFormat.Dictionary, source);
        var annotator = new EadLipidAnnotator(database, "generated", 0, parameter);
        var query = new AnnotationQuery(seed, seed, [], new IonFeatureCharacter(), parameter, null);
        return annotator.Search((query, seed));
    }
}
