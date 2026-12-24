using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialImmsCore.Algorithm.Annotation;
using CompMs.MsdialImmsCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialImmsCore.Algorithm.Tests;

/// <summary>
/// The readers of a multi-energy AIF file take the spectrum of an annotated peak from the energy its annotation was
/// made at. IMMS did not record that energy, so a name found at one energy was shown with the spectrum of another.
/// An empty spectrum has the peak's own spectrum number at every energy, and the second MSP result then stopped the run.
/// </summary>
[TestClass]
public sealed class AnnotationProcessTests
{
    [TestMethod]
    [DataRow("msp", false)]
    [DataRow("msp", true)]
    [DataRow("text", false)]
    [DataRow("factory", false)]
    public void EachAnnotationRecordsTheEnergyItWasMadeAt(string source, bool isSpectrumNumberShared) {
        var search = new MsRefSearchParameterBase {
            Ms1Tolerance = 0.01f, Ms2Tolerance = 0.05f, MassRangeBegin = 0f, MassRangeEnd = 2000f,
            MinimumSpectrumMatch = 1, TotalScoreCutoff = 0f,
            WeightedDotProductCutOff = 0f, SimpleDotProductCutOff = 0f, ReverseDotProductCutOff = 0f, MatchedPeaksPercentageCutOff = 0f,
        };
        var parameter = new MsdialImmsParameter { MspSearchParam = search, TextDbSearchParam = search };
        var msp = new ImmsMspAnnotator(Database(SourceType.MspDB), search, TargetOmics.Metabolomics, "MspDB", 1);
        var text = new ImmsTextDBAnnotator(Database(SourceType.TextDB), search, "TextDB", 1);
        var factories = source == "factory"
            ? new IAnnotationQueryFactory<MsScanMatchResult>[] { new AnnotationQueryFactory(msp, parameter.PeakPickBaseParam, search) }
            : [];
        var peak = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { Mass = 200.1d }) { PrecursorMz = 200.1d, PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 0 } };

        foreach (var energy in new[] { 10d, 40d }) {
            var spectrum = new MSDecResult { PrecursorMz = 200.1d, RawSpectrumID = isSpectrumNumberShared ? 1 : (int)energy, Spectrum = Spectrum() };
            new AnnotationProcess().Run(
                new SingleSpectrumProvider(), [peak], [spectrum], energy, factories,
                source == "msp" ? msp : null, source == "text" ? text : null,
                new MsScanMatchResultEvaluator(search), source == "text" ? text : msp,
                parameter, 1, ReportProgress.FromLength((System.IProgress<int>?)null, 0d, 1d), CancellationToken.None);
        }

        var energies = peak.MatchResults.MatchResults.Where(result => !result.IsUnknown).Select(result => result.CollisionEnergy).OrderBy(energy => energy);
        CollectionAssert.AreEqual(new[] { 10d, 40d }, energies.ToArray());
    }

    private static MoleculeDataBase Database(SourceType source) => new(
        [new MoleculeMsReference { ScanID = 0, Name = "reference", PrecursorMz = 200.1d, AdductType = AdductIon.GetAdductIon("[M+H]+"), Spectrum = Spectrum() }],
        source.ToString(), source == SourceType.MspDB ? DataBaseSource.Msp : DataBaseSource.Text, source, "path");

    private static List<SpectrumPeak> Spectrum() => [new SpectrumPeak { Mass = 100d, Intensity = 100d }, new SpectrumPeak { Mass = 150d, Intensity = 50d }];

    private sealed class SingleSpectrumProvider : IDataProvider
    {
        private static readonly ReadOnlyCollection<RawSpectrum> Spectra =
            new List<RawSpectrum> { new() { Spectrum = [new RawPeakElement { Mz = 200.1d, Intensity = 1000d }] } }.AsReadOnly();

        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => Spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => Spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => Spectra;
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(Spectra);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(Spectra);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(Spectra);
    }
}
