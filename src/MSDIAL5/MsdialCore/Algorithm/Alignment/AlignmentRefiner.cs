using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.Parser;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Alignment
{
    public interface IAlignmentRefiner
    {
        (List<AlignmentSpotProperty>, List<int>) Refine(IList<AlignmentSpotProperty> alignments);
    }

    public abstract class AlignmentRefiner : IAlignmentRefiner
    {
        protected ParameterBase _param;
        private readonly IupacDatabase _iupac;
        protected readonly IMatchResultEvaluator<MsScanMatchResult> evaluator;

        protected abstract List<AlignmentSpotProperty> GetCleanedSpots(List<AlignmentSpotProperty> alignments);
        protected abstract void SetLinks(List<AlignmentSpotProperty> alignments);

        private readonly List<AlignmentSpotProperty> _removedAsIsotopes = new List<AlignmentSpotProperty>();

        public AlignmentRefiner(ParameterBase param, IupacDatabase iupac, IMatchResultEvaluator<MsScanMatchResult> evaluator) {
            _param = param;
            _iupac = iupac;
            this.evaluator = evaluator;
        }

        /// <summary>
        /// The spots that the last <see cref="Refine"/> removed as isotopes, or null when this refiner does not
        /// remove isotope spots (it never calls <see cref="RecordRemovedAsIsotope"/>).
        /// </summary>
        public IReadOnlyList<RemovedIsotopeSpot>? RemovedIsotopeSpots { get; private set; }

        protected virtual bool RemovesIsotopeSpots => false;

        /// <summary>
        /// Whether <see cref="Refine"/> also removes the spots that <see cref="IsotopeRowFinder"/> finds: most of their peaks
        /// are isotopes, but not the peak of the file that gives the spot its name.
        /// </summary>
        protected virtual bool RemovesSpotsOfMostlyIsotopes => false;

        /// <summary>
        /// Whether the alignment tracks isotope labels. The form with one label more is often the lower peak, so the peak
        /// detection takes it as an isotope (M + n), and the tracking needs its row.
        /// </summary>
        protected bool TracksIsotopeLabels => IsotopeTracking.IsEnabled(_param);

        /// <summary>The rows that the last <see cref="Refine"/> removed as ladder noise, or null when that cleanup is off.</summary>
        public IReadOnlyList<RemovedLadderNoiseRow>? RemovedLadderNoiseRows { get; private set; }

        /// <summary>
        /// What the aligner measured on the detected peaks while it read each file, for the cleanup of ladder noise.
        /// Without it that cleanup cannot judge a row and keeps them all.
        /// </summary>
        public LadderNoiseRowMeter? LadderNoiseRowMeter { get; set; }

        /// <summary>Called by <see cref="GetCleanedSpots"/> for every spot it leaves out because it is an isotope.</summary>
        protected void RecordRemovedAsIsotope(AlignmentSpotProperty spot) {
            _removedAsIsotopes.Add(spot);
        }

        public (List<AlignmentSpotProperty>, List<int>) Refine(IList<AlignmentSpotProperty> alignments) {
            using var timing = StageTiming.Measure(null, "alignment refine");
            var spots = alignments.ToList();

            _removedAsIsotopes.Clear();
            if (RemovesSpotsOfMostlyIsotopes && !TracksIsotopeLabels) {
                // Before the deduplication, so that no name goes to such a spot instead of the spot of the ion.
                using (StageTiming.Measure(null, "alignment isotope spots")) {
                    RemoveSpotsOfMostlyIsotopes(spots);
                }
            }
            using (StageTiming.Measure(null, "alignment deduplicate")) {
                Deduplicate(spots);
            }
            List<AlignmentSpotProperty> cleaned;
            using (StageTiming.Measure(null, "alignment cleanup")) {
                cleaned = GetCleanedSpots(spots);
            }
            RemovedIsotopeSpots = RemovesIsotopeSpots
                ? RemovedIsotopeSpot.Collect(
                    _removedAsIsotopes,
                    RemovedIsotopeSpot.RepresentativeAmongAlignedPeaks,
                    alignments.SelectMany(spot => spot.AlignedPeakProperties ?? Enumerable.Empty<AlignmentChromPeakFeature>()))
                : null;
            _removedAsIsotopes.Clear();
            RemovedLadderNoiseRows = null;
            if (LadderNoiseRowCleanup.IsEnabled(_param)) {
                using (StageTiming.Measure(null, "alignment ladder noise")) {
                    cleaned = RemoveLadderNoise(cleaned);
                }
            }
            List<AlignmentSpotProperty> filtered;
            using (StageTiming.Measure(null, "alignment blank filter")) {
                filtered = FilterByBlank(cleaned);
            }
            var ids = SetAlignmentID(filtered);
            using (StageTiming.Measure(null, "alignment isotope analysis")) {
                IsotopeAnalysis(filtered);
            }
            using (StageTiming.Measure(null, "alignment links")) {
                foreach (var spot in filtered) {
                    InSourceFragmentTag.ResetProductLinks(spot);
                }
                SetLinks(filtered);
                InSourceFragmentTag.Refresh(filtered);
            }
            using (StageTiming.Measure(null, "alignment statistics")) {
                SetStatProperty(filtered);
            }
            using (StageTiming.Measure(null, "alignment post process")) {
                PostProcess(filtered);
            }

            return (filtered, ids);
        }

        private void RemoveSpotsOfMostlyIsotopes(List<AlignmentSpotProperty> spots) {
            var finder = new IsotopeRowFinder(_param.CentroidMs1Tolerance, _iupac);
            var fileCount = spots.Select(spot => spot.AlignedPeakProperties?.Count ?? 0).DefaultIfEmpty(0).Max();
            for (int file = 0; file < fileCount; file++) {
                finder.AddFile(spots
                    .Where(spot => file < spot.AlignedPeakProperties?.Count && spot.AlignedPeakProperties[file].PeakID >= 0)
                    .Select(spot => (spot, spot.AlignedPeakProperties[file]))
                    .ToList());
            }
            var isotopes = finder.Find(spots, evaluator);
            foreach (var pair in isotopes) {
                RemovedIsotopeSpot.SetIsotope(pair.Key, pair.Value);
                RecordRemovedAsIsotope(pair.Key);
            }
            spots.RemoveAll(isotopes.ContainsKey);
        }

        private List<AlignmentSpotProperty> RemoveLadderNoise(List<AlignmentSpotProperty> spots) {
            var rows = spots.Select(spot => new LadderNoiseRow(
                spot.MassCenter, spot.AlignedPeakProperties.Count(peak => peak.PeakID >= 0), LadderNoiseRowMeter?.RisePercent(spot) ?? 100d)).ToArray();
            var fileCount = spots.Count == 0 ? 0 : spots[0].AlignedPeakProperties.Count;
            var counts = LadderNoiseRowCleanup.Select(rows, fileCount, LadderNoiseRowCleanup.MassTolerance(_param), _param.AlignmentBaseParam.GetLadderNoiseRowCleanupOptions());
            var retained = new List<AlignmentSpotProperty>(spots.Count);
            var removed = new List<RemovedLadderNoiseRow>();
            for (int i = 0; i < spots.Count; i++) {
                if (counts[i] is int count && !LadderNoiseRowCleanup.IsIdentifiedWithRetentionTime(spots[i], evaluator)) {
                    removed.Add(new RemovedLadderNoiseRow(spots[i], rows[i], count, RemovedIsotopeSpot.RepresentativeAmongAlignedPeaks(spots[i])?.FileName));
                }
                else {
                    retained.Add(spots[i]);
                }
            }
            RemovedLadderNoiseRows = removed;
            return retained;
        }

        protected virtual void Deduplicate(List<AlignmentSpotProperty> alignments) { // TODO: change deduplicate process (msp, textdb, metabolite name...)
            if (_param.OnlyReportTopHitInMspSearch) {
                var nameDeduplicator = new MatchResultAnnotationDeduplicator(evaluator);
                // The tracking removes the annotations of labelled files. None of them may take a name from an unlabelled one before.
                var unlabeledFiles = TracksIsotopeLabels ? IsotopeTracking.GetUnlabeledFiles(_param) : null;
                nameDeduplicator.Process(unlabeledFiles is null ? alignments : alignments.Where(spot => unlabeledFiles.Contains(spot.RepresentativeFileID)));
            }
        }

        protected virtual List<AlignmentSpotProperty> FilterByBlank(List<AlignmentSpotProperty> alignments) {
            if (_param.IsRemoveFeatureBasedOnBlankPeakHeightFoldChange) {
                var blankFilter = new BlankFilter(
                    _param.FileID_AnalysisFileType,
                    _param.FoldChangeForBlankFiltering,
                    _param.BlankFiltering,
                    _param.IsKeepRefMatchedMetaboliteFeatures,
                    _param.IsKeepSuggestedMetaboliteFeatures,
                    _param.IsKeepRemovableFeaturesAndAssignedTagForChecking,
                    evaluator);

                return blankFilter.Filter(alignments).ToList();
            }
            return alignments;
        }

        protected virtual List<int> SetAlignmentID(List<AlignmentSpotProperty> alignments) {
            var ids = new List<int>(alignments.Count);
            for (int i = 0; i < alignments.Count; i++) {
                ids.Add(alignments[i].MasterAlignmentID);
                alignments[i].MasterAlignmentID = alignments[i].AlignmentID = i;
            }
            return ids;
        }

        private void IsotopeAnalysis(IReadOnlyList<AlignmentSpotProperty> alignmentSpots) {
            foreach (var spot in alignmentSpots) {
                spot.PeakCharacter.IsotopeParentPeakID = spot.AlignmentID;
                spot.PeakCharacter.IsotopeWeightNumber = 0;
            }
        }

        private void SetStatProperty(List<AlignmentSpotProperty> alignments) {
            var sampleIds = _param.FileID_AnalysisFileType.Where(kvp => kvp.Value == AnalysisFileType.Sample).Select(kvp => kvp.Key);
            var id2class = sampleIds.ToDictionary(id => id, id => _param.FileID_ClassName[id]);
            alignments.AsParallel().ForAll(spot => spot.CalculateFoldChange(id2class));
            var nClass = id2class.Values.Distinct().Count();
            if (nClass > 1 && nClass < id2class.Count) {
                alignments.AsParallel().ForAll(spot => spot.CalculateAnovaPvalue(id2class));
            }
        }

        protected virtual void PostProcess(List<AlignmentSpotProperty> alignments) {
            foreach (var fcSpot in alignments.Where(spot => !spot.AdductType.HasAdduct)) {
                fcSpot.SetAdductType(AdductIon.GetStandardAdductIon(fcSpot.PeakCharacter.Charge, _param.IonMode));
            }
        }

        /// <remarks>
        /// The candidates for a link are the spots whose cell in the representative file has the linked PeakID, in
        /// list order. They come from an <see cref="AlignedPeakIdIndex"/> of this list in this order, built per file
        /// when first needed and dropped when the pass returns, instead of a scan of the whole list; the predicate,
        /// the <c>continue</c> and <c>break</c>, <see cref="RegisterLinks"/> and the adduct writes are unchanged and
        /// run in the same order. The pass writes no PeakID and does not reorder the list.
        /// </remarks>
        protected void AssignLinksByIdentifiedIonFeatures(List<AlignmentSpotProperty> cSpots) {
            var spotsByPeakID = new AlignedPeakIdIndex(cSpots);
            foreach (var cSpot in cSpots) {
                if (cSpot.IsReferenceMatched(evaluator)) {

                    var repFileID = cSpot.RepresentativeFileID;
                    var repProp = cSpot.AlignedPeakProperties[repFileID];
                    var repLinks = repProp.PeakCharacter.PeakLinks;

                    for (var i = 0; i < repLinks.Count; i++) {
                        var rLink = repLinks[i];
                        var rLinkID = rLink.LinkedPeakID;
                        var rLinkProp = rLink.Character;
                        if (rLinkProp == PeakLinkFeatureEnum.Isotope) continue; // for isotope tracking
                        foreach (var position in spotsByPeakID.Find(repFileID, rLinkID)) {
                            var rSpot = cSpots[position];
                            if (rSpot.AlignedPeakProperties[repFileID].PeakID == rLinkID) {
                                if (rLinkProp == PeakLinkFeatureEnum.Adduct) {
                                    if (rSpot.IsReferenceMatched(evaluator)) {
                                        if (cSpot.AdductType.AdductIonName == rSpot.AdductType.AdductIonName)
                                            continue;
                                    }
                                    else {
                                        rSpot.SetAdductType(rSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType);
                                    }
                                }
                                RegisterLinks(cSpot, rSpot, rLinkProp);
                                break;
                            }
                        }
                    }
                }
            }
        }

        /// <remarks>
        /// The candidates come from an <see cref="AlignedPeakIdIndex"/> of the list in the order it has when this pass
        /// starts (the caller sorts it first), as in <see cref="AssignLinksByIdentifiedIonFeatures"/>.
        /// </remarks>
        protected void AssignLinksByRepresentativeIonFeatures(List<AlignmentSpotProperty> alignments) {
            var spotsByPeakID = new AlignedPeakIdIndex(alignments);
            foreach (var fcSpot in alignments) {

                var repFileID = fcSpot.RepresentativeFileID;
                var repIntensity = fcSpot.AlignedPeakProperties[repFileID].PeakHeightTop;
                var maxIdx = fcSpot.AlignedPeakProperties.Select(peak => peak.PeakHeightTop).Argmax();
                if (repIntensity < fcSpot.AlignedPeakProperties[maxIdx].PeakHeightTop) repFileID = maxIdx;

                var repProp = fcSpot.AlignedPeakProperties[repFileID];
                var repLinks = repProp.PeakCharacter.PeakLinks;
                foreach (var rLink in repLinks) {
                    var rLinkID = rLink.LinkedPeakID;
                    var rLinkProp = rLink.Character;
                    if (rLinkProp == PeakLinkFeatureEnum.Isotope) continue; // for isotope labeled tracking
                    foreach (var position in spotsByPeakID.Find(repFileID, rLinkID)) {
                        var rSpot = alignments[position];
                        if (rSpot.AlignedPeakProperties[repFileID].PeakID == rLinkID) {
                            if (rLinkProp == PeakLinkFeatureEnum.Adduct) {
                                if (rSpot.PeakCharacter.AdductType.HasAdduct) continue;
                                var adductCharge = AdductIonParser.GetChargeNumber(rSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType.AdductIonName);
                                if (rSpot.PeakCharacter.Charge != adductCharge) continue;
                                adductCharge = AdductIonParser.GetChargeNumber(fcSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType.AdductIonName);
                                if (fcSpot.PeakCharacter.Charge != adductCharge) continue;

                                RegisterLinks(fcSpot, rSpot, rLinkProp);
                                rSpot.SetAdductType(rSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType);
                                if (!fcSpot.AdductType.HasAdduct) {
                                    fcSpot.SetAdductType(fcSpot.AlignedPeakProperties[repFileID].PeakCharacter.AdductType);
                                }
                            }
                            else {
                                RegisterLinks(fcSpot, rSpot, rLinkProp);
                            }
                            break;
                        }
                    }
                }
            }
        }

        protected void RegisterLinks(AlignmentSpotProperty cSpot, AlignmentSpotProperty rSpot, PeakLinkFeatureEnum rLinkProp) {
            if (cSpot.PeakCharacter.PeakLinks.All(n => n.LinkedPeakID != rSpot.AlignmentID || n.Character != rLinkProp)) {
                cSpot.PeakCharacter.PeakLinks.Add(new LinkedPeakFeature() {
                    LinkedPeakID = rSpot.AlignmentID,
                    Character = rLinkProp
                });
                cSpot.PeakCharacter.IsLinked = true;
            }
            if (rSpot.PeakCharacter.PeakLinks.All(n => n.LinkedPeakID != cSpot.AlignmentID || n.Character != rLinkProp)) {
                rSpot.PeakCharacter.PeakLinks.Add(new LinkedPeakFeature() {
                    LinkedPeakID = cSpot.AlignmentID,
                    Character = rLinkProp
                });
                rSpot.PeakCharacter.IsLinked = true;
            }
        }

        protected void AssignPutativePeakgroupIDs(List<AlignmentSpotProperty> alignedSpots) {
            var groupID = 0;
            foreach (var spot in alignedSpots) {
                if (spot.PeakCharacter.PeakGroupID >= 0) continue;
                RecPeakGroupAssignment(spot, alignedSpots, groupID++);
            }
        }

        protected void RecPeakGroupAssignment(AlignmentSpotProperty spot, List<AlignmentSpotProperty> spots, int groupID) {
            spot.PeakCharacter.PeakGroupID = groupID;

            if (spot.PeakCharacter.PeakLinks == null) return;
            foreach (var linkedPeak in spot.PeakCharacter.PeakLinks) {
                var linkedPeakID = linkedPeak.LinkedPeakID;
                var character = linkedPeak.Character;
                if (character == PeakLinkFeatureEnum.ChromSimilar) continue;
                if (character == PeakLinkFeatureEnum.CorrelSimilar) continue;
                if (character == PeakLinkFeatureEnum.FoundInUpperMsMs) continue;
                if (spots[linkedPeakID].PeakCharacter.PeakGroupID >= 0) continue;

                RecPeakGroupAssignment(spots[linkedPeakID], spots, groupID);
            }
        }
    }
}
