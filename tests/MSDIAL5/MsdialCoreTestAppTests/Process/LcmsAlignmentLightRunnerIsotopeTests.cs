#nullable enable
using CompMs.App.MsdialConsole.Process;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Parser;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialLcmsApi.Parameter;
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
/// The light mode holds one peak of a row, so it counts the isotopes of the rows while it reads the files. It must remove the
/// same rows as <see cref="LcmsAlignmentRefiner"/>, and record them in the same way.
/// </summary>
[TestClass]
public sealed class LcmsAlignmentLightRunnerIsotopeTests
{
    private const int Files = 4;
    private const double Mz = 874.79, M2 = 2.00671;

    [TestMethod]
    public void TheLightModeRemovesTheRowsOfIsotopesThatOneFileNamed() {
        var (light, lightRemoved) = Light(Rows());
        var (full, fullRemoved) = Full(Rows());

        CollectionAssert.AreEqual(new[] { "Unknown", "TG 52:1" }, light);
        CollectionAssert.AreEqual(full, light);
        CollectionAssert.AreEqual(new[] { "TG 52:1 M + 2 of peak 0 in file 2, height 90000000" }, lightRemoved);
        CollectionAssert.AreEqual(fullRemoved, lightRemoved);
    }

    // The ion, its M + 2 in a row that file 0 names, and the ion of that name at another time.
    private static List<List<AlignmentChromPeakFeature>> Rows() => [
        Enumerable.Range(0, Files).Select(file => Peak(file, 0, Mz, 5.26, 4e8)).ToList(),
        [Peak(0, 1, Mz + M2, 5.26, 1e6, name: "TG 52:1"), Peak(1, 1, Mz + M2, 5.26, 8e7, 2), Peak(2, 1, Mz + M2, 5.26, 9e7, 2), Peak(3, 1, Mz + M2, 5.26, 8e7, 2)],
        Enumerable.Range(0, Files).Select(file => Peak(file, 2, Mz + M2, 5.64, 2e7, name: "TG 52:1")).ToList(),
    ];

    private static (string[] Kept, string[] Removed) Light(List<List<AlignmentChromPeakFeature>> rows) {
        var type = typeof(LcmsAlignmentLightRunner).GetNestedType("LightSpotAccumulator", BindingFlags.NonPublic)!;
        var accumulators = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        var spots = new List<AlignmentSpotProperty>();
        foreach (var row in rows) {
            var spot = new AlignmentSpotProperty { MasterAlignmentID = spots.Count, AlignmentID = spots.Count };
            var accumulator = Activator.CreateInstance(type, spot, Files)!;
            foreach (var peak in row) {
                type.GetMethod("AddDetectedPeak")!.Invoke(accumulator, [peak, AnalysisFileType.Sample, "A"]);
            }
            type.GetMethod("ApplySpotSummary")!.Invoke(accumulator, []);
            spots.Add(spot);
            accumulators.Add(accumulator);
        }
        var finder = new IsotopeRowFinder(Parameter.CentroidMs1Tolerance, IupacResourceParser.GetIUPACDatabase());
        for (var file = 0; file < Files; file++) {
            finder.AddFile(rows.Select((row, i) => (spots[i], row[file])).ToList());
        }

        var runner = (LcmsAlignmentLightRunner)RuntimeHelpers.GetUninitializedObject(typeof(LcmsAlignmentLightRunner));
        Set(runner, "_parameter", Parameter);
        Set(runner, "_evaluator", Evaluator);
        var removed = (IList)Activator.CreateInstance(accumulators.GetType())!;
        var kept = Method("RemoveSpotsOfMostlyIsotopes").Invoke(runner, [accumulators, finder, removed]);
        kept = Method("RefineLightSpots").Invoke(runner, [kept, removed]);

        AlignmentSpotProperty Spot(object accumulator) => (AlignmentSpotProperty)type.GetProperty("Spot")!.GetValue(accumulator)!;
        AlignmentChromPeakFeature Representative(object accumulator) => (AlignmentChromPeakFeature)type.GetProperty("RepresentativePeak")!.GetValue(accumulator)!;
        return (Names(((IEnumerable)kept!).Cast<object>().Select(Spot)),
            removed.Cast<object>().Select(acc => Text(new RemovedIsotopeSpot(Spot(acc), Representative(acc), null))).ToArray());
    }

    private static (string[] Kept, string[] Removed) Full(List<List<AlignmentChromPeakFeature>> rows) {
        var spots = rows.Select((row, i) => {
            var spot = new AlignmentSpotProperty {
                MasterAlignmentID = i, AlignmentID = i, AlignedPeakProperties = row, AlignmentDriftSpotFeatures = [],
                FeatureFilterStatus = new FeatureFilterStatus(),
            };
            DataObjConverter.SetRepresentativeProperty(spot);
            return spot;
        }).ToList();
        var refiner = new LcmsAlignmentRefiner(Parameter, IupacResourceParser.GetIUPACDatabase(), Evaluator, null);
        return (Names(refiner.Refine(spots).Item1), refiner.RemovedIsotopeSpots!.Select(Text).ToArray());
    }

    private static string[] Names(IEnumerable<AlignmentSpotProperty> spots) => spots.OrderBy(spot => spot.MassCenter).Select(spot => string.IsNullOrEmpty(spot.Name) ? "Unknown" : spot.Name).ToArray();

    private static string Text(RemovedIsotopeSpot spot) =>
        $"{spot.Name} M + {spot.IsotopeWeightNumber} of peak {spot.IsotopeParentPeakID} in file {spot.RepresentativeFileID}, height {spot.RepresentativeHeight}";

    private static readonly IMatchResultEvaluator<MsScanMatchResult> Evaluator = new MsScanMatchResultEvaluator(null);

    private static readonly MsdialLcmsParameter Parameter = new() {
        FileID_AnalysisFileType = Enumerable.Range(0, Files).ToDictionary(file => file, _ => AnalysisFileType.Sample),
        FileID_ClassName = Enumerable.Range(0, Files).ToDictionary(file => file, _ => "A"),
        RetentionTimeAlignmentTolerance = 0.05f, Ms1AlignmentTolerance = 0.015f, CentroidMs1Tolerance = 0.01f,
    };

    private static MethodInfo Method(string name) =>
        typeof(LcmsAlignmentLightRunner).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{name} not found");

    private static void Set(object target, string field, object value) {
        var info = typeof(LcmsAlignmentLightRunner).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{field} not found");
        info.SetValue(target, value);
    }

    private static AlignmentChromPeakFeature Peak(int file, int id, double mz, double rt, double height, int isotope = 0, string? name = null) {
        var peak = new AlignmentChromPeakFeature {
            FileID = file, PeakID = id, MasterPeakID = id, FileName = $"file{file}", Mass = mz, PeakHeightTop = height, Name = name ?? string.Empty,
            ChromXsTop = new ChromXs(new RetentionTime(rt, ChromXUnit.Min)),
            ChromXsLeft = new ChromXs(new RetentionTime(rt - 0.05, ChromXUnit.Min)),
            ChromXsRight = new ChromXs(new RetentionTime(rt + 0.05, ChromXUnit.Min)),
            PeakShape = new ChromatogramPeakShape(),
            PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = isotope, IsotopeParentPeakID = isotope > 0 ? 0 : id, Charge = 1, AdductType = AdductIon.GetAdductIon("[M+NH4]+") },
        };
        if (name is not null) {
            peak.MatchResults.AddResult(new MsScanMatchResult {
                Name = name, Source = SourceType.MspDB, AnnotatorID = "library", Priority = 1, TotalScore = 1.5f,
                IsPrecursorMzMatch = true, IsSpectrumMatch = true, IsReferenceMatched = true,
            });
        }
        return peak;
    }
}
