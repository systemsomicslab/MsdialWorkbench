using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialGcMsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialGcMsApi.Algorithm.Tests;

/// <summary>
/// Cancellation before publication leaves GC-MS annotation fields intact.
/// </summary>
[TestClass]
public class GcmsAnnotationCancellationTests
{
    private static readonly SpectrumPeak[] QueryPeaks =
    [
        new SpectrumPeak { Mass = 73.0468, Intensity = 100 },
        new SpectrumPeak { Mass = 147.0686, Intensity = 60 },
        new SpectrumPeak { Mass = 205.0874, Intensity = 40 },
        new SpectrumPeak { Mass = 291.1062, Intensity = 20 },
    ];

    [TestMethod]
    public void ACancelledTokenStopsAnnotation()
    {
        var parameter = CreateParameter(onlyReportTopHit: false);
        var msdec = CreateMsdec();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var annotation = CreateAnnotation(parameter, [CreateReference(44)]);

        Assert.ThrowsException<OperationCanceledException>(() =>
            annotation.MainProcess([msdec], new ReportProgress(null, 0d, 100d), cts.Token));
    }

    [TestMethod]
    public void CancelledAnnotationPreservesExistingDclFields()
    {
        foreach (var (hasLibrary, alignmentOnly) in new[] { (true, false), (false, false), (true, true) }) {
            var parameter = CreateParameter(onlyReportTopHit: false);
            parameter.IsIdentificationOnlyPerformedForAlignmentFile = alignmentOnly;
            var msdec = CreateMsdec();
            SetStaleDclFields(msdec);
            var previousMatch = msdec.MspBasedMatchResult;
            var previousIds = msdec.MspIDs.ToArray();
            var annotation = CreateAnnotation(parameter, hasLibrary ? [CreateReference(44)] : []);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.ThrowsException<OperationCanceledException>(() =>
                annotation.MainProcess([msdec], new ReportProgress(null, 0d, 100d), cts.Token));

            AssertDclFieldsUnchanged(msdec, previousMatch, previousIds);
        }
    }

    [TestMethod]
    public void CancellationDuringScoringDoesNotPublishPartialDclResults()
    {
        var parameter = CreateParameter(onlyReportTopHit: false);
        var msdecs = Enumerable.Range(0, 8).Select(_ => CreateMsdec()).ToArray();
        var previousMatches = new MsScanMatchResult[msdecs.Length];
        var previousIds = new int[msdecs.Length][];
        for (int i = 0; i < msdecs.Length; i++) {
            SetStaleDclFields(msdecs[i]);
            previousMatches[i] = msdecs[i].MspBasedMatchResult;
            previousIds[i] = msdecs[i].MspIDs.ToArray();
        }
        using var cts = new CancellationTokenSource();
        var progress = new ReportProgress(new CallbackProgress(_ => cts.Cancel()), 0d, 100d);

        Assert.ThrowsException<OperationCanceledException>(() =>
            CreateAnnotation(parameter, [CreateReference(45)]).MainProcess(msdecs, progress, cts.Token));

        for (int i = 0; i < msdecs.Length; i++) {
            AssertDclFieldsUnchanged(msdecs[i], previousMatches[i], previousIds[i]);
        }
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

    private static void AssertDclFieldsUnchanged(MSDecResult msdec, MsScanMatchResult previousMatch, int[] previousIds) {
        Assert.AreEqual(99, msdec.MspID);
        Assert.AreEqual(3, msdec.MspIDWhenOrdered);
        CollectionAssert.AreEqual(previousIds, msdec.MspIDs);
        Assert.AreSame(previousMatch, msdec.MspBasedMatchResult);
    }

    private sealed class CallbackProgress(Action<int> report) : IProgress<int> {
        public void Report(int value) => report(value);
    }
}
