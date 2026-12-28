using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialGcMsApi.Algorithm;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace CompMs.MsdialGcMsApiTests.Algorithm;

[TestClass]
public sealed class NominalEiQueryTests
{
    [DataTestMethod]
    [DataRow(0.5f, true)]
    [DataRow(0.25f, false)]
    public void OnlyNominalReferencesAtHalfDaltonToleranceUseBinnedQuery(float tolerance, bool binQuery) {
        var parameter = new MsRefSearchParameterBase {
            Ms1Tolerance = tolerance, RtTolerance = 2f, MassRangeBegin = 50, MassRangeEnd = 350,
            IsUseTimeForAnnotationFiltering = true, IsUseTimeForAnnotationScoring = false,
        };
        var query = Scan(0, new SpectrumPeak(72.8, 40), new SpectrumPeak(73.2, 60),
            new SpectrumPeak(147.2, 40), new SpectrumPeak(205.5, 20));
        var nominal = Reference(1, new SpectrumPeak(73, 100), new SpectrumPeak(147, 40), new SpectrumPeak(206, 20));
        var fractional = Reference(2, query.Spectrum.ToArray());
        var library = new MoleculeDataBase(new[] { nominal, fractional }, "Mixed",
            DataBaseSource.Msp, SourceType.MspDB, "");
        var calculator = new CalculateMatchScore(new DataBaseItem<MoleculeDataBase>(library, []),
            parameter, RetentionType.RT, RiCompoundType.Alkanes);

        var results = calculator.CalculateMatches(query).ToDictionary(result => result.LibraryID);

        var normalized = DataAccess.GetNormalizedMSScanProperty(query, parameter);
        var normalizedBinned = Scan(0,
            new SpectrumPeak(73, normalized.Spectrum[0].Intensity + normalized.Spectrum[1].Intensity),
            new SpectrumPeak(147, normalized.Spectrum[2].Intensity),
            new SpectrumPeak(206, normalized.Spectrum[3].Intensity));
        var expectedNominal = MsScanMatching.CompareEIMSScanProperties(binQuery ? normalizedBinned : normalized, nominal, parameter);
        var expectedFractional = MsScanMatching.CompareEIMSScanProperties(normalized, fractional, parameter);
        Assert.AreEqual(expectedNominal.SquaredSimpleDotProduct, results[1].SquaredSimpleDotProduct, 1e-6f);
        Assert.AreEqual(expectedNominal.SquaredWeightedDotProduct, results[1].SquaredWeightedDotProduct, 1e-6f);
        Assert.AreEqual(expectedNominal.SquaredReverseDotProduct, results[1].SquaredReverseDotProduct, 1e-6f);
        Assert.AreEqual(expectedNominal.TotalScore, results[1].TotalScore, 1e-6f);
        Assert.AreEqual(expectedFractional.TotalScore, results[2].TotalScore, 1e-6f);
        CollectionAssert.AreEqual(new[] {72.8, 73.2, 147.2, 205.5}, query.Spectrum.Select(p => p.Mass).ToArray());
    }

    private static MSScanProperty Scan(int id, params SpectrumPeak[] peaks) => new() {
        ScanID = id, PrecursorMz = 300, ChromXs = new ChromXs(10, ChromXType.RT, ChromXUnit.Min),
        Spectrum = peaks.ToList(),
    };

    private static MoleculeMsReference Reference(int id, params SpectrumPeak[] peaks) => new() {
        ScanID = id, PrecursorMz = 300, ChromXs = new ChromXs(10, ChromXType.RT, ChromXUnit.Min),
        Spectrum = peaks.ToList(),
    };
}
