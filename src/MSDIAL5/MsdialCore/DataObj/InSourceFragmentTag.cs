using CompMs.Common.Enum;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.DataObj;

public static class InSourceFragmentTag
{
    private const string Source = "FoundInUpperMsMs";

    public static void ResetProductLinks(AlignmentSpotProperty spot) {
        // File links use peak IDs, whereas the rebuilt links use alignment IDs.
        var character = spot.PeakCharacter;
        if (spot.AlignedPeakProperties?.Any(p => ReferenceEquals(p.PeakCharacter?.PeakLinks, character.PeakLinks)) == true) {
            spot.PeakCharacter = new IonFeatureCharacter(character);
        }
        ResetProductLinks(spot.PeakCharacter);
    }

    // Alignment IDs can be reassigned. Rebuild product links from current file evidence.
    public static void ResetProductLinks(IonFeatureCharacter character) {
        if (character.PeakLinks?.RemoveAll(link => link.Character == PeakLinkFeatureEnum.FoundInUpperMsMs) > 0) {
            character.IsLinked = character.PeakLinks.Count > 0;
        }
    }

    public static void Refresh(IEnumerable<ChromatogramPeakFeature> peaks) =>
        Refresh(peaks, p => p.PeakID, p => p.PeakFeature.Mass, p => p.PeakCharacter, p => p.TagCollection);

    public static void Refresh(IEnumerable<AlignmentSpotProperty> spots) =>
        Refresh(spots, p => p.AlignmentID, p => p.MassCenter, p => p.PeakCharacter, p => p.TagCollection);

    private static void Refresh<T>(IEnumerable<T> rows, Func<T, int> id, Func<T, double> mass,
        Func<T, IonFeatureCharacter> character, Func<T, PeakSpotTagCollection> tags) {
        var tag = PeakSpotTag.SUSPECTED_IN_SOURCE_FRAGMENT;
        var masses = rows.ToDictionary(id, mass);
        foreach (var row in rows) {
            var collection = tags(row);
            // Links are reciprocal. Only the lower-mass endpoint is a candidate.
            var supported = character(row).PeakLinks?.Any(link =>
                link.Character == PeakLinkFeatureEnum.FoundInUpperMsMs &&
                masses.TryGetValue(link.LinkedPeakID, out var parent) && parent > mass(row)) == true;
            if (supported && !collection.IsSelected(tag) && !collection.IsSuppressed(tag)) {
                collection.Select(tag, Source);
            }
            else if (!supported && collection.GetSource(tag) == Source) {
                collection.Deselect(tag);
            }
        }
    }
}
