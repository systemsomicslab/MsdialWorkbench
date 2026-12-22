using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.Alignment;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.DataObj;

public static class InSourceFragmentTag
{
    internal const string Source = "MsdialInSourceFragment/2";
    // Every ion found in the MS/MS spectrum of a heavier ion got the tag, [M+H]+ of [2M+H]+ included.
    internal const string FirstSource = "FoundInUpperMsMs";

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

    /// <summary>Tags the peaks that the detector judged to be a likely in-source fragment of a heavier ion.</summary>
    public static void Refresh(IEnumerable<ChromatogramPeakFeature> peaks) {
        foreach (var peak in peaks) {
            Refresh(peak.TagCollection, GetEvidence(peak.PeakCharacter) == InSourceFragmentEvidence.Likely);
        }
    }

    /// <summary>
    /// Tags the spots whose peaks in the analysis files agree on a likely in-source fragment, unless the abundances
    /// contradict it.
    /// </summary>
    public static void Refresh(IReadOnlyList<AlignmentSpotProperty> spots) {
        var abundance = new InSourceFragmentAbundance(spots);
        foreach (var spot in spots) {
            Refresh(spot.TagCollection, IsLikelyInFiles(spot) && !abundance.IsContradicted(spot));
        }
    }

    /// <summary>
    /// At least half of the files that judged the peak say that it is likely, and more files than those in which it is a
    /// molecular ion. Files without a judgment, where no parent had an MS/MS spectrum with this ion, do not count.
    /// </summary>
    private static bool IsLikelyInFiles(AlignmentSpotProperty spot) {
        var files = spot.AlignedPeakProperties?.Select(peak => GetEvidence(peak.PeakCharacter)).ToLookup(evidence => evidence);
        if (files is null) return false;
        int likely = files[InSourceFragmentEvidence.Likely].Count(), molecularIon = files[InSourceFragmentEvidence.MolecularIon].Count();
        return likely > molecularIon && likely >= molecularIon + files[InSourceFragmentEvidence.Unlikely].Count();
    }

    /// <summary>The judgment of one peak: one likely parent is enough.</summary>
    internal static InSourceFragmentEvidence GetEvidence(IonFeatureCharacter? character) {
        var evidence = InSourceFragmentEvidence.NotEvaluated;
        foreach (var link in character?.PeakLinks ?? Enumerable.Empty<LinkedPeakFeature>()) {
            if (link.Character != PeakLinkFeatureEnum.FoundInUpperMsMs || link.InSourceFragment == InSourceFragmentEvidence.NotEvaluated) continue;
            if (link.InSourceFragment == InSourceFragmentEvidence.Likely) return InSourceFragmentEvidence.Likely;
            if (evidence != InSourceFragmentEvidence.MolecularIon) {
                evidence = link.InSourceFragment;
            }
        }
        return evidence;
    }

    private static void Refresh(PeakSpotTagCollection collection, bool isLikely) {
        var tag = PeakSpotTag.SUSPECTED_IN_SOURCE_FRAGMENT;
        var source = collection.GetSource(tag);
        if (source == FirstSource || source == Source && !isLikely) {
            collection.Deselect(tag);
        }
        if (isLikely && !collection.IsSelected(tag) && !collection.IsSuppressed(tag)) {
            collection.Select(tag, Source);
        }
    }
}
