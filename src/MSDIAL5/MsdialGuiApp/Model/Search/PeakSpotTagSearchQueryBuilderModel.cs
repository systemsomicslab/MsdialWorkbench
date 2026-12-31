using CompMs.App.Msdial.Model.DataObj;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;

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

    // Live filtering re-checks a spot whose tags are edited, so it leaves or joins a tag-filtered table at once.
    // It costs a binding per spot on every refresh of the view (about half a second per refresh at 30,000 spots, more
    // when a column is sorted), and the navigator refreshes on each keystroke in a filter box and each slider step.
    // So it is on only while a tag condition is set: without one, editing a tag cannot change which spots pass.
    internal void ConfigureLiveFiltering(ICollectionView view) {
        if (view is ListCollectionView list) {
            // WPF needs a changing property value. SelectedTags exposes the same collection on every edit.
            var property = nameof(IPeakSpotTagEditable.SelectedTagsRevision);
            if (!list.LiveFilteringProperties.Contains(property)) {
                list.LiveFilteringProperties.Add(property);
            }
            UpdateLiveFiltering(view);
        }
    }

    /// <summary>
    /// Turns the view's live filtering on while a tag condition is set and off otherwise.
    /// </summary>
    /// <remarks>Switching it rebuilds the view, which throws during an edit transaction: call this where a refresh is allowed.</remarks>
    internal void UpdateLiveFiltering(ICollectionView view) {
        if (view is ListCollectionView list) {
            var needed = _conditions.Count > 0;
            if (list.IsLiveFiltering != needed) {
                list.IsLiveFiltering = needed;
            }
        }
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
