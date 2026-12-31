#nullable enable
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialLcMsApi.Algorithm.Alignment;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The Console's light-mode alignment joins each file's peaks to the master list with its own copy of the joiner. It must
/// join them as <see cref="LcmsPeakJoiner.AlignPeaksToMaster"/> does: a peak claims only the master it joins (#952).
/// </summary>
[TestClass]
public sealed class LcmsAlignmentLightRunnerJoinTests
{
    private const double MzTol = 0.01;
    private const double RtTol = 1d;
    private const double MzFactor = 1d;
    private const double RtFactor = 0.5d;

    [TestMethod]
    public void APeakCanJoinAMasterAnEarlierPeakOnlyPassedOver() {
        // The first peak lies within the m/z tolerance of both masters and joins the closer one (100.006); on its way it
        // scores the other (100.000) too. The second peak can only join the master at 100.000, with a lower score than the
        // first peak had there. That master must still take it: the first peak did not join it.
        var masters = new List<ChromatogramPeakFeature> { Peak(0, 100.000, 10), Peak(1, 100.006, 10) };
        var targets = new List<ChromatogramPeakFeature> { Peak(1, 100.005, 10), Peak(2, 99.994, 10) };

        var light = LightMatches(masters, targets);

        CollectionAssert.AreEqual(new[] { 2, 1 }, light, "master 0 takes the second peak, master 1 the first");
        CollectionAssert.AreEqual(FullMatches(masters, targets), light, "the full joiner agrees");
    }

    [TestMethod]
    public void LightAndFullJoinersAgreeOnRandomPeakLists() {
        var random = new Random(20261214);
        var disagreements = 0;
        for (var trial = 0; trial < 2000; trial++) {
            var masters = Enumerable.Range(0, random.Next(1, 30))
                .Select(i => Peak(i, 100 + random.NextDouble() * 0.05, 10 + random.NextDouble() * 3))
                .OrderBy(p => p.PrecursorMz).ThenBy(p => p.ChromXs.RT.Value)
                .ToList();
            var targets = Enumerable.Range(0, random.Next(1, 30))
                .Select(i => Peak(1000 + i, 100 + random.NextDouble() * 0.05, 10 + random.NextDouble() * 3))
                .ToList();
            if (!LightMatches(masters, targets).SequenceEqual(FullMatches(masters, targets))) {
                disagreements++;
            }
        }
        Assert.AreEqual(0, disagreements, "trials in which the light runner joined differently from LcmsPeakJoiner");
    }

    [TestMethod]
    public void LightAndFullJoinersAgreeOnRowsOpenedBesideAnother() {
        var random = new Random(20261230);
        var parameter = Parameter(0.015, 0.1, 0.5, 0.5);
        var joinedRows = 0;
        for (var trial = 0; trial < 500; trial++) {
            // A few ions, each with a side peak in some of the files, at times that move between the files.
            var ions = Enumerable.Range(0, 4).Select(_ => (Mz: 800 + random.NextDouble() * 0.03, Rt: 3 + random.NextDouble() * 0.5)).ToArray();
            var accessor = new Peaks(Enumerable.Range(0, 8).Select(_ => ions
                .SelectMany(ion => random.Next(3) == 0 ? new[] { ion, (ion.Mz, Rt: ion.Rt + 0.03 + random.NextDouble() * 0.06) } : [ion])
                .Select((peak, i) => Peak(i, peak.Mz + random.NextDouble() * 0.002, peak.Rt + random.NextDouble() * 0.05, 1000 + random.Next(9000)))
                .ToList()).ToArray());
            var files = Enumerable.Range(0, 8).Select(i => new AnalysisFileBean { AnalysisFileId = i }).ToArray();
            var joiner = new LcmsPeakJoiner(parameter, accessor, null!);

            var full = joiner.Join(files, 0, null!).Select(spot => string.Join(" ", spot.AlignedPeakProperties.Select(peak => peak.PeakID)));

            var masters = joiner.GetMasterList(files, 0, accessor, out var sideMasters).OrderBy(peak => (peak.PrecursorMz, peak.ChromXs.RT.Value)).ToList();
            var runner = Runner(0.015f, 0.1f, 0.5f, 0.5f);
            var rowOf = (int[])Method("JoinSideRows").Invoke(runner, [masters, new SideRowJoiner(masters, sideMasters, parameter), files, accessor])!;
            var light = masters.Select(_ => Enumerable.Repeat(-1, files.Length).ToArray()).ToArray();
            for (var file = 0; file < files.Length; file++) {
                foreach (var match in (IEnumerable)Method("MatchTargetsToRows").Invoke(runner, [masters, accessor.GetMSScanProperties(files[file]), rowOf])!) {
                    var (row, target) = ((int, ChromatogramPeakFeature))match;
                    Assert.AreEqual(-1, light[row][file], "one peak of a file in a row");
                    light[row][file] = target.PeakID;
                }
            }

            CollectionAssert.AreEqual(full.ToArray(), light.Where((_, i) => rowOf[i] == i).Select(row => string.Join(" ", row)).ToArray(), $"trial {trial}");
            joinedRows += rowOf.Where((row, i) => row != i).Count();
        }
        Assert.AreNotEqual(0, joinedRows, "the trials join no rows, so they test nothing");
    }

    /// <summary>The PeakID each master takes in light mode, -1 where none joins.</summary>
    private static int[] LightMatches(List<ChromatogramPeakFeature> masters, List<ChromatogramPeakFeature> targets) {
        var runner = Runner(MzTol, RtTol, MzFactor, RtFactor);
        var method = Method("MatchTargetsToMaster");
        var result = Enumerable.Repeat(-1, masters.Count).ToArray();
        foreach (var match in (IEnumerable)method.Invoke(runner, [masters, targets])!) {
            var (masterIndex, target) = ((int, ChromatogramPeakFeature))match;
            result[masterIndex] = target.PeakID;
        }
        return result;
    }

    /// <summary>The PeakID each master takes from <see cref="LcmsPeakJoiner.AlignPeaksToMaster"/>, -1 where none joins.</summary>
    private static int[] FullMatches(List<ChromatogramPeakFeature> masters, List<ChromatogramPeakFeature> targets) {
        var parameter = Parameter(MzTol, RtTol, MzFactor, RtFactor);
        // AlignPeaksToMaster reads neither the accessor nor the evaluator.
        var joiner = new LcmsPeakJoiner(parameter, null!, null!);
        var spots = masters.Select(_ => new AlignmentSpotProperty {
            AlignedPeakProperties = [new AlignmentChromPeakFeature { PeakID = -1 }],
        }).ToList();
        joiner.AlignPeaksToMaster(spots, masters, targets, 0);
        return spots.Select(s => s.AlignedPeakProperties[0].PeakID).ToArray();
    }

    private static AlignmentBaseParameter Parameter(double mzTol, double rtTol, double mzFactor, double rtFactor) => new() {
        Ms1AlignmentTolerance = (float)mzTol,
        RetentionTimeAlignmentTolerance = (float)rtTol,
        Ms1AlignmentFactor = (float)mzFactor,
        RetentionTimeAlignmentFactor = (float)rtFactor,
    };

    private static LcmsAlignmentLightRunner Runner(double mzTol, double rtTol, double mzFactor, double rtFactor) {
        var runner = (LcmsAlignmentLightRunner)RuntimeHelpers.GetUninitializedObject(typeof(LcmsAlignmentLightRunner));
        Set(runner, "_mztol", mzTol);
        Set(runner, "_rttol", rtTol);
        Set(runner, "_mzfactor", mzFactor);
        Set(runner, "_rtfactor", rtFactor);
        return runner;
    }

    private static MethodInfo Method(string name) =>
        typeof(LcmsAlignmentLightRunner).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{name} not found");

    private static void Set(object target, string field, double value) {
        var info = typeof(LcmsAlignmentLightRunner).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{field} not found");
        info.SetValue(target, value);
    }

    private static ChromatogramPeakFeature Peak(int id, double mz, double rt, double height = 0d) {
        var peak = new ChromatogramPeakFeature {
            PeakID = id,
            PrecursorMz = mz,
            ChromXs = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
            PeakHeightTop = height,
        };
        peak.MatchResults.AddMspResult(100, MsScanMatchResultContainer.UnknownResult);
        return peak;
    }

    private sealed class Peaks(List<ChromatogramPeakFeature>[] peaks) : IFeatureAccessor<ChromatogramPeakFeature>
    {
        public List<ChromatogramPeakFeature> GetMSScanProperties(AnalysisFileBean analysisFile) => peaks[analysisFile.AnalysisFileId];

        public ChromatogramPeakInfo AccumulateChromatogram(AlignmentChromPeakFeature peak, AlignmentSpotProperty spot, Ms1Spectra ms1Spectra, float ms1MassTolerance) =>
            throw new NotSupportedException();
    }
}
