using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm
{
    static class IsotopeTracking
    {
        /// <summary>
        /// Whether the alignment tracks isotope labels: when the project asks for it, and in LC-MS only, as in MS-DIAL 4.
        /// The rows are grouped by m/z and retention time within the LC-MS alignment tolerances.
        /// </summary>
        /// <remarks>
        /// An alignment that tracks labels also represents each row by one of <see cref="GetUnlabeledFiles"/>
        /// (<see cref="Alignment.PeakAligner"/>) and keeps the rows that the peak detection took as isotopes (LcmsAlignmentRefiner).
        /// </remarks>
        public static bool IsEnabled(ParameterBase param) => param.TrackingIsotopeLabels && param.MachineCategory == MachineCategory.LCMS;

        /// <summary>
        /// The files whose spectra and annotations are those of unlabelled compounds: the unlabelled reference and the other
        /// files of its class. Only the reference when the classes do not tell labelled samples from unlabelled ones, because
        /// its class holds every sample or the fully labelled reference.
        /// </summary>
        public static HashSet<int> GetUnlabeledFiles(ParameterBase param)
        {
            var reference = param.NonLabeledReferenceID;
            var files = new HashSet<int> { reference };
            if (!param.FileID_ClassName.TryGetValue(reference, out var className)) return files;

            var sameClass = param.FileID_ClassName.Where(pair => pair.Value == className).Select(pair => pair.Key).ToArray();
            var isEverySample = param.FileID_AnalysisFileType.Where(pair => pair.Value == AnalysisFileType.Sample).All(pair => sameClass.Contains(pair.Key));
            var hasFullyLabeled = param.SetFullyLabeledReferenceFile && sameClass.Contains(param.FullyLabeledReferenceID);
            if (!isEverySample && !hasFullyLabeled) files.UnionWith(sameClass);
            return files;
        }

        /// <summary>
        /// Gives each row the ID of the row that begins the group of its compound (its own ID when there is none) and its
        /// number of labels. The annotations that do not come from an unlabelled file are removed.
        /// </summary>
        /// <remarks>
        /// The rules are those of MS-DIAL 4, made for unlabelled and fully labelled samples, except that an identified compound
        /// has the forms, and the charge, of its formula and its adduct. In a large compound they leave out forms of a partly
        /// labelled sample: those with 10 labels up to six fewer than its atoms when it is identified, and those that follow a
        /// gap of more than three labels above 10 when it is not.
        /// </remarks>
        public static void SetIsotopeTrackingID(AlignmentResultContainer alignmentResult, ParameterBase param, Action<int> reportAction)
        {
            var alignmentSpots = new List<AlignmentSpotProperty>(alignmentResult.AlignmentSpotProperties);
            alignmentSpots = alignmentSpots.OrderBy(spot => spot.MassCenter).ToList();

            // The refiner has made every row its own parent. No row has a parent yet for the tracking.
            foreach (var spot in alignmentSpots) {
                spot.PeakCharacter.IsotopeParentPeakID = -1;
                spot.PeakCharacter.IsotopeWeightNumber = 0;
            }

            var isotopeLabel = param.IsotopeTrackingDictionary;
            var label = isotopeLabel.IsotopeElements[isotopeLabel.SelectedID];
            trackIdentifiedSpots(alignmentSpots, label, param);

            //the remaining spots (i.e. for unidentified spots) are applied to the isotope tracking method
            if (!IsotopeLabelForms.NeedsFormula(label)) {
                trackUnidentifiedSpots(alignmentSpots, label, param, reportAction);
            }

            //finalization
            foreach (var spot in alignmentSpots.Where(spot => spot.PeakCharacter.IsotopeParentPeakID < 0)) {
                spot.PeakCharacter.IsotopeWeightNumber = 0;
                spot.PeakCharacter.IsotopeParentPeakID = spot.AlignmentID;
            }

            // A labelled form is the same ion as the form without label, as an isotope is in the peak detection of each file.
            // That form is not the parent when a low ion one or two mass units below it begins the group.
            foreach (var group in alignmentSpots.GroupBy(spot => spot.PeakCharacter.IsotopeParentPeakID)) {
                var unlabeled = group.First(spot => spot.PeakCharacter.IsotopeWeightNumber == 0);
                foreach (var spot in group.Where(spot => spot.PeakCharacter.IsotopeWeightNumber > 0 && spot.IsUnknown)) {
                    spot.SetAdductType(unlabeled.AdductType);
                }
            }

            alignmentSpots = alignmentSpots.OrderBy(spot => spot.AlignmentID).ToList();
            alignmentResult.AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty>(alignmentSpots);
        }

        private static void trackUnidentifiedSpots(List<AlignmentSpotProperty> alignmentSpots, IsotopeElement label, ParameterBase param, Action<int> reportAction)
        {
            var rtTol = param.RetentionTimeAlignmentTolerance;
            var mzTol = param.Ms1AlignmentTolerance;

            for (int i = 0; i < alignmentSpots.Count; i++)
            {
                var targetSpot = alignmentSpots[i];

                //this is a criterion to determine what the non-labeled derived peak is.
                //when users set both non-labeled and fully-labeled reference files,
                //the intensity of non-labeled file should be detected while that of fully-labeled file not detected.
                if (param.SetFullyLabeledReferenceFile && param.FullyLabeledReferenceID >= 0) {

                    var nonLabelIntensity = targetSpot.AlignedPeakProperties[param.NonLabeledReferenceID].PeakHeightTop;
                    var labeledIntensity = targetSpot.AlignedPeakProperties[param.FullyLabeledReferenceID].PeakHeightTop;

                    var isLabeledDetected = targetSpot.AlignedPeakProperties[param.FullyLabeledReferenceID].PeakID >= 0;

                    var isNonlabeledDetected = targetSpot.AlignedPeakProperties[param.NonLabeledReferenceID].PeakID >= 0;

                    if (!(!isLabeledDetected && isNonlabeledDetected) && nonLabelIntensity < labeledIntensity * 4.0)
                        continue;
                }

                if (targetSpot.PeakCharacter.IsotopeParentPeakID >= 0) continue;

                var maxMassShift = IsotopeLabelForms.OfUnknown(targetSpot.MassCenter, 1, label).MaxMassShift;
                var candidateSpots = getCandidateSpots(targetSpot, alignmentSpots, targetSpot.MassCenter + maxMassShift + mzTol, rtTol, mzTol);
                var charge = getChargeNumber(targetSpot, candidateSpots, getMassAccuracy(targetSpot, mzTol), param);
                var forms = IsotopeLabelForms.OfUnknown(targetSpot.MassCenter, charge, label);

                targetSpot.PeakCharacter.IsotopeWeightNumber = 0;
                targetSpot.PeakCharacter.IsotopeParentPeakID = targetSpot.AlignmentID;

                findIsotopeLabeledSpots(targetSpot, candidateSpots, forms, charge, rtTol, hasFormula: false, param);
                defineTrueBeginAndEndPointsInIsotopegroup(targetSpot, candidateSpots, param);

                reportAction?.Invoke((int)(i / (alignmentSpots.Count - 1) * 100));
            }
        }

        private static void defineTrueBeginAndEndPointsInIsotopegroup(
            AlignmentSpotProperty targetSpot, List<AlignmentSpotProperty> candidateSpots, ParameterBase param) {

            // sometimes, for example in negative ion mode, when [M-H]- is a real monoisotopic ion,
            // [M-2H]- and [M-3H]- are also monitored especially when the monoisotopic ion is really high.

            // and sometimes, for example when we use 13C labeled sample, natural isotopic ions of other elements
            // such as 15N, 18O, 34S are well detected.

            // this function is made to exclude the above ions.
            // The begining ions such as [M-2H]- and [M-3H]- are represented as M-2 and M-1.
            // The ending ions are represented by 1000 order number.

            if (candidateSpots == null || candidateSpots.Count == 0) return;

            var parentID = targetSpot.AlignmentID;
            var groupedIons = new List<AlignmentSpotProperty>() { targetSpot };
            foreach (var spot in candidateSpots.Where(spot => spot.PeakCharacter.IsotopeParentPeakID == parentID))
                groupedIons.Add(spot);

            if (groupedIons.Count < 3) return;

            groupedIons = groupedIons.OrderBy(spot => spot.PeakCharacter.IsotopeWeightNumber).ToList();

            var firstSpot = groupedIons[0];
            var nonlabelID = param.NonLabeledReferenceID;
            var labeledID = param.FullyLabeledReferenceID;

            var offset = 0;
            // first spot initialization. until 2 Da higher range, the intensity is checked.
            if (groupedIons.Count > 3) {
                if (groupedIons[1].PeakCharacter.IsotopeWeightNumber == 1 || groupedIons[1].PeakCharacter.IsotopeWeightNumber == 2) {
                    if (groupedIons[1].AlignedPeakProperties[nonlabelID].PeakHeightTop > firstSpot.AlignedPeakProperties[nonlabelID].PeakHeightTop * 5) {
                        firstSpot = groupedIons[1];
                        offset = firstSpot.PeakCharacter.IsotopeWeightNumber;
                    }
                }

                if (groupedIons[2].PeakCharacter.IsotopeWeightNumber == 1 || groupedIons[2].PeakCharacter.IsotopeWeightNumber == 2) {
                    if (groupedIons[2].AlignedPeakProperties[nonlabelID].PeakHeightTop > firstSpot.AlignedPeakProperties[nonlabelID].PeakHeightTop * 5) {
                        firstSpot = groupedIons[2];
                        offset = firstSpot.PeakCharacter.IsotopeWeightNumber;
                    }
                }
            }

            var lastSpot = groupedIons[groupedIons.Count - 1];
            var lastWeightNum = lastSpot.PeakCharacter.IsotopeWeightNumber;
            var lastWeightID = groupedIons.Count - 1;

            if (param.SetFullyLabeledReferenceFile) {

                if (lastSpot.PeakCharacter.IsotopeWeightNumber - firstSpot.PeakCharacter.IsotopeWeightNumber > 3) {

                    for (int i = groupedIons.Count - 2; i >= 0; i--) {
                        var tSpot = groupedIons[i];
                        var tSpotID = i;

                        if (lastWeightNum - tSpot.PeakCharacter.IsotopeWeightNumber > 2) break;

                        if (lastSpot.AlignedPeakProperties[labeledID].PeakHeightTop * 5 <
                            tSpot.AlignedPeakProperties[labeledID].PeakHeightTop) {
                            lastSpot = tSpot;
                            lastWeightNum = tSpot.PeakCharacter.IsotopeWeightNumber;
                            lastWeightID = tSpotID;
                        }
                    }
                }

                foreach (var tSpot in groupedIons) {

                    var weightNumber = tSpot.PeakCharacter.IsotopeWeightNumber - offset;
                    if (weightNumber > lastWeightNum - offset)
                        tSpot.PeakCharacter.IsotopeWeightNumber = 1000 + weightNumber;
                    else
                        tSpot.PeakCharacter.IsotopeWeightNumber = weightNumber;
                }
            }
            else {
                foreach (var tSpot in groupedIons) {
                    var weightNumber = tSpot.PeakCharacter.IsotopeWeightNumber - offset;
                    tSpot.PeakCharacter.IsotopeWeightNumber = weightNumber;
                }
            }
        }

        private static void trackIdentifiedSpots(List<AlignmentSpotProperty> alignmentSpots, IsotopeElement label, ParameterBase param)
        {
            var rtTol = param.RetentionTimeAlignmentTolerance * 2.0;
            var mzTol = param.Ms1AlignmentTolerance;

            //clear meta data from the files that are not unlabeled.
            // An identified row is an unlabelled ion, whatever m/z it has. A name that is only suggested, without a
            // product-ion spectrum, does not make a row identified, as in MS-DIAL 4.
            var evaluator = new MsScanMatchResultEvaluator(param.MspSearchParam);
            var unlabeledFiles = GetUnlabeledFiles(param);
            var identifiedSpots = new List<AlignmentSpotProperty>();
            foreach (var spot in alignmentSpots) {
                if (!unlabeledFiles.Contains(spot.RepresentativeFileID)) {
                    setDefaultCompoundInformation(spot, param.IonMode);
                }
                else if (spot.IsReferenceMatched(evaluator)) {
                    spot.PeakCharacter.IsotopeParentPeakID = spot.AlignmentID;
                    spot.PeakCharacter.IsotopeWeightNumber = 0;
                    identifiedSpots.Add(spot);
                }
            }

            //first, isotope tracking for identified spots is performed
            var groups = new List<(AlignmentSpotProperty Spot, IsotopeLabelForms Forms, int Charge, AlignmentSpotProperty LastSpot, int LastCount)>();
            foreach (var spot in identifiedSpots) {
                var hasFormula = spot.Formula != null && spot.Formula.Cnum > 0;
                if (!hasFormula && IsotopeLabelForms.NeedsFormula(label)) continue;

                var charge = Math.Max(1, spot.AdductType.ChargeNumber);
                var forms = hasFormula
                    ? IsotopeLabelForms.OfFormula(spot.Formula, Math.Max(1, spot.AdductType.AdductIonXmer), label)
                    : IsotopeLabelForms.OfUnknown(spot.MassCenter, charge, label);
                var candidateSpots = getCandidateSpots(spot, alignmentSpots, spot.MassCenter + forms.MaxMassShift / charge + mzTol * 2.0, rtTol, mzTol);

                var (lastSpot, lastCount) = findIsotopeLabeledSpots(spot, candidateSpots, forms, charge, rtTol, hasFormula, param);
                if (hasFormula) groups.Add((spot, forms, charge, lastSpot, lastCount));
            }

            // Only now, so that no compound loses a form to the natural isotopes of another one.
            foreach (var (spot, forms, charge, lastSpot, lastCount) in groups) {
                findSpotsAboveFullLabel(spot, alignmentSpots, forms, charge, lastSpot, lastCount, rtTol, mzTol);
            }
        }

        /// <summary>
        /// Assigns the natural isotopes on top of the fully labelled form. They hold no more labels than it does, so their
        /// number is 1000 plus their place, as for an unidentified compound with a fully labelled reference. Each is lower than
        /// the ion before it, or no higher than the 18O, 34S, 37Cl and 81Br of the formula can make an ion two mass units above
        /// another one. A higher ion belongs to another compound.
        /// </summary>
        private static void findSpotsAboveFullLabel(
            AlignmentSpotProperty targetSpot, List<AlignmentSpotProperty> alignmentSpots, IsotopeLabelForms forms, int charge,
            AlignmentSpotProperty lastSpot, int lastCount, double rtTol, float mzTol)
        {
            var accuracy = getMassAccuracy(targetSpot, mzTol);
            var fullyLabeledMz = targetSpot.MassCenter + forms.MaxMassShift / charge;
            var maxCount = forms.MaxCount + 5; //for practical reason
            var maxMz = fullyLabeledMz + 5 * MassDiffDictionary.C13_C12 / charge + accuracy;
            var candidateSpots = getCandidateSpots(targetSpot, alignmentSpots, maxMz, rtTol, mzTol);
            var formula = targetSpot.Formula;
            var twoUnitRatio = .00205 * formula.Onum + .0425 * formula.Snum + .32 * formula.Clnum + .973 * formula.Brnum;
            var maxTwoUnitRatio = 2 * twoUnitRatio * Math.Max(1, targetSpot.AdductType.AdductIonXmer); // twice, for errors of the heights
            var assignedSpots = new Dictionary<int, AlignmentSpotProperty> { [lastCount] = lastSpot };

            for (int i = forms.MaxCount + 1; i <= maxCount && i - lastCount <= 2; i++) {
                assignedSpots.TryGetValue(i - 2, out var twoBelow);
                var isotopicMz = fullyLabeledMz + (i - forms.MaxCount) * MassDiffDictionary.C13_C12 / charge;
                var isotopicSpot = candidateSpots
                    .Where(spot => Math.Abs(spot.MassCenter - isotopicMz) < accuracy)
                    .Where(spot => isLowerInEveryFile(spot, assignedSpots[lastCount], 1) || twoBelow != null && isLowerInEveryFile(spot, twoBelow, maxTwoUnitRatio))
                    .OrderBy(spot => getDistance(spot, targetSpot, spot.MassCenter - isotopicMz, accuracy, rtTol))
                    .FirstOrDefault();
                if (isotopicSpot is null) continue;

                isotopicSpot.PeakCharacter.IsotopeWeightNumber = 1000 + i;
                isotopicSpot.PeakCharacter.IsotopeParentPeakID = targetSpot.AlignmentID;
                assignedSpots[i] = isotopicSpot;
                lastCount = i;
            }
        }

        private static bool isLowerInEveryFile(AlignmentSpotProperty spot, AlignmentSpotProperty than, double ratio) {
            return spot.AlignedPeakProperties.Zip(than.AlignedPeakProperties, (peak, other) => peak.PeakID < 0 || peak.PeakHeightTop < other.PeakHeightTop * ratio).All(isLower => isLower);
        }

        private static List<AlignmentSpotProperty> getCandidateSpots(
            AlignmentSpotProperty targetSpot, List<AlignmentSpotProperty> alignmentSpots, double maxMz, double rtTol, float mzTol)
        {
            var candidateSpots = new List<AlignmentSpotProperty>();
            for (int j = getStartIndexByMz(alignmentSpots, (float)targetSpot.MassCenter, mzTol); j < alignmentSpots.Count; j++) {
                var candidateSpot = alignmentSpots[j];
                if (candidateSpot.MassCenter > maxMz) break;
                if (isExactCandidate(targetSpot, candidateSpot, rtTol)) {
                    candidateSpots.Add(candidateSpot);
                }
            }
            return candidateSpots;
        }

        private static double getMassAccuracy(AlignmentSpotProperty targetSpot, float mzTol) {
            var ppm = MolecularFormulaUtility.PpmCalculator(200.0, 200.0 + mzTol); //based on m/z 200
            return MolecularFormulaUtility.ConvertPpmToMassAccuracy(targetSpot.MassCenter, ppm);
        }

        /// <summary>How far a row is from where a form is expected, in m/z and in retention time, each as a part of its tolerance.</summary>
        private static double getDistance(AlignmentSpotProperty spot, AlignmentSpotProperty targetSpot, double massError, double accuracy, double rtTol) {
            var mass = massError / accuracy;
            var rt = (spot.TimesCenter.Value - targetSpot.TimesCenter.Value) / rtTol;
            return mass * mass + rt * rt;
        }

        private static bool isExactCandidate(AlignmentSpotProperty spot, AlignmentSpotProperty candidateSpot, double rtTol) {

            var spotRT = spot.TimesCenter.Value;

            if (candidateSpot.AlignmentID == spot.AlignmentID) return false;
            if (candidateSpot.MassCenter <= spot.MassCenter) return false;
            if (candidateSpot.TimesCenter.Value < spotRT - rtTol) return false;
            if (candidateSpot.PeakCharacter.IsotopeParentPeakID >= 0) return false;
            if (candidateSpot.TimesCenter.Value > spotRT + rtTol) return false;

            return true;
        }

        private static void setDefaultCompoundInformation(AlignmentSpotProperty alignmentSpot, IonMode ionMode)
        {
            // New collections: the row shares its own with the representative peak, which keeps its annotation.
            alignmentSpot.MSRawID2MspIDs = new Dictionary<int, List<int>>();
            alignmentSpot.TextDbIDs = new List<int>();
            alignmentSpot.MSRawID2MspBasedMatchResult = new Dictionary<int, MsScanMatchResult>();
            alignmentSpot.TextDbBasedMatchResult = null;
            alignmentSpot.MatchResults.ClearResults();
            alignmentSpot.MatchResults.ClearMspResults();
            alignmentSpot.MatchResults.ClearTextDbResults();
            alignmentSpot.SetAdductType(AdductIon.GetStandardAdductIon(alignmentSpot.PeakCharacter.Charge, ionMode));
            DataAccess.ClearMoleculePropertyInfomation(alignmentSpot);
            alignmentSpot.Protein = string.Empty;
            alignmentSpot.ProteinGroupID = -1;
        }

        /// <summary>Assigns the labelled forms of a compound, and returns the one with the most labels (the compound itself when there is none).</summary>
        private static (AlignmentSpotProperty Spot, int Count) findIsotopeLabeledSpots(
            AlignmentSpotProperty targetSpot, List<AlignmentSpotProperty> candidateSpots, IsotopeLabelForms forms, int charge,
            double rtTol, bool hasFormula, ParameterBase param)
        {
            var accuracy = getMassAccuracy(targetSpot, param.Ms1AlignmentTolerance);
            var formCandidates = candidateSpots
                .Select(spot => {
                    var massShift = spot.MassCenter - targetSpot.MassCenter;
                    var form = forms.Nearest(massShift * charge);
                    return (Spot: spot, form.Count, MassError: massShift - form.MassShift / charge);
                })
                .Where(candidate => candidate.Count > 0 && Math.Abs(candidate.MassError) < accuracy)
                .ToLookup(candidate => candidate.Count);
            var isIsotopePaternFinished = false;
            var trackingWeights = new List<int>() { 0 };

            var lastSpot = targetSpot;
            var lastSpotLabel = 0;
            var beyond10 = false;
            var isSetFullyLabeledReferenceFile = param.SetFullyLabeledReferenceFile;
            var isFullLabeledFrag = false;

            for (int i = 1; i <= forms.MaxCount; i++) {

                if (hasFormula && i >= 10 && i < forms.MaxCount - 5) continue; //for practical reason
                if (!formCandidates.Contains(i)) continue;

                trackingWeights.Add(i);
                if (i - trackingWeights[trackingWeights.Count - 2] > 3) {
                    isIsotopePaternFinished = true;
                }

                var isotopicCandidate = formCandidates[i]
                    .OrderBy(candidate => getDistance(candidate.Spot, targetSpot, candidate.MassError, accuracy, rtTol))
                    .First().Spot;
                var nonLabelDetected = isotopicCandidate.AlignedPeakProperties[param.NonLabeledReferenceID].PeakID >= 0;
                var nonLabelIntensity = isotopicCandidate.AlignedPeakProperties[param.NonLabeledReferenceID].PeakHeightTop;

                if (isSetFullyLabeledReferenceFile) {
                    var labeledID = param.FullyLabeledReferenceID;
                    var isLabeledDetected = isotopicCandidate.AlignedPeakProperties[labeledID].PeakID >= 0;
                    var labeledIntensity = isotopicCandidate.AlignedPeakProperties[labeledID].PeakHeightTop;

                    if (isFullLabeledFrag && ((!isLabeledDetected && nonLabelDetected) || labeledIntensity < nonLabelIntensity * 4.0)) {
                        break;
                    }

                    if ((isLabeledDetected && !nonLabelDetected) || labeledIntensity > nonLabelIntensity * 4.0) {
                        isFullLabeledFrag = true;
                    }
                }

                if (isIsotopePaternFinished && nonLabelDetected) continue;
                if (i > 10 && i - lastSpotLabel > 3 && beyond10) break;

                isotopicCandidate.PeakCharacter.IsotopeWeightNumber = i;
                isotopicCandidate.PeakCharacter.IsotopeParentPeakID = targetSpot.AlignmentID;
                (lastSpot, lastSpotLabel) = (isotopicCandidate, i);

                if (i > 10) beyond10 = true;
            }
            return (lastSpot, lastSpotLabel);
        }

        /// <summary>
        /// The charge of an ion without a reference match: what the peak detection found from its isotopes or, when it found
        /// none and so took 1, the charge that the ions beside it in all files suggest.
        /// </summary>
        private static int getChargeNumber(AlignmentSpotProperty targetSpot, List<AlignmentSpotProperty> candidateSpots, double accuracy, ParameterBase param)
        {
            if (targetSpot.PeakCharacter.Charge > 1) return targetSpot.PeakCharacter.Charge;

            var peak = targetSpot.AlignedPeakProperties[targetSpot.RepresentativeFileID];
            var hasIsotope = candidateSpots.Select(spot => spot.AlignedPeakProperties[targetSpot.RepresentativeFileID])
                .Any(other => other.PeakID >= 0 && other.PeakCharacter.IsotopeWeightNumber > 0 && other.PeakCharacter.IsotopeParentPeakID == peak.PeakID);
            if (hasIsotope) return 1;

            var targetMz = targetSpot.MassCenter;

            //charge number check at M + 1
            var predChargeNumber = 1;
            var c13_c12Diff = MassDiffDictionary.C13_C12;  //1.003355F;
            for (int j = 0; j < candidateSpots.Count; j++) {
                var isotopePeak = candidateSpots[j];
                if (isotopePeak.MassCenter > targetMz + c13_c12Diff + accuracy) break;

                for (int k = param.MaxChargeNumber; k >= 1; k--) {
                    var predIsotopeMass = (double)targetMz + (double)c13_c12Diff / (double)k;
                    var diff = Math.Abs(predIsotopeMass - isotopePeak.MassCenter);
                    if (diff < accuracy) {
                        predChargeNumber = k;
                        if (k <= 3) {
                            break;
                        }
                        else if (k == 4 || k == 5) {
                            var predNextIsotopeMass = (double)targetMz + (double)c13_c12Diff / (double)(k - 1);
                            var nextDiff = Math.Abs(predNextIsotopeMass - isotopePeak.MassCenter);
                            if (diff > nextDiff) predChargeNumber = k - 1;
                            break;
                        }
                        else if (k >= 6) {
                            var predNextIsotopeMass = (double)targetMz + (double)c13_c12Diff / (double)(k - 1);
                            var nextDiff = Math.Abs(predNextIsotopeMass - isotopePeak.MassCenter);
                            if (diff > nextDiff) {
                                predChargeNumber = k - 1;
                                diff = nextDiff;

                                predNextIsotopeMass = (double)targetMz + (double)c13_c12Diff / (double)(k - 2);
                                nextDiff = Math.Abs(predNextIsotopeMass - isotopePeak.MassCenter);

                                if (diff > nextDiff) {
                                    predChargeNumber = k - 2;
                                    diff = nextDiff;
                                }
                            }
                            break;
                        }
                    }
                }
                if (predChargeNumber != 1) break;
            }
            return predChargeNumber;
        }

        public static Formula GetConsiderableFormulaFromAccurateMass(double mass)
        {
            int cNumber = (int)(mass / 12);
            int hNumber = (int)(cNumber * 3.3);
            int nNumber = (int)(cNumber * 1.2);
            int oNumber = (int)(cNumber * 2.2);
            int pNumber = (int)(cNumber * 0.4);
            int sNumber = (int)(cNumber * 1.0);

            return new Formula(cNumber, hNumber, nNumber, oNumber, pNumber, sNumber, 0, 0, 0, 0, 0);
        }

        private static int getStartIndexByMz(List<AlignmentSpotProperty> alignmentSpots, float spotMz, float mzTol)
        {
            float targetMz = spotMz - mzTol;
            int startIndex = 0, endIndex = alignmentSpots.Count - 1;
            int counter = 0;
            while (counter < 10) {
                if (alignmentSpots[startIndex].MassCenter <= targetMz && 
                    targetMz < alignmentSpots[(startIndex + endIndex) / 2].MassCenter) {
                    endIndex = (startIndex + endIndex) / 2;
                }
                else if (alignmentSpots[(startIndex + endIndex) / 2].MassCenter <= targetMz && 
                    targetMz < alignmentSpots[endIndex].MassCenter) {
                    startIndex = (startIndex + endIndex) / 2;
                }
                counter++;
            }
            return startIndex;
        }

        public static void SetTargetFormulaInformation(AlignmentResultContainer alignmentResult, List<MoleculeMsReference> targetFormulas, ParameterBase param)
        {
            var alignmentSpots = new List<AlignmentSpotProperty>(alignmentResult.AlignmentSpotProperties);
            alignmentSpots = alignmentSpots.OrderBy(spot => spot.MassCenter).ToList();

            targetFormulas = targetFormulas.OrderBy(reference => reference.PrecursorMz).ToList();

            foreach (var query in targetFormulas)
            {
                var startIndex = getStartIndexByMass(alignmentSpots, (float)query.PrecursorMz, param.TextDbSearchParam.Ms1Tolerance);
                var maxID = -1; var maxScore = double.MinValue;
                MsScanMatchResult maxResult = null;
                for (int i = startIndex; i < alignmentSpots.Count; i++)
                {
                    var spotMass = alignmentSpots[i].MassCenter;
                    if (spotMass < query.PrecursorMz - param.TextDbSearchParam.Ms1Tolerance) continue;
                    if (spotMass > query.PrecursorMz + param.TextDbSearchParam.Ms1Tolerance) break;

                    var result = getTargetFormulaSimilarity(query, alignmentSpots[i], param);
                    if (maxScore < result.TotalScore)
                    {
                        maxScore = result.TotalScore;
                        maxID = i;
                        maxResult = result;
                    }
                }

                if (maxID >= 0 && maxScore > param.TextDbSearchParam.TotalScoreCutoff)
                {
                    setToAlignmentProperty(alignmentSpots[maxID], query, maxResult);
                }
            }

            alignmentSpots = alignmentSpots.OrderBy(spot => spot.AlignmentID).ToList();
            alignmentResult.AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty>(alignmentSpots);
        }

        private static void setToAlignmentProperty(AlignmentSpotProperty spot, MoleculeMsReference query, MsScanMatchResult result)
        {
            spot.TextDbBasedMatchResult = result;
            result.Source = SourceType.TextDB;
            spot.MatchResults.AddTextDbResult(result);
            spot.Formula = query.Formula;
            spot.SetAdductType(query.AdductType);
        }

        private static MsScanMatchResult getTargetFormulaSimilarity(MoleculeMsReference query, AlignmentSpotProperty alignedSpot, ParameterBase param)
        {
            bool isMassMatch = false, isRtMatch = false;
            var similarity = 0.0;
            var massSimilarity = MsScanMatching.GetGaussianSimilarity(alignedSpot.MassCenter, query.PrecursorMz, param.CentroidMs1Tolerance, out isMassMatch);
            var rtSimilarity = -1.0;
            if (query.ChromXs.Value >= 0)
                rtSimilarity = MsScanMatching.GetGaussianSimilarity(alignedSpot.TimesCenter.Value, query.ChromXs.Value, param.TextDbSearchParam.RtTolerance, out isRtMatch);

            if (rtSimilarity < 0)
                similarity = massSimilarity;
            else
                similarity = (massSimilarity + rtSimilarity) * 0.5;

            return new MsScanMatchResult
            {
                Name = query.Name, LibraryID = query.ScanID, InChIKey = query.InChIKey,
                AcurateMassSimilarity = (float)massSimilarity, RtSimilarity = (float)rtSimilarity, TotalScore = (float)similarity,
                IsPrecursorMzMatch = isMassMatch, IsRtMatch = isRtMatch,
                // Both terms come from the guarded GetGaussianSimilarity overload, and rtSimilarity
                // additionally keeps its -1 initializer when the target formula carries no time, so
                // the sentinel is a faithful test at this site. No spectrum is opened here: a target
                // formula list is matched on mass and time alone.
                MeasuredTerms = MeasuredTerms.None
                    .With(MeasuredTerms.AccurateMass, massSimilarity)
                    .With(MeasuredTerms.RetentionTime, rtSimilarity),
                // A target formula list is matched on mass and time alone. setToAlignmentProperty
                // then stamps SourceType.TextDB on this and files it under AddTextDbResult, so
                // without this the record is indistinguishable from a text-database annotation --
                // which, in evidence terms, is exactly what it is.
                EvidenceSource = AnnotationEvidenceSource.PrecursorOnly,
                // The candidate counts stay null here because this search runs the other way
                // round: the caller windows ALIGNMENT SPOTS around one target-formula query and
                // keeps the argmax, so a population size here would answer "how many spots could
                // this formula have been", which is a different question in the opposite
                // direction. There is no threshold line either -- the only gate is a score cut-off
                // on the single winner.
            };
        }


        private static int getStartIndexByMass(List<AlignmentSpotProperty> alignmentSpots, float spotMass, float massTol)
        {
            float targetMass = spotMass - massTol;
            int startIndex = 0, endIndex = alignmentSpots.Count - 1;
            int counter = 0;
            while (counter < 10)
            {
                if (alignmentSpots[startIndex].MassCenter <= targetMass && targetMass < alignmentSpots[(startIndex + endIndex) / 2].MassCenter)
                {
                    endIndex = (startIndex + endIndex) / 2;
                }
                else if (alignmentSpots[(startIndex + endIndex) / 2].MassCenter <= targetMass && targetMass < alignmentSpots[endIndex].MassCenter)
                {
                    startIndex = (startIndex + endIndex) / 2;
                }
                counter++;
            }
            return startIndex;
        }
    }
}
