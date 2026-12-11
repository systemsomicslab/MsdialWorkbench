using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.App.Msdial.Model.Search;

public enum PeakSpotTagFilterCondition {
    Unspecified,
    Include,
    Exclude,
}

public sealed class PeakSpotTagSearchQueryBuilderModel : BindableBase {
    // PeakSpotTag equality uses the stable ID, including for project tags that have been renamed.
    private readonly Dictionary<PeakSpotTag, PeakSpotTagFilterCondition> _conditions = new();
    private PeakSpotTagSearchQuery _query = PeakSpotTagSearchQuery.Any();

    public PeakSpotTagSearchQuery Query {
        get => _query;
        private set => SetProperty(ref _query, value);
    }

    public PeakSpotTagFilterCondition GetCondition(PeakSpotTag tag) {
        return _conditions.TryGetValue(tag, out var condition) ? condition : PeakSpotTagFilterCondition.Unspecified;
    }

    public void SetCondition(PeakSpotTag tag, PeakSpotTagFilterCondition condition) {
        if (condition == GetCondition(tag)) {
            return;
        }

        if (condition == PeakSpotTagFilterCondition.Unspecified) {
            _conditions.Remove(tag);
        }
        else {
            _conditions[tag] = condition;
        }

        Query = PeakSpotTagSearchQuery.IncludeAnyExcludeAny(
            _conditions.Where(pair => pair.Value == PeakSpotTagFilterCondition.Include).Select(pair => pair.Key),
            _conditions.Where(pair => pair.Value == PeakSpotTagFilterCondition.Exclude).Select(pair => pair.Key));
    }

    public void Reset() {
        if (_conditions.Count == 0) {
            return;
        }
        _conditions.Clear();
        Query = PeakSpotTagSearchQuery.Any();
    }

    public bool Filter(IFilterable peak) {
        return peak.TagCollection.IsSelected(Query);
    }
}
