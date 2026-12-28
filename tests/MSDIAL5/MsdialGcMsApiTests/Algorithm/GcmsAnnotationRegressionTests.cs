using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace CompMs.MsdialGcMsApi.Algorithm.Tests;

/// <summary>
/// Regressions in GC-MS annotation selection, .dcl persistence and deduplication.
/// </summary>
[TestClass]
public class GcmsAnnotationRegressionTests
{
    private static readonly SpectrumPeak[] QueryPeaks =
    [
        new SpectrumPeak { Mass = 73.0468, Intensity = 100 },
        new SpectrumPeak { Mass = 147.0686, Intensity = 60 },
        new SpectrumPeak { Mass = 205.0874, Intensity = 40 },
        new SpectrumPeak { Mass = 291.1062, Intensity = 20 },
    ];

    [TestMethod]
    public void DclBestHitMatchesTheRepresentativeWhenOnlyReportTopHitIsOff()
    {
        // Candidate A has the higher TotalScore but is outside the retention window, so it is not
        // reference matched. Candidate B has a lower TotalScore but is reference matched, so
        // MsScanMatchResultContainer.Representative (ordered by ResultOrder) selects B.
        var parameter = CreateParameter(onlyReportTopHit: false);
        var msdec = CreateMsdec();
        var annotated = Annotate(parameter, CreateCompetingReferences(parameter), msdec).Single();

        var representative = annotated.MatchResults.Representative;
        var byTotalScore = annotated.MatchResults.MatchResults.OrderByDescending(r => r.TotalScore).First();
        Assert.AreNotEqual(representative.LibraryID, byTotalScore.LibraryID,
            "the scenario must distinguish ResultOrder from TotalScore");
        Assert.AreEqual(2, annotated.MatchResults.MatchResults.Count, "filtering off keeps the high-scoring entry in the candidate list");
        Assert.IsFalse(byTotalScore.IsReferenceMatched, "scoring still rejects the time mismatch");
        Assert.IsTrue(representative.IsReferenceMatched);
        Assert.AreEqual(representative.LibraryID, annotated.MSDecResult.MspBasedMatchResult.LibraryID);
        Assert.AreEqual(representative.LibraryID, annotated.MSDecResult.MspID);
        Assert.AreEqual(representative.LibraryIDWhenOrdered, annotated.MSDecResult.MspIDWhenOrdered);
        Assert.IsTrue(annotated.MSDecResult.MspBasedMatchResult.IsReferenceMatched);
        CollectionAssert.IsSubsetOf(new[] { representative.LibraryID }, annotated.MSDecResult.MspIDs);
    }

    [TestMethod]
    public void DclBestHitMatchesTheRepresentativeWhenOnlyReportTopHitIsOn()
    {
        var parameter = CreateParameter(onlyReportTopHit: true);
        var reference = CreateReference(33);
        var annotated = Annotate(parameter, [reference], CreateMsdec()).Single();

        Assert.AreEqual(annotated.MatchResults.Representative.LibraryID, annotated.MSDecResult.MspBasedMatchResult.LibraryID);
        Assert.AreEqual(annotated.MatchResults.Representative.LibraryID, annotated.MSDecResult.MspID);
    }

    [TestMethod]
    public void DclRoundTripPreservesRepresentativeAndTotalScoreOrderIdsAndSupportedScores()
    {
        var parameter = CreateParameter(onlyReportTopHit: false);
        var annotated = Annotate(parameter, CreateCompetingReferences(parameter), CreateMsdec()).Single();
        var before = annotated.MSDecResult.MspBasedMatchResult;
        var byTotalScore = annotated.MatchResults.MatchResults.OrderByDescending(result => result.TotalScore).ToArray();
        Assert.AreNotEqual(before.LibraryID, byTotalScore[0].LibraryID,
            "the fixture must distinguish the representative from the TotalScore-first candidate");
        Assert.AreEqual(2, byTotalScore.Length);
        Assert.AreEqual(annotated.MatchResults.Representative.LibraryID, annotated.MSDecResult.MspID);
        Assert.AreEqual(annotated.MatchResults.Representative.LibraryIDWhenOrdered, annotated.MSDecResult.MspIDWhenOrdered);
        CollectionAssert.AreEqual(byTotalScore.Select(result => result.LibraryID).ToArray(), annotated.MSDecResult.MspIDs);
        using var stream = new MemoryStream();

        MsdecResultsWriter.MSDecWriterVer1(stream, annotated.MSDecResult, isAnnotationInfoIncluded: true);
        stream.Position = 0;
        var restored = MsdecResultsReader.ReadMSDecResultVer1(stream, isAnnotationInfoIncluded: true);

        Assert.AreEqual(annotated.MSDecResult.MspID, restored.MspID);
        Assert.AreEqual(annotated.MSDecResult.MspIDWhenOrdered, restored.MspIDWhenOrdered);
        CollectionAssert.AreEqual(annotated.MSDecResult.MspIDs, restored.MspIDs);
        Assert.AreEqual(before.LibraryID, restored.MspBasedMatchResult.LibraryID);
        Assert.AreEqual(before.LibraryIDWhenOrdered, restored.MspBasedMatchResult.LibraryIDWhenOrdered);
        Assert.AreEqual(before.TotalScore, restored.MspBasedMatchResult.TotalScore);
        Assert.AreEqual(before.SquaredWeightedDotProduct, restored.MspBasedMatchResult.SquaredWeightedDotProduct);
        Assert.AreEqual(before.SquaredSimpleDotProduct, restored.MspBasedMatchResult.SquaredSimpleDotProduct);
        Assert.AreEqual(before.SquaredReverseDotProduct, restored.MspBasedMatchResult.SquaredReverseDotProduct);
        Assert.AreEqual(before.IsSpectrumMatch, restored.MspBasedMatchResult.IsSpectrumMatch);
        Assert.AreEqual(before.IsRtMatch, restored.MspBasedMatchResult.IsRtMatch);
    }

    [TestMethod]
    public void OnlyReportTopHitMakesTheLowerScoringDuplicatePutative()
    {
        var parameter = CreateParameter(onlyReportTopHit: true);
        parameter.MspSearchParam.TotalScoreCutoff = 0f;
        var reference = CreateReference(77);
        var lowScoringPeak = CreateMsdec();
        lowScoringPeak.Spectrum = [
            new SpectrumPeak { Mass = 73.0468, Intensity = 100 },
            new SpectrumPeak { Mass = 999, Intensity = 100 },
        ];
        var highScoringPeak = CreateMsdec();

        var annotated = CreateAnnotation(parameter, [reference])
            .MainProcess([lowScoringPeak, highScoringPeak], new ReportProgress(null, 0d, 100d));

        Assert.IsTrue(annotated[0].MatchResults.Representative.TotalScore < annotated[1].MatchResults.Representative.TotalScore,
            "the lower scoring duplicate is deliberately first in input order");
        Assert.IsTrue(annotated[0].Molecule.Name.StartsWith("Putative: ", StringComparison.Ordinal));
        Assert.AreEqual(reference.Name, annotated[1].Molecule.Name);
    }

    [TestMethod]
    public void ARerunWithoutMatchesClearsStaleDclAnnotationInfo()
    {
        var msdec = CreateMsdec();
        msdec.MspID = 99;
        msdec.MspIDWhenOrdered = 3;
        msdec.MspIDs.AddRange([99, 100]);
        msdec.MspBasedMatchResult = new MsScanMatchResult { LibraryID = 99, TotalScore = 0.99f, IsReferenceMatched = true };

        var parameter = CreateParameter(onlyReportTopHit: false);
        parameter.MspSearchParam.IsUseTimeForAnnotationFiltering = true;
        // Reference far outside the search window: nothing matches this peak.
        var far = CreateReference(55);
        far.ChromXs = new ChromXs(50d, ChromXType.RT, ChromXUnit.Min);
        Annotate(parameter, [far], msdec);

        Assert.AreEqual(-1, msdec.MspID);
        Assert.AreEqual(-1, msdec.MspIDWhenOrdered);
        Assert.AreEqual(0, msdec.MspIDs.Count);
        Assert.AreEqual(0, msdec.MspBasedMatchResult.TotalScore);
        Assert.AreEqual(-1, msdec.MspBasedMatchResult.LibraryID);
        Assert.IsFalse(msdec.MspBasedMatchResult.IsReferenceMatched);
    }

    [TestMethod]
    public void RerunClearsStaleDclFieldsWithEmptyLibrary()
    {
        var msdec = CreateMsdec();
        SetStaleDclFields(msdec);

        Annotate(CreateParameter(onlyReportTopHit: false), Array.Empty<MoleculeMsReference>(), msdec);

        AssertDclFieldsCleared(msdec);
    }

    [TestMethod]
    public void AlignmentOnlyClearsStaleDclFields()
    {
        var msdec = CreateMsdec();
        SetStaleDclFields(msdec);
        var parameter = CreateParameter(onlyReportTopHit: false);
        parameter.IsIdentificationOnlyPerformedForAlignmentFile = true;

        Annotate(parameter, [CreateReference(56)], msdec);

        AssertDclFieldsCleared(msdec);
    }

    [TestMethod]
    public void RerunWithDifferentBestHitReplacesPreviousIds()
    {
        var msdec = CreateMsdec();
        msdec.MspID = 99;
        msdec.MspIDWhenOrdered = 3;
        msdec.MspIDs.AddRange([99, 100]);
        msdec.MspBasedMatchResult = new MsScanMatchResult { LibraryID = 99, TotalScore = 0.99f };

        var parameter = CreateParameter(onlyReportTopHit: false);
        Annotate(parameter, [CreateReference(67)], msdec);

        CollectionAssert.AreEqual(new[] { 67 }, msdec.MspIDs);
        Assert.AreEqual(67, msdec.MspID);
        Assert.AreEqual(0, msdec.MspIDWhenOrdered, "the ordered index of the only reference in the library");
        Assert.AreEqual(67, msdec.MspBasedMatchResult.LibraryID);
    }

    private static MsdialGcmsParameter CreateParameter(bool onlyReportTopHit) {
        var parameter = new MsdialGcmsParameter
        {
            RetentionType = RetentionType.RT,
            OnlyReportTopHitInMspSearch = onlyReportTopHit,
        };
        parameter.MspSearchParam.Ms1Tolerance = .5f;
        parameter.MspSearchParam.Ms2Tolerance = .5f;
        parameter.MspSearchParam.RtTolerance = 1f;
        parameter.MspSearchParam.SquaredWeightedDotProductCutOff = .01f;
        parameter.MspSearchParam.SquaredSimpleDotProductCutOff = .01f;
        parameter.MspSearchParam.SquaredReverseDotProductCutOff = .01f;
        parameter.MspSearchParam.MatchedPeaksPercentageCutOff = .01f;
        parameter.MspSearchParam.MinimumSpectrumMatch = 1;
        parameter.MspSearchParam.TotalScoreCutoff = .5f;
        return parameter;
    }

    private static MoleculeMsReference[] CreateCompetingReferences(MsdialGcmsParameter parameter) {
        parameter.MspSearchParam.IsUseTimeForAnnotationScoring = true;
        parameter.MspSearchParam.IsUseTimeForAnnotationFiltering = false;
        return
        [
            new MoleculeMsReference
            {
                ScanID = 11,
                Name = "high score outside RT",
                InChIKey = "HIGHSCRORTOUTSIDE",
                ChromXs = new ChromXs(6.01d, ChromXType.RT, ChromXUnit.Min),
                Spectrum = QueryPeaks.Select(p => new SpectrumPeak { Mass = Math.Round(p.Mass, 3), Intensity = p.Intensity }).ToList(),
            },
            new MoleculeMsReference
            {
                ScanID = 22,
                Name = "matched inside RT",
                InChIKey = "MATCHEDINSIDERT",
                ChromXs = new ChromXs(5.5d, ChromXType.RT, ChromXUnit.Min),
                Spectrum =
                [
                    new SpectrumPeak { Mass = 73, Intensity = 100 },
                    new SpectrumPeak { Mass = 999, Intensity = 10 },
                ],
            },
        ];
    }

    private static MSDecResult CreateMsdec() => new MSDecResult
    {
        ScanID = 0,
        ChromXs = new ChromXs(5d, ChromXType.RT, ChromXUnit.Min),
        ModelPeakMz = 147.0686d,
        Spectrum = QueryPeaks.ToList(),
    };

    private static MoleculeMsReference CreateReference(int scanID) => new MoleculeMsReference
    {
        ScanID = scanID,
        Name = $"reference {scanID}",
        InChIKey = $"INCHIKEY{scanID}",
        ChromXs = new ChromXs(5d, ChromXType.RT, ChromXUnit.Min),
        Spectrum = QueryPeaks.Select(p => new SpectrumPeak { Mass = Math.Round(p.Mass, 3), Intensity = p.Intensity }).ToList(),
    };

    private static Annotation CreateAnnotation(MsdialGcmsParameter parameter, IReadOnlyList<MoleculeMsReference> references) {
        var database = new MoleculeDataBase(references.ToList(), "MspDB", DataBaseSource.Msp, SourceType.MspDB, "MspPath");
        var item = new DataBaseItem<MoleculeDataBase>(database, new List<IAnnotatorParameterPair<MoleculeDataBase>>());
        return new Annotation(item, parameter, numThreads: 1);
    }

    private static AnnotatedMSDecResult[] Annotate(MsdialGcmsParameter parameter, IReadOnlyList<MoleculeMsReference> references, MSDecResult msdec) {
        return CreateAnnotation(parameter, references)
            .MainProcess([msdec], new ReportProgress(null, 0d, 100d));
    }

    private static void SetStaleDclFields(MSDecResult msdec) {
        msdec.MspID = 99;
        msdec.MspIDWhenOrdered = 3;
        msdec.MspIDs.AddRange([99, 100]);
        msdec.MspBasedMatchResult = new MsScanMatchResult { LibraryID = 99, TotalScore = 0.99f, IsReferenceMatched = true };
    }

    private static void AssertDclFieldsCleared(MSDecResult msdec) {
        Assert.AreEqual(-1, msdec.MspID);
        Assert.AreEqual(-1, msdec.MspIDWhenOrdered);
        Assert.AreEqual(0, msdec.MspIDs.Count);
        Assert.AreEqual(-1, msdec.MspBasedMatchResult.LibraryID);
        Assert.AreEqual(0f, msdec.MspBasedMatchResult.TotalScore);
        Assert.IsFalse(msdec.MspBasedMatchResult.IsReferenceMatched);
    }


}
