using CompMs.App.MsdialConsole.Process;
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
using CompMs.MsdialLcImMsApi.Algorithm.Annotation;
using CompMs.MsdialLcImMsApi.DataObj;
using CompMs.MsdialLcImMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The deconvolution results of LC-IM-MS are numbered over each LC peak and its drift peaks. The Console gave them to the
/// annotation of LC-MS, which takes result i for LC peak i: the second LC peak was compared with the MS/MS of the first one's
/// drift peak, and no drift peak got a name.
/// </summary>
[TestClass]
public sealed class LcimmsAnnotationProcessTests {
    [TestMethod]
    public async Task EachDriftPeakIsAnnotatedWithItsOwnSpectrum() {
        var parameter = new MsdialLcImMsParameter { MspSearchParam = new MsRefSearchParameterBase(), };
        var storage = new MsdialLcImMsDataStorage { MsdialLcImMsParameter = parameter, DataBases = DataBaseStorage.CreateEmpty(), DataBaseMapper = new DataBaseMapper(), };
        var library = new MoleculeDataBase([Reference(0, "A", 300d), Reference(1, "B", 400d)], "DB", DataBaseSource.Msp, SourceType.MspDB, "DB");
        var annotator = new LcimmsMspAnnotator(library, parameter.MspSearchParam, TargetOmics.Metabolomics, "DB", 1);
        storage.DataBases.AddMoleculeDataBase(library, [
            new MetabolomicsAnnotatorParameterPair(annotator.Save(), new AnnotationQueryFactory(annotator, parameter.PeakPickBaseParam, parameter.MspSearchParam, ignoreIsotopicPeak: true)),
        ]);
        storage.DataBases.SetDataBaseMapper(storage.DataBaseMapper);
        var evaluator = new MsScanMatchResultEvaluator(parameter.MspSearchParam);
        // LC peak 0 with drift peak 1, LC peak 2 with drift peak 3.
        var peaks = new[] { Peak(0, 300d, Peak(1, 300d)), Peak(2, 400d, Peak(3, 400d)), };
        var results = new[] { new MSDecResult { ScanID = 0, PrecursorMz = 300d, }, Result(1, 300d), new MSDecResult { ScanID = 2, PrecursorMz = 400d, }, Result(3, 400d), };

        await LcimmsProcess.CreateAnnotationProcess(storage, evaluator)
            .RunAnnotationAsync(peaks, new MSDecResultCollection([.. results], 20d), new Provider());

        Assert.AreEqual("A, B", string.Join(", ", peaks.Select(p => p.DriftChromFeatures[0].Name)));
        Assert.AreEqual("A, B", string.Join(", ", peaks.Select(p => p.Name)));
        Assert.IsTrue(peaks.All(p => p.DriftChromFeatures[0].MatchResults.Representative.IsSpectrumMatch));
        Assert.IsTrue(peaks.All(p => p.MatchResults.Representative.IsSpectrumMatch));
    }

    private static ChromatogramPeakFeature Peak(int id, double mz, params ChromatogramPeakFeature[] driftPeaks) {
        var peak = new ChromatogramPeakFeature { MasterPeakID = id, PeakID = id, PrecursorMz = mz, Mass = mz, MSDecResultIdUsed = -1, DriftChromFeatures = [.. driftPeaks], PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 0, }, };
        peak.SetAdductType(AdductIon.GetAdductIon("[M+H]+"));
        return peak;
    }

    // The fragments follow the precursor, so the two compounds share none.
    private static List<SpectrumPeak> Fragments(double mz) => [new(mz - 180.3, 500), new(mz - 120.2, 300), new(mz - 60.1, 1000)];

    private static MSDecResult Result(int id, double mz) => new() { ScanID = id, PrecursorMz = mz, Spectrum = Fragments(mz), };

    private static MoleculeMsReference Reference(int id, string name, double mz) => new() {
        ScanID = id, Name = name, PrecursorMz = mz, AdductType = AdductIon.GetAdductIon("[M+H]+"), Spectrum = Fragments(mz),
    };

    private sealed class Provider : IDataProvider {
        private readonly ReadOnlyCollection<RawSpectrum> _spectra = new([new RawSpectrum { MsLevel = 1, Spectrum = [new() { Mz = 300, Intensity = 1000, }, new() { Mz = 400, Intensity = 1000, }], }]);

        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => _spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => _spectra;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => _spectra;
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(_spectra);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(_spectra);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(_spectra);
    }
}
