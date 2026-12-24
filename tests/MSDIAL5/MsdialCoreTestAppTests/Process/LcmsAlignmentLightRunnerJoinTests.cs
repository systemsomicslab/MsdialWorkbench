#nullable enable
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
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

    /// <summary>The PeakID each master takes in light mode, -1 where none joins.</summary>
    private static int[] LightMatches(List<ChromatogramPeakFeature> masters, List<ChromatogramPeakFeature> targets) {
        var runner = (LcmsAlignmentLightRunner)RuntimeHelpers.GetUninitializedObject(typeof(LcmsAlignmentLightRunner));
        Set(runner, "_mztol", MzTol);
        Set(runner, "_rttol", RtTol);
        Set(runner, "_mzfactor", MzFactor);
        Set(runner, "_rtfactor", RtFactor);
        var method = typeof(LcmsAlignmentLightRunner).GetMethod("MatchTargetsToMaster", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("MatchTargetsToMaster not found");
        var result = Enumerable.Repeat(-1, masters.Count).ToArray();
        foreach (var match in (IEnumerable)method.Invoke(runner, [masters, targets])!) {
            var (masterIndex, target) = ((int, ChromatogramPeakFeature))match;
            result[masterIndex] = target.PeakID;
        }
        return result;
    }

    /// <summary>The PeakID each master takes from <see cref="LcmsPeakJoiner.AlignPeaksToMaster"/>, -1 where none joins.</summary>
    private static int[] FullMatches(List<ChromatogramPeakFeature> masters, List<ChromatogramPeakFeature> targets) {
        var parameter = new AlignmentBaseParameter {
            Ms1AlignmentTolerance = (float)MzTol,
            RetentionTimeAlignmentTolerance = (float)RtTol,
            Ms1AlignmentFactor = (float)MzFactor,
            RetentionTimeAlignmentFactor = (float)RtFactor,
        };
        // AlignPeaksToMaster reads neither the accessor nor the evaluator.
        var joiner = new LcmsPeakJoiner(parameter, null!, null!);
        var spots = masters.Select(_ => new AlignmentSpotProperty {
            AlignedPeakProperties = [new AlignmentChromPeakFeature { PeakID = -1 }],
        }).ToList();
        joiner.AlignPeaksToMaster(spots, masters, targets, 0);
        return spots.Select(s => s.AlignedPeakProperties[0].PeakID).ToArray();
    }

    private static void Set(object target, string field, double value) {
        var info = typeof(LcmsAlignmentLightRunner).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{field} not found");
        info.SetValue(target, value);
    }

    private static ChromatogramPeakFeature Peak(int id, double mz, double rt) {
        var peak = new ChromatogramPeakFeature {
            PeakID = id,
            PrecursorMz = mz,
            ChromXs = new ChromXs(rt, ChromXType.RT, ChromXUnit.Min),
        };
        peak.MatchResults.AddMspResult(100, MsScanMatchResultContainer.UnknownResult);
        return peak;
    }
}
