using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Search;
using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Interfaces;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.Algorithm.Annotation;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.Model.Information;

public sealed class MatchResultCandidatesModel : DisposableModelBase
{
    private readonly IObservable<(IMSProperty?, MsScanMatchResultContainerModel?)> _containerOx;

    public MatchResultCandidatesModel(IObservable<MsScanMatchResultContainerModel?> containerOx, IMatchResultRefer<MoleculeMsReference?, MsScanMatchResult?> refer) {
        _containerOx = containerOx?.Select(c => (default(IMSProperty), c)) ?? throw new ArgumentNullException(nameof(containerOx));
        var hotContainerOx = _containerOx.Publish();
        Representative = hotContainerOx.Select(ox => ox.Item2?.Representative).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        Candidates = hotContainerOx.Select(ox => ox.Item2?.MatchResults.Select(r => Refer(ox.Item1, r, refer)).ToList() ?? []).ToReadOnlyReactivePropertySlim([]).AddTo(Disposables);
        SelectedCandidate = Observable.CombineLatest(Representative, Candidates, (res, rr) => rr.FirstOrDefault(r => r.MatchResult == res)).ToReactiveProperty().AddTo(Disposables);
        Disposables.Add(hotContainerOx.Connect());
    }

    public MatchResultCandidatesModel(IObservable<(IMSProperty?, MsScanMatchResultContainerModel?)> containerOx, IMatchResultRefer<MoleculeMsReference?, MsScanMatchResult?> refer) {
        _containerOx = containerOx ?? throw new ArgumentNullException(nameof(containerOx));
        var hotContainerOx = _containerOx.Publish();
        Representative = hotContainerOx.Select(ox => ox.Item2?.Representative).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        Candidates = hotContainerOx.Select(ox => ox.Item2?.MatchResults.Select(r => Refer(ox.Item1, r, refer)).ToList() ?? []).ToReadOnlyReactivePropertySlim([]).AddTo(Disposables);
        SelectedCandidate = Observable.CombineLatest(Representative, Candidates, (res, rr) => rr.FirstOrDefault(r => r.MatchResult == res)).ToReactiveProperty().AddTo(Disposables);
        Disposables.Add(hotContainerOx.Connect());
    }

    public ReadOnlyReactivePropertySlim<MsScanMatchResult?> Representative { get; }
    public ReactiveProperty<ReferedReference?> SelectedCandidate { get; }
    public ReadOnlyReactivePropertySlim<List<ReferedReference>> Candidates { get; }

    public IObservable<Ms2ScanMatching?> GetCandidatesScorer(CompoundSearcherCollection compoundSearcherCollection) {
        return SelectedCandidate.Select(candidate => compoundSearcherCollection.GetMs2ScanMatching(candidate?.MatchResult));
    }

    /// <summary>
    /// The MS2 tolerance in Da of the annotator of the chosen candidate, the one with which the main MS/MS view matches its peaks;
    /// null when none of <paramref name="compoundSearcherCollection"/> gave the candidate.
    /// </summary>
    public IObservable<double?> GetCandidatesMs2Tolerance(CompoundSearcherCollection compoundSearcherCollection) {
        return SelectedCandidate.Select(candidate => (double?)compoundSearcherCollection.GetSearchParameter(candidate?.MatchResult)?.Ms2Tolerance);
    }

    public IObservable<T> RetryRefer<T>(IMatchResultRefer<T, MsScanMatchResult?> refer) where T: class? {
        return SelectedCandidate.Select(rr => (rr?.Reference as T) ?? refer.Refer(rr?.MatchResult));
    }

    private static ReferedReference Refer(IMSProperty? molecule, MsScanMatchResult result, IMatchResultRefer<MoleculeMsReference?, MsScanMatchResult?> refer) {
        return new ReferedReference(molecule, result, refer.Refer(result));
    }
}
