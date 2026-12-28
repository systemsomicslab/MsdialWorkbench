using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialGcMsApi.Algorithm;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialGcMsApiTests.Algorithm;

[TestClass]
public sealed class MissingRetentionAndFilteringTests
{
    private static MsRefSearchParameterBase Parameter(bool filterByTime, bool scoreByTime,
        RetentionType retention) => new() {
            MassRangeBegin = 0,
            MassRangeEnd = 2000,
            Ms1Tolerance = 0.5f,
            Ms2Tolerance = 0.5f,
            RtTolerance = retention == RetentionType.RT ? 2f : 100f,
            RiTolerance = retention == RetentionType.RI ? 20f : 100f,
            IsUseTimeForAnnotationFiltering = filterByTime,
            IsUseTimeForAnnotationScoring = scoreByTime,
            SquaredWeightedDotProductCutOff = 0.36f,
            SquaredSimpleDotProductCutOff = 0.36f,
            SquaredReverseDotProductCutOff = 0.36f,
            MatchedPeaksPercentageCutOff = 0.25f,
            TotalScoreCutoff = 0.1f,
            MinimumSpectrumMatch = 3f,
        };

    private static List<SpectrumPeak> Spectrum() => new() {
        new SpectrumPeak(73, 100),
        new SpectrumPeak(147, 60),
        new SpectrumPeak(205, 40),
        new SpectrumPeak(291, 20),
    };

    private static MoleculeMsReference Reference(int scanID, double? retention, RetentionType type) {
        var reference = new MoleculeMsReference {
            ScanID = scanID,
            Name = "Ref " + scanID,
            InChIKey = "Key " + scanID,
            PrecursorMz = 300,
            Spectrum = Spectrum(),
            ChromXs = type == RetentionType.RI
                ? new ChromXs(retention ?? -1, ChromXType.RI, ChromXUnit.None)
                : new ChromXs(retention ?? -1, ChromXType.RT, ChromXUnit.Min),
        };
        reference.TryCompactSpectrum();
        return reference;
    }

    private static CalculateMatchScore Calculator(MoleculeMsReference[] references,
        MsRefSearchParameterBase parameter, RetentionType retention,
        RiCompoundType riCompoundType = RiCompoundType.Alkanes) {
        var database = new MoleculeDataBase(references, "MissingRetention",
            DataBaseSource.Msp, SourceType.MspDB, "");
        return new CalculateMatchScore(new DataBaseItem<MoleculeDataBase>(database, []),
            parameter, retention, riCompoundType);
    }

    private static MSScanProperty Scan(RetentionType retention, double value) => new() {
        ScanID = 1,
        PrecursorMz = 300,
        ChromXs = retention == RetentionType.RI
            ? new ChromXs(value, ChromXType.RI, ChromXUnit.None)
            : new ChromXs(value, ChromXType.RT, ChromXUnit.Min),
        Spectrum = Spectrum(),
    };

    [DataTestMethod]
    [DataRow(RetentionType.RT)]
    [DataRow(RetentionType.RI)]
    public void MissingRetentionIsKeptAndDoesNotFabricateAgreement(RetentionType retention) {
        var parameter = Parameter(filterByTime: true, scoreByTime: true, retention);
        var missing = Reference(0, null, retention);
        var near = Reference(1, retention == RetentionType.RI ? 1000 : 10, retention);
        var far = Reference(2, retention == RetentionType.RI ? 9000 : 1000, retention);
        var calculator = Calculator([far, missing, near], parameter, retention);
        var scan = Scan(retention, retention == RetentionType.RI ? 1000 : 10);

        var results = calculator.CalculateMatches(scan).ToArray();
        Assert.AreEqual(2, results.Length);
        var missingResult = results.Single(result => result.LibraryID == missing.ScanID);
        var nearResult = results.Single(result => result.LibraryID == near.ScanID);
        var isRi = retention == RetentionType.RI;
        Assert.IsFalse(isRi ? missingResult.IsRiMatch : missingResult.IsRtMatch);
        Assert.AreEqual(-1f, isRi ? missingResult.RiSimilarity : missingResult.RtSimilarity);
        Assert.IsFalse(missingResult.MeasuredTerms.HasFlag(
            isRi ? MeasuredTerms.RetentionIndex : MeasuredTerms.RetentionTime));
        Assert.IsTrue(missingResult.IsSpectrumMatch);
        Assert.IsTrue(missingResult.IsReferenceMatched);
        Assert.AreEqual((float)MsScanMatching.GetIntegratedSpectraSimilarity(missingResult), missingResult.TotalScore);
        Assert.IsTrue(isRi ? nearResult.IsRiMatch : nearResult.IsRtMatch);
        Assert.IsTrue(nearResult.IsReferenceMatched);

        var references = calculator.GetCandidateReferences(scan);
        CollectionAssert.AreEqual(results.Select(result => result.LibraryID).ToArray(),
            references.Select(reference => reference.ScanID).ToArray());
    }

    [DataTestMethod]
    [DataRow(RetentionType.RT, false, 3)]
    [DataRow(RetentionType.RT, true, 2)]
    [DataRow(RetentionType.RI, false, 3)]
    [DataRow(RetentionType.RI, true, 2)]
    public void FilteringOffReturnsAllCandidatesButScoringStillControlsReferenceMatch(
        RetentionType retention, bool scoreByTime, int expectedReferenceMatched) {
        var parameter = Parameter(filterByTime: false, scoreByTime: scoreByTime, retention);
        var references = new[] {
            Reference(0, null, retention),
            Reference(1, retention == RetentionType.RI ? 1000 : 10, retention),
            Reference(2, retention == RetentionType.RI ? 9000 : 1000, retention),
        };
        var calculator = Calculator(references, parameter, retention);
        var scan = Scan(retention, retention == RetentionType.RI ? 1000 : 10);

        var results = calculator.CalculateMatches(scan).ToArray();
        Assert.AreEqual(3, results.Length);
        Assert.AreEqual(3, calculator.GetCandidateReferences(scan).Count);
        Assert.IsTrue(results.All(result => result.IsSpectrumMatch));
        Assert.AreEqual(expectedReferenceMatched, results.Count(result => result.IsReferenceMatched));
    }

    [DataTestMethod]
    [DataRow(RetentionType.RT, -1d)]
    [DataRow(RetentionType.RT, 0d)]
    [DataRow(RetentionType.RT, double.NaN)]
    [DataRow(RetentionType.RI, -1d)]
    [DataRow(RetentionType.RI, 0d)]
    [DataRow(RetentionType.RI, double.PositiveInfinity)]
    public void MissingQueryRetentionSearchesWholeLibrary(RetentionType retention, double queryValue) {
        var parameter = Parameter(filterByTime: true, scoreByTime: true, retention);
        var references = new[] {
            Reference(0, null, retention),
            Reference(1, retention == RetentionType.RI ? 1000 : 10, retention),
            Reference(2, retention == RetentionType.RI ? 9000 : 1000, retention),
        };
        var calculator = Calculator(references, parameter, retention);
        var scan = Scan(retention, queryValue);

        var results = calculator.CalculateMatches(scan).ToArray();
        Assert.AreEqual(3, results.Length);
        Assert.AreEqual(3, calculator.GetCandidateReferences(scan).Count);
        Assert.IsTrue(results.All(result => result.IsSpectrumMatch));
        Assert.IsTrue(results.All(result => !retention.Equals(RetentionType.RI)
            ? result.RtSimilarity == -1f
            : result.RiSimilarity == -1f));
        Assert.IsTrue(results.All(result => result.IsReferenceMatched));
    }

    [DataTestMethod]
    [DataRow(RetentionType.RT, -1d)]
    [DataRow(RetentionType.RT, 0d)]
    [DataRow(RetentionType.RT, -4d)]
    [DataRow(RetentionType.RT, double.NaN)]
    [DataRow(RetentionType.RT, double.PositiveInfinity)]
    [DataRow(RetentionType.RI, -1d)]
    [DataRow(RetentionType.RI, 0d)]
    [DataRow(RetentionType.RI, double.NegativeInfinity)]
    public void MissingReferenceRetentionDoesNotSetMeasuredOrMatchFlags(
        RetentionType retention, double referenceValue) {
        var parameter = Parameter(filterByTime: false, scoreByTime: true, retention);
        var reference = Reference(0, referenceValue, retention);
        var calculator = Calculator([reference], parameter, retention);
        var result = calculator.CalculateMatches(Scan(retention,
            retention == RetentionType.RI ? 1000 : 10)).Single();
        var timeTerm = retention == RetentionType.RI
            ? MeasuredTerms.RetentionIndex : MeasuredTerms.RetentionTime;
        var similarity = retention == RetentionType.RI ? result.RiSimilarity : result.RtSimilarity;
        var matched = retention == RetentionType.RI ? result.IsRiMatch : result.IsRtMatch;

        Assert.AreEqual(-1f, similarity);
        Assert.IsFalse(matched);
        Assert.IsFalse(result.MeasuredTerms.HasFlag(timeTerm));
        Assert.AreEqual((float)MsScanMatching.GetIntegratedSpectraSimilarity(result), result.TotalScore);
        Assert.IsTrue(result.IsReferenceMatched);
    }

    [TestMethod]
    public void MissingRetentionAxisObjectsAreTreatedAsMissingValues() {
        var parameter = Parameter(filterByTime: true, scoreByTime: true, RetentionType.RT);
        var reference = Reference(0, 10, RetentionType.RT);
        reference.ChromXs.RT = null!;
        var calculator = Calculator([reference], parameter, RetentionType.RT);
        var scan = Scan(RetentionType.RT, 10);
        scan.ChromXs.RT = null!;

        var result = calculator.CalculateMatches(scan).Single();
        Assert.AreEqual(-1f, result.RtSimilarity);
        Assert.IsFalse(result.IsRtMatch);
        Assert.IsFalse(result.MeasuredTerms.HasFlag(MeasuredTerms.RetentionTime));
        Assert.IsTrue(result.IsReferenceMatched);
    }

    [TestMethod]
    public void FilteringUsesStrictOpenWindowAndPreservesOnlyMissingPrefixPlusWindow() {
        var parameter = Parameter(filterByTime: true, scoreByTime: false, RetentionType.RT);
        parameter.RtTolerance = 20;
        var references = new[] {
            Reference(0, 120, RetentionType.RT),
            Reference(1, 80, RetentionType.RT),
            Reference(2, null, RetentionType.RT),
            Reference(3, 100, RetentionType.RT),
            Reference(4, 80.001, RetentionType.RT),
            Reference(5, 119.999, RetentionType.RT),
            Reference(6, 10, RetentionType.RT),
        };
        var calculator = Calculator(references, parameter, RetentionType.RT);
        var scan = Scan(RetentionType.RT, 100);
        var results = calculator.CalculateMatches(scan).ToArray();
        var ids = results.Select(result => result.LibraryID).ToArray();

        CollectionAssert.AreEqual(new[] { 2, 4, 3, 5 }, ids);
        CollectionAssert.AreEqual(ids, calculator.GetCandidateReferences(scan)
            .Select(reference => reference.ScanID).ToArray());
    }

    [DataTestMethod]
    [DataRow(RetentionType.RT)]
    [DataRow(RetentionType.RI)]
    public void MissingRetentionCandidatesAgreeForCompactAndGeneralSpectrumPaths(RetentionType retention) {
        var parameter = Parameter(filterByTime: true, scoreByTime: true, retention);
        parameter.RtTolerance = 2;
        parameter.RiTolerance = 2;
        var values = new double?[] { null, 1, 9, 100 };
        var compactReferences = values.Select((value, id) => Reference(id, value, retention)).ToArray();
        var expandedReferences = values.Select((value, id) => {
            var reference = Reference(id, value, retention);
            reference.Spectrum = Spectrum();
            return reference;
        }).ToArray();
        Assert.IsTrue(compactReferences.All(reference => reference.IsSpectrumCompact));
        Assert.IsTrue(expandedReferences.All(reference => !reference.IsSpectrumCompact));
        var compact = Calculator(compactReferences, parameter, retention);
        var general = Calculator(expandedReferences, parameter, retention);
        var scan = Scan(retention, 10);

        var compactCandidates = compact.GetCandidateReferences(scan).Select(reference => reference.ScanID).ToArray();
        var generalCandidates = general.GetCandidateReferences(scan).Select(reference => reference.ScanID).ToArray();
        CollectionAssert.AreEqual(new[] { 0, 2 }, compactCandidates);
        CollectionAssert.AreEqual(compactCandidates, generalCandidates);
        var compactResults = compact.CalculateMatches(scan).ToArray();
        var generalResults = general.CalculateMatches(scan).ToArray();
        Assert.AreEqual(compactResults.Length, generalResults.Length);
        for (var i = 0; i < compactResults.Length; i++) {
            Assert.AreEqual(compactResults[i].LibraryID, generalResults[i].LibraryID);
            Assert.AreEqual(compactResults[i].IsReferenceMatched, generalResults[i].IsReferenceMatched);
            Assert.AreEqual(compactResults[i].IsRtMatch, generalResults[i].IsRtMatch);
            Assert.AreEqual(compactResults[i].IsRiMatch, generalResults[i].IsRiMatch);
            Assert.AreEqual(compactResults[i].TotalScore, generalResults[i].TotalScore, 1e-6f);
        }
    }

    [DataTestMethod]
    [DataRow(RetentionType.RT, new double[] { 100 }, new int[0])]
    [DataRow(RetentionType.RT, new double[] { -1, 100 }, new int[] { 0 })]
    [DataRow(RetentionType.RT, new double[] { 10, 100 }, new int[0])]
    [DataRow(RetentionType.RT, new double[] { -1, 10, 100 }, new int[] { 0 })]
    [DataRow(RetentionType.RT, new double[] { -1, 49, 51 }, new int[] { 0 })]
    [DataRow(RetentionType.RT, new double[] { -1, 10, 50, 100 }, new int[] { 0, 2 })]
    [DataRow(RetentionType.RI, new double[] { 100 }, new int[0])]
    [DataRow(RetentionType.RI, new double[] { -1, 100 }, new int[] { 0 })]
    [DataRow(RetentionType.RI, new double[] { 10, 100 }, new int[0])]
    [DataRow(RetentionType.RI, new double[] { -1, 10, 100 }, new int[] { 0 })]
    [DataRow(RetentionType.RI, new double[] { -1, 49, 51 }, new int[] { 0 })]
    [DataRow(RetentionType.RI, new double[] { -1, 10, 50, 100 }, new int[] { 0, 2 })]
    public void PositiveToleranceEmptyWindowsPreserveMissingReferencesAcrossAllEntrypoints(
        RetentionType retention, double[] retentionValues, int[] expectedIds) {
        var parameter = Parameter(filterByTime: true, scoreByTime: false, retention);
        parameter.RtTolerance = 1;
        parameter.RiTolerance = 1;
        var references = retentionValues.Select((value, id) => Reference(id,
            value < 0 ? null : value, retention)).ToArray();
        var calculator = Calculator(references, parameter, retention);
        var scan = Scan(retention, 50);

        var candidates = calculator.GetCandidateReferences(scan).Select(reference => reference.ScanID).ToArray();
        var sequential = calculator.CalculateMatches(scan).Select(result => result.LibraryID).ToArray();
        CollectionAssert.AreEqual(expectedIds, candidates);
        CollectionAssert.AreEqual(expectedIds, sequential);
    }

    [TestMethod]
    public void ZeroToleranceKeepsMissingReferencesAndHasAnEmptyValidWindow() {
        var parameter = Parameter(filterByTime: true, scoreByTime: true, RetentionType.RT);
        parameter.RtTolerance = 0;
        var references = new[] {
            Reference(0, null, RetentionType.RT),
            Reference(1, 10, RetentionType.RT),
            Reference(2, 11, RetentionType.RT),
        };
        var calculator = Calculator(references, parameter, RetentionType.RT);
        var scan = Scan(RetentionType.RT, 10);

        var results = calculator.CalculateMatches(scan).ToArray();
        CollectionAssert.AreEqual(new[] { 0 }, results.Select(result => result.LibraryID).ToArray());
        CollectionAssert.AreEqual(new[] { 0 }, calculator.GetCandidateReferences(scan)
            .Select(reference => reference.ScanID).ToArray());
        Assert.IsTrue(results[0].IsReferenceMatched);
    }

    [DataTestMethod]
    [DataRow(-1f)]
    [DataRow(float.NaN)]
    public void InvalidRetentionSearchToleranceIsRejected(float tolerance) {
        var parameter = Parameter(filterByTime: true, scoreByTime: false, RetentionType.RT);
        parameter.RtTolerance = tolerance;
        var calculator = Calculator([Reference(0, 10, RetentionType.RT)], parameter, RetentionType.RT);
        var scan = Scan(RetentionType.RT, 10);

        Assert.ThrowsException<ArgumentOutOfRangeException>(() => calculator.GetCandidateReferences(scan));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => calculator.CalculateMatches(scan).ToArray());
    }

    [TestMethod]
    public void RetentionCapChangesVerdictWithoutChangingGaussianWidth() {
        var parameter = Parameter(filterByTime: false, scoreByTime: true, RetentionType.RT);
        parameter.RtTolerance = 10;
        var reference = Reference(0, 13, RetentionType.RT);
        var calculator = Calculator([reference], parameter, RetentionType.RT);
        var result = calculator.CalculateMatches(Scan(RetentionType.RT, 10)).Single();

        Assert.IsFalse(result.IsRtMatch);
        Assert.IsFalse(result.IsReferenceMatched);
        Assert.AreEqual((float)Math.Exp(-0.5 * Math.Pow(3d / 10d, 2)), result.RtSimilarity, 1e-6f);
    }

    [TestMethod]
    public void ZeroTimeToleranceUsesExactGaussianLimit() {
        var parameter = Parameter(filterByTime: false, scoreByTime: true, RetentionType.RT);
        parameter.RtTolerance = 0;
        var references = new[] {
            Reference(0, 10, RetentionType.RT),
            Reference(1, 11, RetentionType.RT),
        };
        var calculator = Calculator(references, parameter, RetentionType.RT);
        var results = calculator.CalculateMatches(Scan(RetentionType.RT, 10)).ToArray();

        Assert.AreEqual(1f, results[0].RtSimilarity);
        Assert.IsTrue(results[0].IsRtMatch);
        Assert.AreEqual(0f, results[1].RtSimilarity);
        Assert.IsFalse(results[1].IsRtMatch);
        Assert.IsFalse(results[1].IsReferenceMatched);
    }
}
