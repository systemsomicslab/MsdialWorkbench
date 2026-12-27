using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Extension;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Utility;
using CompMs.MsdialImmsCore.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialImmsCore.Algorithm;

public sealed class AnnotationProcess
{
    public void Run(
        IDataProvider provider,
        IReadOnlyList<ChromatogramPeakFeature> chromPeakFeatures,
        IReadOnlyList<MSDecResult> msdecResults,
        double collisionEnergy,
        IReadOnlyList<IAnnotationQueryFactory<MsScanMatchResult>> queryFactories,
        IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult>? mspAnnotator,
        IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult>? textDBAnnotator,
        IMatchResultEvaluator<MsScanMatchResult> evaluator,
        IMatchResultRefer<MoleculeMsReference, MsScanMatchResult> refer,
        MsdialImmsParameter parameter,
        int numThreads,
        ReportProgress reporter,
        System.Threading.CancellationToken token) {

        if (chromPeakFeatures.Count != msdecResults.Count)
            throw new ArgumentException("Number of ChromatogramPeakFeature and MSDecResult are different.");
        if (mspAnnotator is null && textDBAnnotator is null && queryFactories.Count == 0) {
            reporter.Report(1d);
            return;
        }

        var spectrumList = provider.LoadMsSpectrums();
        Enumerable.Range(0, chromPeakFeatures.Count)
            .AsParallel()
            .WithCancellation(token)
            .WithDegreeOfParallelism(numThreads)
            .ForAll(i => {
                var chromPeakFeature = chromPeakFeatures[i];
                var msdecResult = msdecResults[i];
                //Console.WriteLine("mass {0}, isotope {1}", chromPeakFeature.Mass, chromPeakFeature.PeakCharacter.IsotopeWeightNumber);
                ImmsMatchMethod(chromPeakFeature, msdecResult, collisionEnergy, provider.LoadMsSpectrumFromIndex(chromPeakFeature.MS1RawSpectrumIdTop).Spectrum, queryFactories, mspAnnotator, textDBAnnotator, evaluator, refer, parameter);
                reporter.Report(i + 1, chromPeakFeatures.Count);
            });
    }

    private static void ImmsMatchMethod(
        ChromatogramPeakFeature chromPeakFeature, MSDecResult msdecResult, double collisionEnergy,
        IReadOnlyList<RawPeakElement> spectrum,
        IReadOnlyList<IAnnotationQueryFactory<MsScanMatchResult>> queryFactories,
        IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult>? mspAnnotator,
        IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult>? textDBAnnotator,
        IMatchResultEvaluator<MsScanMatchResult> evaluator,
        IMatchResultRefer<MoleculeMsReference, MsScanMatchResult> refer,
        MsdialImmsParameter parameter) {
        List<IsotopicPeak> ReadIsotopes(int charge) => DataAccess.GetIsotopicPeaks(spectrum, (float)chromPeakFeature.PeakFeature.Mass, parameter.CentroidMs1Tolerance, parameter.PeakPickBaseParam.MaxIsotopesDetectedInMs1Spectrum, charge);

        SetMspAnnotationResult(chromPeakFeature, msdecResult, collisionEnergy, ReadIsotopes, mspAnnotator, parameter.MspSearchParam);
        SetTextDBAnnotationResult(chromPeakFeature, msdecResult, collisionEnergy, ReadIsotopes, textDBAnnotator, parameter.TextDbSearchParam);

        foreach (var queryFactory in queryFactories) {
            SetAnnotationResult(chromPeakFeature, msdecResult, collisionEnergy, spectrum, queryFactory, evaluator);
        }
        var representative = chromPeakFeature.MatchResults.Representative;
        if (evaluator.IsReferenceMatched(representative)) {
            DataAccess.SetMoleculeMsProperty(chromPeakFeature, refer.Refer(representative), representative);
        }
        else if (evaluator.IsAnnotationSuggested(representative)) {
            DataAccess.SetMoleculeMsPropertyAsSuggested(chromPeakFeature, refer.Refer(representative), representative);
        }
    }

    // The readers of a multi-energy file take the annotated spectrum from this energy, as in LC-MS.
    private static void RecordCollisionEnergy(List<MsScanMatchResult> results, double collisionEnergy) {
        foreach (var result in results) {
            result.CollisionEnergy = collisionEnergy;
        }
    }

    private static void SetMspAnnotationResult(
        ChromatogramPeakFeature chromPeakFeature, MSDecResult msdecResult, double collisionEnergy, Func<int, IReadOnlyList<IsotopicPeak>> isotopeReader,
        IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult>? mspAnnotator, MsRefSearchParameterBase mspSearchParameter) {

        if (mspAnnotator is null)
            return;

        var candidates = new AnnotationQuery(chromPeakFeature, msdecResult, isotopeReader(1), chromPeakFeature.PeakCharacter, mspSearchParameter, mspAnnotator, ignoreIsotopicPeak: true, isotopeReader).FindCandidates();
        var results = mspAnnotator.FilterByThreshold(candidates);
        RecordCollisionEnergy(results, collisionEnergy);
        // This process keeps ONE result per (peak, annotator). MSRawID2MspIDs on the next line
        // does retain a library ID per threshold-passing candidate, but that is a list of IDs on
        // the peak, not a number a reader of an exported annotation row can see.
        var population = CandidatePopulation.Of(candidates, results, mspAnnotator.IsReferenceMatched);
        chromPeakFeature.MSRawID2MspIDs[msdecResult.RawSpectrumID] = results.Select(result => result.LibraryIDWhenOrdered).ToList();
        var matches = mspAnnotator.SelectReferenceMatchResults(results);
        if (matches.Count > 0) {
            var best = population.RecordOn(matches.Argmax(result => result.TotalScore));
            chromPeakFeature.MSRawID2MspBasedMatchResult[msdecResult.RawSpectrumID] = best;
            AddMspResult(chromPeakFeature, msdecResult, best);
            DataAccess.SetMoleculeMsProperty(chromPeakFeature, mspAnnotator.Refer(best), best);
        }
        else if (results.Count > 0) {
            var best = population.RecordOn(results.Argmax(result => result.TotalScore));
            chromPeakFeature.MSRawID2MspBasedMatchResult[msdecResult.RawSpectrumID] = best;
            AddMspResult(chromPeakFeature, msdecResult, best);
            DataAccess.SetMoleculeMsPropertyAsSuggested(chromPeakFeature, mspAnnotator.Refer(best), best);
        }
    }

    // Two energies can share one spectrum number, which MsScanMatchResultContainer.AddMspResult refuses. Both results are
    // kept; the number refers to the later one, as in ChromatogramPeakFeature.MSRawID2MspBasedMatchResult.
    private static void AddMspResult(ChromatogramPeakFeature chromPeakFeature, MSDecResult msdecResult, MsScanMatchResult result) {
        chromPeakFeature.MatchResults.AddResult(result);
        chromPeakFeature.MatchResults.MSRawID2MspBasedMatchResult[msdecResult.RawSpectrumID] = result;
    }

    private static void SetTextDBAnnotationResult(
        ChromatogramPeakFeature chromPeakFeature, MSDecResult msdecResult, double collisionEnergy, Func<int, IReadOnlyList<IsotopicPeak>> isotopeReader,
        IAnnotator<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult>? textDBAnnotator, MsRefSearchParameterBase textDBSearchParameter) {

        if (textDBAnnotator is null)
            return;
        var candidates = new AnnotationQuery(chromPeakFeature, msdecResult, isotopeReader(1), chromPeakFeature.PeakCharacter, textDBSearchParameter, textDBAnnotator, ignoreIsotopicPeak: false, isotopeReader).FindCandidates();
        var results = textDBAnnotator.FilterByThreshold(candidates);
        RecordCollisionEnergy(results, collisionEnergy);
        var population = CandidatePopulation.Of(candidates, results, textDBAnnotator.IsReferenceMatched);
        var matches = textDBAnnotator.SelectReferenceMatchResults(results);
        chromPeakFeature.TextDbIDs.AddRange(matches.Select(result => result.LibraryIDWhenOrdered));
        // Every match is stored here, not just one, so every one of them is stamped.
        chromPeakFeature.MatchResults.AddTextDbResults(population.RecordOnAll(matches));
        if (matches.Count > 0) {
            // Pre-existing quirk kept as-is: `best` is the top of `results`, not of `matches`, so
            // it can be an object that was never added above. Stamping it is still correct -- it
            // came from the same population.
            var best = population.RecordOn(results.Argmax(result => result.TotalScore));
            if (chromPeakFeature.TextDbBasedMatchResult == null || chromPeakFeature.TextDbBasedMatchResult.TotalScore < best.TotalScore) {
                chromPeakFeature.TextDbBasedMatchResult = best;
                DataAccess.SetTextDBMoleculeMsProperty(chromPeakFeature, textDBAnnotator.Refer(best), best);
            }
        }
    }

    private static void SetAnnotationResult(ChromatogramPeakFeature chromPeakFeature, MSDecResult msdecResult, double collisionEnergy, IReadOnlyList<RawPeakElement> spectrum, IAnnotationQueryFactory<MsScanMatchResult> queryFactory, IMatchResultEvaluator<MsScanMatchResult> evaluator) {
        var candidates = queryFactory.Create(chromPeakFeature, msdecResult, spectrum, chromPeakFeature.PeakCharacter, queryFactory.PrepareParameter()).FindCandidates();
        var results = evaluator.FilterByThreshold(candidates);
        RecordCollisionEnergy(results, collisionEnergy);
        var population = CandidatePopulation.Of(candidates, results, evaluator.IsReferenceMatched);
        var matches = evaluator.SelectReferenceMatchResults(results);
        if (matches.Count > 0) {
            var best = evaluator.SelectTopHit(matches);
            chromPeakFeature.MatchResults.AddResult(population.RecordOn(best));
        }
        else if (results.Count > 0) {
            var best = evaluator.SelectTopHit(results);
            chromPeakFeature.MatchResults.AddResult(population.RecordOn(best));
        }
    }
}
