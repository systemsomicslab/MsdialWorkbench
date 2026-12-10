using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Lipidomics;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Annotation.Tests;

[TestClass]
public class EadLipidAnnotatorTests
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    [DataRow(DataBaseSource.OadLipid, "PC 16:0_18:1(9)")]
    [DataRow(DataBaseSource.EieioLipid, "PC 16:0/18:1(9)")]
    [DataRow(DataBaseSource.EidLipid, "PC 16:0/18:1(9)")]
    [DataRow(DataBaseSource.OadLipid, "PC 34:1")]
    public void SearchIncludesOneSpeciesLevelReference(DataBaseSource source, string seedName) {
        var lipid = FacadeLipidParser.Default.Parse(seedName);
        var adduct = AdductIon.GetAdductIon("[M+H]+");
        var seed = new MoleculeMsReference { Name = seedName, AdductType = adduct, PrecursorMz = adduct.ConvertToMz(lipid.Mass) };
        var parameter = new MsRefSearchParameterBase();
        using var database = new EadLipidDatabase(string.Empty, "generated", LipidDatabaseFormat.Dictionary, source);
        var annotator = new EadLipidAnnotator(database, "generated", 0, parameter);
        var query = new AnnotationQuery(seed, seed, [], new IonFeatureCharacter(), parameter, null);

        var references = annotator.Search((query, seed));

        var speciesReference = references.Single(reference => reference.Name == "PC 34:1");
        Assert.AreEqual(seed.PrecursorMz, speciesReference.PrecursorMz, 1e-8);
        Assert.IsTrue(speciesReference.Spectrum.Any(peak => peak.SpectrumComment.HasFlag(SpectrumComment.metaboliteclass)));
        Assert.IsFalse(speciesReference.Spectrum.Any(peak => peak.SpectrumComment.HasFlag(SpectrumComment.acylchain)));
        Assert.IsTrue(references.Any(reference => reference.Name != speciesReference.Name));
    }

    [TestMethod]
    public void SearchSkipsSpeciesLevelReferencesWhoseNamesCannotBeParsed() {
        var lipid = FacadeLipidParser.Default.Parse("PC 34:1;O2");
        Assert.IsInstanceOfType<TotalChain>(lipid.Chains);
        Assert.IsNull(FacadeLipidParser.Default.Parse(lipid.Name));

        var adduct = AdductIon.GetAdductIon("[M+H]+");
        var seed = new MoleculeMsReference { Name = "PC 34:1;O2", AdductType = adduct, PrecursorMz = adduct.ConvertToMz(lipid.Mass) };
        var parameter = new MsRefSearchParameterBase();
        using var database = new EadLipidDatabase(string.Empty, "generated", LipidDatabaseFormat.Dictionary, DataBaseSource.OadLipid);
        var annotator = new EadLipidAnnotator(database, "generated", 0, parameter);
        var query = new AnnotationQuery(seed, seed, [], new IonFeatureCharacter(), parameter, null);

        var references = annotator.Search((query, seed));

        Assert.IsFalse(references.Any(reference => reference.Name == lipid.Name));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OadScoresSpeciesLevelReferenceWithoutAcylChainPeaks(bool includeDoubleBondPeaks) {
        var lipid = FacadeLipidParser.Default.Parse("PC 16:0_18:1(9)");
        var adduct = AdductIon.GetAdductIon("[M+H]+");
        var theoretical = lipid.GenerateSpectrum(new PCOadSpectrumGenerator(), adduct);
        var scan = new MoleculeMsReference {
            Name = "PC 16:0_18:1",
            AdductType = adduct,
            PrecursorMz = theoretical.PrecursorMz,
            IonMode = adduct.IonMode,
            Spectrum = theoretical.Spectrum.Where(peak =>
                !peak.SpectrumComment.HasFlag(SpectrumComment.acylchain)
                && (includeDoubleBondPeaks || !peak.SpectrumComment.HasFlag(SpectrumComment.doublebond))).ToList(),
        };
        var parameter = new MsRefSearchParameterBase();
        using var database = new EadLipidDatabase(string.Empty, "generated", LipidDatabaseFormat.Dictionary, DataBaseSource.OadLipid);
        var annotator = new EadLipidAnnotator(database, "generated", 0, parameter);
        var query = new AnnotationQuery(scan, scan, [], new IonFeatureCharacter(), parameter, null);

        var candidates = annotator.FindCandidates((query, scan));
        var results = new MsScanMatchResultContainer();
        results.AddResults(annotator.FilterByThreshold(candidates));
        TestContext.WriteLine($"Representative: {results.Representative.Name} ({results.Representative.TotalScore:F3})");

        var speciesMatch = candidates.Single(candidate => annotator.Refer(candidate).Name == "PC 34:1");
        Assert.IsTrue(speciesMatch.IsReferenceMatched);
        Assert.AreEqual("PC 34:1", speciesMatch.Name);
        Assert.IsFalse(speciesMatch.IsLipidChainsMatch);
    }
}
