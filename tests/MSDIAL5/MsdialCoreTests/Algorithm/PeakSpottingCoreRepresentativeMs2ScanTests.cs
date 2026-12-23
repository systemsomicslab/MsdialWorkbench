using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Algorithm.Tests;

/// <summary>
/// Which product-ion scan represents a peak. Every scan names the peak's own m/z as its selected ion, as an mzML file does
/// when the instrument worked out the monoisotopic m/z of an isotope it isolated. All spectra are invented.
/// </summary>
[TestClass]
public class PeakSpottingCoreRepresentativeMs2ScanTests
{
    private const double PeakMz = 300d;
    private const double IsotopeSpacing = 1.00335d;
    private const int Top = 5;

    [TestMethod]
    public void AScanOnThePeakIonIsTakenBeforeANearerOneThatLeavesItOut() {
        var actual = Link(AcquisitionType.DDA,
            Scan(1, target: PeakMz),
            Scan(6, target: PeakMz + 2 * IsotopeSpacing));

        Assert.AreEqual(1, actual.MS2RawSpectrumID);
        CollectionAssert.AreEquivalent(new[] { 1, 6, }, actual.MS2RawSpectrumID2CE.Keys, "the other scan stays linked to the peak");
    }

    [TestMethod]
    public void AScanOnThePeakIonIsTakenWhenItComesAfterTheNearerOne() {
        var actual = Link(AcquisitionType.DDA,
            Scan(4, target: PeakMz + 2 * IsotopeSpacing),
            Scan(9, target: PeakMz));

        Assert.AreEqual(9, actual.MS2RawSpectrumID);
    }

    [TestMethod]
    public void WithScansOnAnIsotopeOnlyTheNearestOfThemIsTaken() {
        var actual = Link(AcquisitionType.DDA,
            Scan(2, target: PeakMz + 2 * IsotopeSpacing),
            Scan(6, target: PeakMz + 2 * IsotopeSpacing),
            Scan(9, target: PeakMz + 2 * IsotopeSpacing));

        Assert.AreEqual(6, actual.MS2RawSpectrumID);
        Assert.AreEqual(3, actual.MS2RawSpectrumID2CE.Count);
    }

    [TestMethod]
    public void OfTwoScansOnThePeakIonTheNearestIsTaken() {
        var actual = Link(AcquisitionType.DDA,
            Scan(1, target: PeakMz),
            Scan(3, target: PeakMz),
            Scan(6, target: PeakMz + 2 * IsotopeSpacing),
            Scan(8, target: PeakMz));

        Assert.AreEqual(3, actual.MS2RawSpectrumID);
    }

    [TestMethod]
    public void OfTwoScansAtTheSameDistanceTheFirstIsTaken() {
        var actual = Link(AcquisitionType.DDA, Scan(4, target: PeakMz), Scan(6, target: PeakMz));

        Assert.AreEqual(4, actual.MS2RawSpectrumID);
    }

    [TestMethod]
    public void AScanOnAnIsotopeWhoseWindowHoldsThePeakIonIsAsGoodAsAnyOther() {
        var actual = Link(AcquisitionType.DDA,
            Scan(2, target: PeakMz),
            Scan(6, target: PeakMz + IsotopeSpacing));

        Assert.AreEqual(6, actual.MS2RawSpectrumID, "M+1 with a window of +/- 1.25 isolates the monoisotopic ion too");
    }

    [DataTestMethod]
    [DataRow(-0.004d)]
    [DataRow(0d)]
    [DataRow(0.004d)]
    public void AnIonAtTheEdgeOfTheWindowIsLeftOutWhateverTheErrorOfItsMass(double massError) {
        var actual = Link(AcquisitionType.DDA, PeakMz + massError,
            Scan(2, target: PeakMz, halfWidth: 1d),
            Scan(6, target: PeakMz + IsotopeSpacing, halfWidth: 1d));

        Assert.AreEqual(2, actual.MS2RawSpectrumID);
    }

    [DataTestMethod]
    [DataRow(0d, 1.25d, DisplayName = "the target is not recorded")]
    [DataRow(0d, 0d, DisplayName = "neither the target nor the window is recorded")]
    [DataRow(PeakMz, 0d, DisplayName = "the target is the selected ion and the width is not recorded")]
    [DataRow(PeakMz + 0.004d, 1.25d, DisplayName = "the target is the selected ion, as in the vendor formats")]
    public void WithoutAnotherIsolationTargetTheNearestScanIsTaken(double target, double halfWidth) {
        var actual = Link(AcquisitionType.DDA,
            Scan(2, target, halfWidth),
            Scan(6, target, halfWidth),
            Scan(9, target, halfWidth));

        Assert.AreEqual(6, actual.MS2RawSpectrumID);
    }

    [DataTestMethod]
    [DataRow(0.4d, 2, DisplayName = "narrow window: M+1 of a doubly charged ion leaves M out")]
    [DataRow(0.8d, 6, DisplayName = "wide window: M+1 of a doubly charged ion holds M")]
    public void ForADoublyChargedIonTheWindowDecides(double halfWidth, int expected) {
        var actual = Link(AcquisitionType.DDA,
            Scan(2, target: PeakMz, halfWidth),
            Scan(6, target: PeakMz + IsotopeSpacing / 2, halfWidth));

        Assert.AreEqual(expected, actual.MS2RawSpectrumID);
    }

    [TestMethod]
    public void AScanOfAnotherSelectedIonIsNotLinked() {
        var other = Scan(6, target: PeakMz);
        other.Precursor.SelectedIonMz = PeakMz + IsotopeSpacing;

        var actual = Link(AcquisitionType.DDA, other);

        Assert.AreEqual(-1, actual.MS2RawSpectrumID);
        Assert.AreEqual(0, actual.MS2RawSpectrumID2CE.Count);
    }

    [DataTestMethod]
    [DataRow(AcquisitionType.AIF)]
    [DataRow(AcquisitionType.SWATH)]
    public void InDataIndependentAcquisitionTheNearestScanIsTaken(AcquisitionType type) {
        var actual = Link(type,
            Scan(1, target: PeakMz),
            Scan(2, target: PeakMz, energy: 40d),
            Scan(6, target: PeakMz + 2 * IsotopeSpacing),
            Scan(9, target: PeakMz + 2 * IsotopeSpacing, energy: 40d));

        Assert.AreEqual(6, actual.MS2RawSpectrumID);
        // AIF keeps the scans that were the nearest so far of their energy, SWATH every scan.
        CollectionAssert.AreEquivalent(type == AcquisitionType.AIF ? new[] { 1, 2, 6, } : new[] { 1, 2, 6, 9, }, actual.MS2RawSpectrumID2CE.Keys);
    }

    private static ChromatogramPeakFeature Link(AcquisitionType type, params RawSpectrum[] scans) => Link(type, PeakMz, scans);

    private static ChromatogramPeakFeature Link(AcquisitionType type, double mass, params RawSpectrum[] scans) {
        var spectra = Enumerable.Range(0, 11).Select(Ms1).ToList();
        foreach (var scan in scans) {
            spectra[scan.Index] = scan;
        }
        var feature = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { Mass = mass, });
        var core = new PeakSpottingCore(new ParameterBase { IonMode = IonMode.Positive, CentroidMs2Tolerance = 0.025f, });
        core.SetMS2RawSpectrumIDs2ChromatogramPeakFeature(feature, new Provider(spectra), 0, Top, spectra.Count - 1, type);
        return feature;
    }

    private static RawSpectrum Ms1(int index) {
        return new RawSpectrum { Index = index, OriginalIndex = index, MsLevel = 1, ScanPolarity = ScanPolarity.Positive, Spectrum = [], };
    }

    private static RawSpectrum Scan(int index, double target, double halfWidth = 1.25d, double energy = 20d) {
        return new RawSpectrum
        {
            Index = index,
            OriginalIndex = index,
            MsLevel = 2,
            ScanPolarity = ScanPolarity.Positive,
            CollisionEnergy = energy,
            Precursor = new RawPrecursorIon
            {
                SelectedIonMz = PeakMz,
                IsolationTargetMz = target,
                IsolationWindowLowerOffset = halfWidth,
                IsolationWindowUpperOffset = halfWidth,
            },
            Spectrum = [new RawPeakElement { Mz = 100d, Intensity = 1000d, }],
        };
    }

    private sealed class Provider(List<RawSpectrum> spectra) : IDataProvider
    {
        private readonly ReadOnlyCollection<RawSpectrum> _spectra = spectra.AsReadOnly();

        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => LoadMsNSpectrums(1);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(LoadMs1Spectrums());
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => _spectra.Where(s => s.MsLevel == level).ToList().AsReadOnly();
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(LoadMsNSpectrums(level));
        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => _spectra;
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(_spectra);
    }
}
