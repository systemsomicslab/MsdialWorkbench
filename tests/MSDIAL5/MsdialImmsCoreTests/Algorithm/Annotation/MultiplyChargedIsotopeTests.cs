using CompMs.Common.Algorithm.IsotopeCalc;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.FormulaGenerator.Parser;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialImmsCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialImmsCore.Algorithm.Annotation.Tests;

/// <summary>
/// The isotopes of a multiply charged library ion are read at 1/z of the spacing. An invented compound, C40H66N8O14 as [M+2H]2+, and
/// its own spectrum: read at the spacing of a singly charged ion, its M+2 would be compared with the M+1 of the library.
/// </summary>
[TestClass]
public class MultiplyChargedIsotopeTests
{
    private const double Mz = 442.24220;

    [TestMethod]
    public void MspAnnotator() {
        var parameter = new MsRefSearchParameterBase();
        AssertOwnPattern(new ImmsMspAnnotator(Library(DataBaseSource.Msp, SourceType.MspDB), parameter, TargetOmics.Metabolomics, "DB", 0), parameter);
    }

    [TestMethod]
    public void TextAnnotator() {
        var parameter = new MsRefSearchParameterBase();
        AssertOwnPattern(new ImmsTextDBAnnotator(Library(DataBaseSource.Text, SourceType.TextDB), parameter, "DB", 0), parameter);
    }

    [DataTestMethod]
    [DataRow(false, DisplayName = "MSP")]
    [DataRow(true, DisplayName = "text")]
    public void AnnotatorsOfTheAnnotationProcess(bool isText) {
        // The Console hands these two over as annotators, not as query factories.
        var search = new MsRefSearchParameterBase { Ms1Tolerance = .01f, TotalScoreCutoff = 0f, };
        var parameter = new MsdialImmsParameter { MspSearchParam = search, TextDbSearchParam = search, };
        var msp = new ImmsMspAnnotator(Library(DataBaseSource.Msp, SourceType.MspDB), search, TargetOmics.Metabolomics, "DB", 0);
        var text = new ImmsTextDBAnnotator(Library(DataBaseSource.Text, SourceType.TextDB), search, "DB", 0);
        var peak = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { Mass = Mz, }) { PrecursorMz = Mz, PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 0, }, };

        new AnnotationProcess().Run(
            new SingleSpectrumProvider(), [peak], [new MSDecResult { PrecursorMz = Mz, RawSpectrumID = 0, }], 0d, [],
            isText ? null : msp, isText ? text : null, new MsScanMatchResultEvaluator(search), isText ? text : msp,
            parameter, 1, ReportProgress.FromLength((System.IProgress<int>)null, 0d, 1d), CancellationToken.None);

        Assert.AreEqual(1, peak.MatchResults.MatchResults.Single(result => !result.IsUnknown).IsotopeSimilarity, .01);
    }

    private static void AssertOwnPattern(IMatchResultFinder<AnnotationQuery, MsScanMatchResult> annotator, MsRefSearchParameterBase parameter) {
        var factory = new AnnotationQueryFactory(annotator, new PeakPickBaseParameter(), parameter, ignoreIsotopicPeak: false);
        var query = factory.Create(new ChromatogramPeakFeature { PrecursorMz = Mz, }, new MSScanProperty { PrecursorMz = Mz, }, Spectrum(), new IonFeatureCharacter(), parameter);

        Assert.AreEqual(1, query.FindCandidates().Single().IsotopeSimilarity, .01);
    }

    private static MoleculeDataBase Library(DataBaseSource source, SourceType type) {
        var formula = FormulaStringParcer.OrganicElementsReader("C40H66N8O14");
        var adduct = AdductIon.GetAdductIon("[M+2H]2+");
        var reference = new MoleculeMsReference {
            Name = "A", PrecursorMz = Mz, Formula = formula, AdductType = adduct, IsotopicPeaks = LibraryIsotopicPeaks.Create(formula, adduct),
        };
        return new MoleculeDataBase([reference], "DB", source, type, "DB");
    }

    private static RawPeakElement[] Spectrum() {
        var step = MassDiffDictionary.C13_C12 / 2;
        return [
            new() { Mz = Mz, Intensity = 10000, }, new() { Mz = Mz + step, Intensity = 4750, }, new() { Mz = Mz + 2 * step, Intensity = 1392, },
            new() { Mz = Mz + 3 * step, Intensity = 304, }, new() { Mz = Mz + 4 * step, Intensity = 54, },
        ];
    }

    private sealed class SingleSpectrumProvider : IDataProvider
    {
        private static readonly ReadOnlyCollection<RawSpectrum> Spectra = new List<RawSpectrum> { new() { Spectrum = Spectrum(), } }.AsReadOnly();

        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => Spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => Spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => Spectra;
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(Spectra);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(Spectra);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(Spectra);
    }
}
