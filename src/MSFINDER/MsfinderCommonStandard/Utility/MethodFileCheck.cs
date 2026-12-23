using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rfx.Riken.OsakaUniv;
using Riken.Metabolomics.MsfinderCommon.DiagnosticRules;

namespace Riken.Metabolomics.MsfinderCommon.Utility
{
    /// <summary>
    /// Finds what <see cref="MsFinderIniParcer.Read"/> passes over without a word in a settings file: a line
    /// whose key it does not know, and a true or false in small letters, which it takes for the opposite in
    /// many keys. The console asks this before a run, so that a typing error stops it instead of leaving a
    /// default in place.
    /// </summary>
    public static class MethodFileCheck
    {
        /// <summary>
        /// The keys <see cref="MsFinderIniParcer"/> reads or writes, without the DiagnosticRule keys, which
        /// check themselves. CanExcuteMS1AdductSearch is written but has no effect.
        /// </summary>
        private static readonly HashSet<string> KnownKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "LewisAndSeniorCheck", "Ms1Tolerance", "IsotopicAbundanceTolerance", "MassToleranceType", "CommonRange",
            "ExtendedRange", "ExtremeRange", "ElementProbabilityCheck", "Ocheck", "Ncheck", "Pcheck", "Scheck",
            "Fcheck", "ClCheck", "BrCheck", "Icheck", "SiCheck", "IsTmsMeoxDerivative", "MinimumTmsCount",
            "MinimumMeoxCount", "CanExcuteMS1AdductSearch", "CanExcuteMS2AdductSearch", "MS2PositiveAdductIonList",
            "MS2NegativeAdductIonList", "MS1PositiveAdductIonList", "MS1NegativeAdductIonList",
            "FormulaMaximumReportNumber", "TreeDepth", "Ms2Tolerance", "RelativeAbundanceCutOff",
            "StructureMaximumReportNumber", "IsUseEiFragmentDB", "StructureScoreCutOff", "MinesNeverUse",
            "MinesOnlyUseForNecessary", "MinesAllways", "PubChemNeverUse", "PubChemOnlyUseForNecessary",
            "PubChemAllways", "HMDB", "YMDB", "PubChem", "SMPDB", "UNPD", "ChEBI", "PlantCyc", "KNApSAcK", "BMDB",
            "FooDB", "ECMDB", "DrugBank", "T3DB", "STOFF", "NANPDB", "LipidMAPS", "Urine", "Saliva", "Feces", "Serum",
            "Csf", "BLEXP", "NPA", "COCONUT", "IsUserDefinedDB", "UserDefinedDbFilePath", "IsRunSpectralDbSearch",
            "IsRunInSilicoFragmenterSearch", "IsPrecursorOrientedSearch", "IsUseInternalExperimentalSpectralDb",
            "IsUseInSilicoSpectralDbForLipids", "IsUseUserDefinedSpectralDb", "UserDefinedSpectralDbFilePath",
            "SolventType", "MassRangeMin", "MassRangeMax", "ScoreCutOffForSpectralMatch",
            "IsUsePredictedRtForStructureElucidation", "IsUseRtInchikeyLibrary", "IsUseXlogpPrediction",
            "RtInChIKeyDictionaryFilepath", "RtSmilesDictionaryFilepath", "Coeff_RtPrediction",
            "Intercept_RtPrediction", "RtToleranceForStructureElucidation", "RtPredictionSummaryReport",
            "IsUseRtForFilteringCandidates", "IsUseExperimentalRtForSpectralSearching", "RetentionType",
            "RtToleranceForSpectralSearching", "CcsToleranceForStructureElucidation",
            "IsUsePredictedCcsForStructureElucidation", "IsUseCcsInchikeyAdductLibrary",
            "CcsAdductInChIKeyDictionaryFilepath", "IsUseExperimentalCcsForSpectralSearching",
            "CcsToleranceForSpectralSearching", "IsUseCcsForFilteringCandidates", "AllProcess", "FormulaFinder",
            "StructureFinder", "TryTopNMolecularFormulaSearch", "FseaRelativeAbundanceCutOff", "FseanonsignificantDef",
            "FseaPvalueCutOff", "IsMmnLocalCytoscape", "IsMmnMsdialOutput", "IsMmnFormulaBioreaction",
            "IsMmnRetentionRestrictionUsed", "IsMmnOntologySimilarityUsed", "MmnMassTolerance", "MmnRelativeCutoff",
            "MmnMassSimilarityCutOff", "MmnRtTolerance", "MmnOntologySimilarityCutOff", "MmnOutputFolderPath",
            "FormulaPredictionTimeOut", "StructurePredictionTimeOut",
        };

        public static IReadOnlyCollection<string> Keys => KnownKeys;

        /// <summary>Every problem of the file, one line of text each; empty when there is none.</summary>
        public static List<string> Problems(string path) {
            if (!File.Exists(path)) {
                return new List<string> { "The method file does not exist: " + path };
            }
            var problems = new List<string>();
            var number = 0;
            foreach (var line in File.ReadLines(path)) {
                number++;
                // The reader takes only a line that starts with '#' for a comment.
                if (string.IsNullOrWhiteSpace(line) || line[0] == '#') {
                    continue;
                }
                var end = line.IndexOf('=');
                if (end < 0) {
                    problems.Add($"line {number} is not Key=Value: {line.Trim()}");
                    continue;
                }
                var key = line.Substring(0, end).TrimStart();
                var value = line.Substring(end + 1).Trim();
                if (DiagnosticRuleIni.TryRead(line, new MsfinderDiagnosticRuleSettings())) {
                    continue;
                }
                if (!KnownKeys.Contains(key)) {
                    problems.Add($"line {number} has an unknown key '{key}'{Suggestion(key)}");
                }
                else if (value.Equals("true", StringComparison.Ordinal) || value.Equals("false", StringComparison.Ordinal)) {
                    problems.Add($"line {number}: write {key}={(value == "true" ? "True" : "False")}, with a capital letter");
                }
            }
            return problems;
        }

        private static string Suggestion(string key) {
            var closest = KnownKeys.Select(known => new { Known = known, Distance = Distance(known.ToLowerInvariant(), key.Trim().ToLowerInvariant()) })
                .OrderBy(k => k.Distance).ThenBy(k => k.Known, StringComparer.Ordinal).First();
            return closest.Distance <= 2 ? $"; did you mean {closest.Known}?" : string.Empty;
        }

        /// <summary>The number of single letters to insert, delete or replace to turn one text into the other.</summary>
        private static int Distance(string a, string b) {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (var i = 1; i <= a.Length; i++) {
                var diagonal = row[0];
                row[0] = i;
                for (var j = 1; j <= b.Length; j++) {
                    var replace = diagonal + (a[i - 1] == b[j - 1] ? 0 : 1);
                    diagonal = row[j];
                    row[j] = Math.Min(replace, Math.Min(row[j], row[j - 1]) + 1);
                }
            }
            return row[b.Length];
        }
    }
}
