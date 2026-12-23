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
        var parents = new InSourceFragmentParents(spots);
        foreach (var spot in spots) {
            Refresh(spot.TagCollection, IsLikelyInFiles(spot, parents) && !parents.IsContradicted(spot));
        }
    }

    /// <summary>
    /// A molecular ion is one in all files, so that one judging file in five that shows it is enough. Otherwise at least
    /// half of the judging files must say likely. A file without a judgment, although the ion and a likely parent with an
    /// MS/MS spectrum were detected, counts half against it: a product ion below 10 % of the base peak has no link.
    /// </summary>
    private static bool IsLikelyInFiles(AlignmentSpotProperty spot, InSourceFragmentParents parents) {
        var files = spot.AlignedPeakProperties?.Select(peak => GetEvidence(peak.PeakCharacter)).ToLookup(evidence => evidence);
        var likely = files?[InSourceFragmentEvidence.Likely].Count() ?? 0;
        if (likely == 0) return false;
        int molecularIon = files![InSourceFragmentEvidence.MolecularIon].Count(), unlikely = files[InSourceFragmentEvidence.Unlikely].Count();
        return 5 * molecularIon < likely + molecularIon + unlikely
            && 2 * likely >= 2 * (molecularIon + unlikely) + parents.CountFilesWithoutProductIon(spot);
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
