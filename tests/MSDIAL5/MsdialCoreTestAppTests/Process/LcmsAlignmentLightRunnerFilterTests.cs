#nullable enable
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace MsdialCoreTestAppTests.Process;

/// <summary>
/// The Console's light-mode alignment has its own copy of the detection filters of PeakAligner and must keep the same
/// spots: also one detected in exactly the asked percentage of the files, or of the files of a class.
/// </summary>
[TestClass]
public sealed class LcmsAlignmentLightRunnerFilterTests
{
    [TestMethod]
    public void ASpotDetectedInExactlyTheAskedPercentageIsKept() {
        var wrong = new List<string>();
        foreach (var (percent, fileCount, enough) in ExactPercentages()) {
            foreach (var parameter in new[] { new MsdialLcmsParameter { PeakCountFilter = percent }, new MsdialLcmsParameter { NPercentDetectedInOneGroup = percent } }) {
                if (!Passes(parameter, enough, fileCount) || Passes(parameter, enough - 1, fileCount)) {
                    wrong.Add($"{(parameter.PeakCountFilter > 0 ? "peak count" : "one group")} {percent}% of {fileCount}");
                }
            }
        }
        Assert.AreEqual(string.Empty, string.Join(", ", wrong));
    }

    // Every whole percentage of 5, 10 and 25 files, and two that a float does not hold exactly; 5 of 6 files are 83.33333...%.
    private static IEnumerable<(float Percent, int FileCount, int Enough)> ExactPercentages() {
        return new[] { 5, 10, 25 }
            .SelectMany(fileCount => Enumerable.Range(1, 100).Select(percent => (percent, fileCount)))
            .Where(pair => pair.percent * pair.fileCount % 100 == 0)
            .Select(pair => ((float)pair.percent, pair.fileCount, pair.percent * pair.fileCount / 100))
            .Append((64.8f, 125, 81))
            .Append((83.3333333f, 6, 5));
    }

    private static bool Passes(MsdialLcmsParameter parameter, int detected, int fileCount) {
        parameter.FileID_AnalysisFileType = Enumerable.Range(0, fileCount).ToDictionary(id => id, _ => AnalysisFileType.Sample);
        var runner = RuntimeHelpers.GetUninitializedObject(typeof(LcmsAlignmentLightRunner));
        typeof(LcmsAlignmentLightRunner).GetField("_parameter", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(runner, parameter);

        var type = typeof(LcmsAlignmentLightRunner).GetNestedType("LightSpotAccumulator", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("LightSpotAccumulator not found");
        var accumulator = Activator.CreateInstance(type, new AlignmentSpotProperty(), fileCount)!;
        for (var id = 0; id < detected; id++) {
            var peak = new AlignmentChromPeakFeature {
                FileID = id,
                PeakID = id,
                PeakHeightTop = 1000d,
                ChromXsTop = new ChromXs(new RetentionTime(5.0, ChromXUnit.Min)),
                ChromXsLeft = new ChromXs(new RetentionTime(4.9, ChromXUnit.Min)),
                ChromXsRight = new ChromXs(new RetentionTime(5.1, ChromXUnit.Min)),
                PeakShape = new ChromatogramPeakShape(),
            };
            type.GetMethod("AddDetectedPeak")!.Invoke(accumulator, [peak, AnalysisFileType.Sample, "A"]);
        }

        var method = typeof(LcmsAlignmentLightRunner).GetMethod("PassesLightAlignmentFilters", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("PassesLightAlignmentFilters not found");
        return (bool)method.Invoke(runner, [accumulator, 0, new Dictionary<string, int> { ["A"] = fileCount }])!;
    }
}
