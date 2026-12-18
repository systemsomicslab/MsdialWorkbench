using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Extension;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.Interfaces;
using CompMs.Common.Lipidomics;
using CompMs.Common.Parameter;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Annotation
{
    public class MsReferenceScorer : IReferenceScorer<IAnnotationQuery<MsScanMatchResult>, MoleculeMsReference, MsScanMatchResult>
    {
        public MsReferenceScorer(string id, int priority, TargetOmics omics, SourceType source, CollisionType collisionType, bool useMs2, DataBaseSource dataBaseSource) {
            this.id = id;
            this.priority = priority;
            this.omics = omics;
            this.source = source;
            this.collisionType = collisionType;
            this.useMs2 = useMs2;
            _dataBaseSource = dataBaseSource;
        }

        private readonly string id;
        private readonly int priority;
        private readonly TargetOmics omics;
        private readonly SourceType source;
        private readonly CollisionType collisionType;
        private readonly bool useMs2;
        // Passed in rather than read from a database, because this scorer holds none: its two
        // owners, LcmsMspAnnotator and EadLipidAnnotator, each read it off the database they hold.
        private readonly DataBaseSource _dataBaseSource;

        public MsScanMatchResult Score(IAnnotationQuery<MsScanMatchResult> query, MoleculeMsReference reference) {
            return CalculateScore(query.Property, query.NormalizedScan, query.Isotopes, reference, reference.IsotopicPeaks, query.Parameter);
        }

        public MsScanMatchResult CalculateScore(IMSIonProperty property, IMSScanProperty scan, IReadOnlyList<IsotopicPeak> scanIsotopes, MoleculeMsReference reference, IReadOnlyList<IsotopicPeak> referenceIsotopes, MsRefSearchParameterBase parameter) {
            var sqweightedDotProduct = MsScanMatching.GetWeightedDotProduct(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
            var sqsimpleDotProduct = MsScanMatching.GetSimpleDotProduct(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
            var sqreverseDotProduct = MsScanMatching.GetReverseDotProduct(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
            var sqenhancedDotProduct = MsScanMatching.GetEnhancedDotProduct(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd, .6d);
            var spectrumEntropy = MsScanMatching.GetSpectralEntropySimilarity(SpectrumPeakData.From(scan), reference.GetSpectrumPeakData(), parameter.Ms2Tolerance);
            var spectrumPenalty = reference.GetSpectrumPeakData().Count == 1;
            double[] matchedPeaksScores = null;
            if (omics == TargetOmics.Lipidomics) {
                if (source == SourceType.GeneratedLipid) {
                    if (this.collisionType == CollisionType.EIEIO) {
                        matchedPeaksScores = MsScanMatching.GetEieioBasedLipidomicsMatchedPeaksScores(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    }
                    else if (this.collisionType == CollisionType.EID) {
                        matchedPeaksScores = MsScanMatching.GetEidBasedLipidomicsMatchedPeaksScores(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    }
                    else if (this.collisionType == CollisionType.OAD) {
                        matchedPeaksScores = MsScanMatching.GetOadBasedLipidomicsMatchedPeaksScores(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    }
                    else {
                        matchedPeaksScores = MsScanMatching.GetLipidomicsMatchedPeaksScores(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    }
                }
                else {
                    if (this.collisionType == CollisionType.EIEIO) {
                        matchedPeaksScores = MsScanMatching.GetLipidomicsMoleculerSpeciesLevelAnnotationPeaksScoresForEIEIO(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    }
                    else if (this.collisionType == CollisionType.EID) {
                        matchedPeaksScores = MsScanMatching.GetLipidomicsMoleculerSpeciesLevelAnnotationPeaksScoresForEIEIO(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    }
                    else if (this.collisionType == CollisionType.OAD) {
                        matchedPeaksScores = MsScanMatching.GetLipidomicsMoleculerSpeciesLevelAnnotationPeaksScoresForOAD(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    }
                    else {
                        matchedPeaksScores = MsScanMatching.GetLipidomicsMatchedPeaksScores(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    }
                }
            }
            else {
                matchedPeaksScores = MsScanMatching.GetMatchedPeaksScores(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
            }

            var ms1Tol = MolecularFormulaUtility.FixMassTolerance(parameter.Ms1Tolerance, property.PrecursorMz);
            var ms1Similarity = MsScanMatching.GetGaussianSimilarity(property.PrecursorMz, reference.PrecursorMz, ms1Tol);

            var isotopeSimilarity = MsScanMatching.GetIsotopeRatioSimilarity(scanIsotopes, referenceIsotopes, property.PrecursorMz, ms1Tol);

            var result = new MsScanMatchResult
            {
                Name = reference.Name,
                LibraryID = reference.ScanID,
                InChIKey = reference.InChIKey,
                SquaredWeightedDotProduct = (float)sqweightedDotProduct,
                SquaredSimpleDotProduct = (float)sqsimpleDotProduct,
                SquaredReverseDotProduct = (float)sqreverseDotProduct,
                MatchedPeaksPercentage = (float)matchedPeaksScores[0],
                MatchedPeaksCount = (float)matchedPeaksScores[1],
                AcurateMassSimilarity = (float)ms1Similarity,
                IsotopeSimilarity = (float)isotopeSimilarity,
                // GetEnhancedDotProduct returns the not-computed -1 like its siblings, and Math.Sqrt(-1)
                // is NaN. Keep the sentinel so a negative still means "never computed" in this field.
                EnhancedDotProduct = sqenhancedDotProduct < 0d ? -1f : (float)Math.Sqrt(sqenhancedDotProduct),
                SpectralEntropy = (float)spectrumEntropy,
                Source = source,
                AnnotatorID = id,
                Priority = priority,
                // Recorded from the locals, not from the fields just assigned: the dot-product
                // getters clamp the not-computed -1 to 0, and a term that was never computed would
                // then be indistinguishable from one computed as 0. The Gaussian terms here go
                // through the unguarded overload, so their presence is tested on the inputs.
                MeasuredTerms = MeasuredTerms.None
                    .WithSpectrum(sqweightedDotProduct, sqsimpleDotProduct, sqreverseDotProduct, matchedPeaksScores[0], matchedPeaksScores[1])
                    .WithComparedValues(MeasuredTerms.AccurateMass, property.PrecursorMz, reference.PrecursorMz)
                    .With(MeasuredTerms.Isotope, isotopeSimilarity),
            };

            if (parameter.IsUseTimeForAnnotationScoring) {
                // Guarded overload. It returns the -1 not-computed sentinel when either side
                // carries no usable value, which is what keeps a reference with no retention
                // time out of the score average below. The `RtSimilarity >= 0` test there was
                // always written for this sentinel; it simply never received one, because the
                // three-argument overload scores whatever it is handed. See RetentionMatchPolicy.
                var rtSimilarity = MsScanMatching.GetGaussianSimilarity(property.ChromXs.RT.Value, reference.ChromXs.RT.Value, parameter.RtTolerance, out _);
                result.RtSimilarity = (float)rtSimilarity;
                result.MeasuredTerms = result.MeasuredTerms.WithComparedValues(
                    MeasuredTerms.RetentionTime, property.ChromXs.RT.Value, reference.ChromXs.RT.Value);
            }
            if (parameter.IsUseCcsForAnnotationScoring) {
                var CcsSimilarity = MsScanMatching.GetGaussianSimilarity(property.CollisionCrossSection, reference.CollisionCrossSection, parameter.CcsTolerance);
                result.CcsSimilarity = (float)CcsSimilarity;
                result.MeasuredTerms = result.MeasuredTerms.WithComparedValues(
                    MeasuredTerms.Ccs, property.CollisionCrossSection, reference.CollisionCrossSection);
            }

            // Recorded from the completed MeasuredTerms and the omics this scorer was built for.
            // This one assignment covers LcmsMspAnnotator's two constructors and EadLipidAnnotator's
            // three collision-type arms, because `omics` and `source` are readonly fields set there:
            // three near-identical switch arms with no default is exactly where one gets missed and
            // a whole collision-type mode silently blanks.
            result.EvidenceSource = AnnotationEvidence.ForDatabaseMatch(result.MeasuredTerms, omics, _dataBaseSource);

            var scores = new List<double> { };
            var dotProductFactor = 3.0;
            var revesrseDotProdFactor = 2.0;
            var presensePercentageFactor = 1.0;
            var msmsFactor = 3.0;
            var rtFactor = 1.0;
            var ccsFactor = 1.0;
            var massFactor = 1.0;
            var isotopeFactor = 0.0;
            if (omics == TargetOmics.Lipidomics) {
                switch (collisionType) {
                    case CollisionType.CID:
                    case CollisionType.HCD:
                        dotProductFactor = 1.0; revesrseDotProdFactor = 2.0; presensePercentageFactor = 3.0; rtFactor = 0.5; ccsFactor = 0.5;
                        break;
                    default:
                        dotProductFactor = 1.0; revesrseDotProdFactor = 2.0; presensePercentageFactor = 2.0; rtFactor = 0.5; ccsFactor = 0.5;
                        break;
                }
            }
            if (omics == TargetOmics.Metabolomics && spectrumPenalty == true) {
                dotProductFactor = 1.5;
                revesrseDotProdFactor = 1.0;
                presensePercentageFactor = 0.5;
            }

            var msmsScore = (
                result.WeightedDotProduct * dotProductFactor + 
                result.SimpleDotProduct * dotProductFactor + 
                result.ReverseDotProduct * revesrseDotProdFactor + 
                result.MatchedPeaksPercentage * presensePercentageFactor) /
                (dotProductFactor + dotProductFactor + revesrseDotProdFactor + presensePercentageFactor);

            if (result.AcurateMassSimilarity >= 0 && massFactor > 0)
                scores.Add(result.AcurateMassSimilarity * massFactor);
            // The dot-product getters clamp the not-computed -1 to 0, so testing them cannot detect a
            // candidate that was never compared against a reference spectrum. Ask the match result.
            if (result.IsSpectrumComparisonPerformed)
                scores.Add(msmsScore * msmsFactor);
            if (parameter.IsUseTimeForAnnotationScoring && result.RtSimilarity >= 0 && rtFactor > 0)
                scores.Add(result.RtSimilarity * rtFactor);
            if (parameter.IsUseCcsForAnnotationScoring && result.CcsSimilarity >= 0 && ccsFactor > 0)
                scores.Add(result.CcsSimilarity * ccsFactor);
            if (result.IsotopeSimilarity >= 0 && isotopeFactor > 0)
                scores.Add(result.IsotopeSimilarity * isotopeFactor);
            result.TotalScore = (float)scores.DefaultIfEmpty().Average();
            if (result.InChIKey.IsEmptyOrNull()) {
                result.TotalScore = result.TotalScore * 0.9F;
            }
            Validate(result, property, scan, reference, parameter);

            return result;
        }

        public void Validate(
            MsScanMatchResult result,
            IMSIonProperty property, IMSScanProperty scan,
            MoleculeMsReference reference,
            MsRefSearchParameterBase parameter) {

            ValidateBase(result, property, reference, parameter);
            if (omics == TargetOmics.Lipidomics) {
                if (source == SourceType.GeneratedLipid && (
                    collisionType == CollisionType.EIEIO || collisionType == CollisionType.OAD || collisionType == CollisionType.EID)) {
                    ValidateOnEadLipidomics(result, scan, reference, parameter);
                }
                else {
                    ValidateOnLipidomics(result, scan, reference, parameter);
                }
            }
            // Exempt, not failed. Both verdicts share this clause and FilterByThreshold is
            // their disjunction, so a reference with no retention time that failed here
            // would be dropped from the stored results altogether rather than demoted.
            var rtRequirementMet = RetentionMatchPolicy.RetentionTimeRequirementMet(
                parameter.IsUseTimeForAnnotationScoring, property.ChromXs.RT.Value, reference.ChromXs.RT.Value, result.IsRtMatch);
            result.IsReferenceMatched = result.IsPrecursorMzMatch
                && rtRequirementMet
                && (!parameter.IsUseCcsForAnnotationScoring || result.IsCcsMatch)
                && (!useMs2 || result.IsSpectrumMatch);
            // No retention clause on the suggestion. "Use retention time for SCORING" must not
            // reject a candidate -- that is what "use retention time for FILTERING" is for, and
            // the two settings mean different things. Because both verdicts used to share the
            // clause and FilterByThreshold is their disjunction, a retention-time disagreement
            // deleted the candidate from the stored results outright. It now costs the reference
            // match and leaves the precursor-only suggestion standing, which is what the evidence
            // supports. This is the shape MassAnnotator and DimsMspAnnotator already had.
            result.IsAnnotationSuggested = result.IsPrecursorMzMatch
                && (!parameter.IsUseCcsForAnnotationScoring || result.IsCcsMatch)
                && !result.IsReferenceMatched;
            AnnotationEvidence.RecordSpectrumVerdict(result, omics, parameter.MinimumSpectrumMatch);
        }

        private void ValidateBase(MsScanMatchResult result, IMSIonProperty property, MoleculeMsReference reference, MsRefSearchParameterBase parameter) {
           
            if (omics == TargetOmics.Lipidomics) {
                result.IsSpectrumMatch = result.SquaredWeightedDotProduct >= parameter.SquaredWeightedDotProductCutOff
                || result.SquaredSimpleDotProduct >= parameter.SquaredSimpleDotProductCutOff
                || result.SquaredReverseDotProduct >= parameter.SquaredReverseDotProductCutOff;
                if ((reference.CompoundClass == "EtherTG" || reference.CompoundClass == "EtherDG") && result.SquaredSimpleDotProduct < parameter.SquaredSimpleDotProductCutOff) {
                    result.IsSpectrumMatch = false;
                }
            }
            else {
                result.IsSpectrumMatch = result.SquaredWeightedDotProduct >= parameter.SquaredWeightedDotProductCutOff
                && result.SquaredSimpleDotProduct >= parameter.SquaredSimpleDotProductCutOff
                && result.SquaredReverseDotProduct >= parameter.SquaredReverseDotProductCutOff
                && result.MatchedPeaksPercentage >= parameter.MatchedPeaksPercentageCutOff
                && result.MatchedPeaksCount >= parameter.MinimumSpectrumMatch;
            }

            var ms1Tol = MolecularFormulaUtility.FixMassTolerance(parameter.Ms1Tolerance, property.PrecursorMz);
            result.IsPrecursorMzMatch = Math.Abs(property.PrecursorMz - reference.PrecursorMz) <= ms1Tol;

            if (parameter.IsUseTimeForAnnotationScoring) {
                // Recomputed from the values rather than taken from the Gaussian's out
                // parameter, because Validate is reachable without Score having run. Same
                // guard either way: no comparison, no match.
                result.IsRtMatch = RetentionMatchPolicy.IsRetentionTimeMatch(property.ChromXs.RT.Value, reference.ChromXs.RT.Value, parameter.RtTolerance);
            }

            if (parameter.IsUseCcsForAnnotationScoring) {
                result.IsCcsMatch = Math.Abs(property.CollisionCrossSection - reference.CollisionCrossSection) <= parameter.CcsTolerance;
            }
            
        }

        private void ValidateOnLipidomics(
            MsScanMatchResult result,
            IMSScanProperty scan,
            MoleculeMsReference reference,
            MsRefSearchParameterBase parameter) {
            var name = reference.Name;
            bool isLipidClassMatch, isLipidChainsMatch, isLipidPositionMatch, isOtherLipidMatch;

            if (collisionType == CollisionType.EIEIO || collisionType == CollisionType.EID) {
                name = MsScanMatching.GetRefinedLipidAnnotationLevelForEIEIO(scan, reference, parameter.Ms2Tolerance,
                    out isLipidClassMatch, out isLipidChainsMatch, out isLipidPositionMatch, out isOtherLipidMatch);
            }
            else if (collisionType == CollisionType.OAD) {
                name = MsScanMatching.GetRefinedLipidAnnotationLevelForOAD(scan, reference, parameter.Ms2Tolerance,
                    out isLipidClassMatch, out isLipidChainsMatch, out isLipidPositionMatch, out isOtherLipidMatch);
            } else {
                name = MsScanMatching.GetRefinedLipidAnnotationLevel(scan, reference, parameter.Ms2Tolerance,
                    out isLipidClassMatch, out isLipidChainsMatch, out isLipidPositionMatch, out isOtherLipidMatch);
            }
            result.IsLipidChainsMatch = isLipidChainsMatch;
            result.IsLipidClassMatch = isLipidClassMatch;
            result.IsLipidPositionMatch = isLipidPositionMatch;
            result.IsOtherLipidMatch = isOtherLipidMatch;
            result.IsSpectrumMatch &= isLipidChainsMatch | isLipidClassMatch | isLipidPositionMatch | isOtherLipidMatch;

            if (result.IsOtherLipidMatch)
                return;

            if (!result.IsSpectrumMatch) {
                var lipid = LipidomicsConverter.ConvertMsdialLipidnameToLipidMoleculeObjectVS2(reference);
                if (lipid != null && !string.IsNullOrEmpty(lipid.SublevelLipidName) && lipid.LipidName != lipid.SublevelLipidName) {
                    name = LipidClassName.FormatAnnotation(lipid);
                }
            }
            result.Name = string.IsNullOrEmpty(name) ? MsScanMatching.GetLipidReferenceDisplayName(reference) : name;
        }

        private void ValidateOnEadLipidomics(
            MsScanMatchResult result, 
            IMSScanProperty scan,
            MoleculeMsReference reference,
            MsRefSearchParameterBase parameter) {

            ILipid lipid;
            switch (collisionType) {
                case CollisionType.OAD:
                    (lipid, _) = MsScanMatching.GetOadBasedLipidMoleculeAnnotationResult(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    break;
                case CollisionType.EIEIO:
                    (lipid, _) = MsScanMatching.GetEieioBasedLipidMoleculeAnnotationResult(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    break;
                case CollisionType.EID:
                    (lipid, _) = MsScanMatching.GetEidBasedLipidMoleculeAnnotationResult(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    break;
                default:
                    (lipid, _) = MsScanMatching.GetEieioBasedLipidMoleculeAnnotationResult(scan, reference, parameter.Ms2Tolerance, parameter.MassRangeBegin, parameter.MassRangeEnd);
                    break;
            }

            if (lipid is null) {
                lipid = FacadeLipidParser.Default.Parse(reference.Name);
            }
            if (lipid is null) {
                return;
            }
            result.Name = LipidClassName.ToDisplayName(lipid.LipidClass, lipid.Name);
            result.IsLipidClassMatch = lipid.Description.HasFlag(LipidDescription.Class);
            result.IsLipidChainsMatch = lipid.Description.HasFlag(LipidDescription.Chain);
            result.IsLipidPositionMatch = lipid.Description.HasFlag(LipidDescription.SnPosition);
            result.IsLipidDoubleBondPositionMatch = lipid.Description.HasFlag(LipidDescription.DoubleBondPosition);
            result.IsOtherLipidMatch = false;
            result.IsSpectrumMatch &= result.IsLipidChainsMatch | result.IsLipidClassMatch | result.IsLipidPositionMatch | result.IsOtherLipidMatch;

            // TODO
            if (reference.CompoundClass == "HBMP" && result.Name.Contains("/")) {
                var lipidname = result.Name;
                var lipidnames = lipidname.Split('/');
                if (lipidnames.Length == 3) {
                    result.Name = lipidnames[0] + "/" + lipidnames[1] + "_" + lipidnames[2];
                }
            }
        }
    }
}
