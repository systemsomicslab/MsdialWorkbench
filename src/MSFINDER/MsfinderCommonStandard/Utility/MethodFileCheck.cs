using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CompMs.Common.Utility;
using Rfx.Riken.OsakaUniv;
using Riken.Metabolomics.MsfinderCommon.DiagnosticRules;
using Riken.Metabolomics.MsfinderCommon.OrganismContext;

namespace Riken.Metabolomics.MsfinderCommon.Utility
{
    /// <summary>
    /// Finds what <see cref="MsFinderIniParcer.Read"/> passes over without a word in a settings file: a line
    /// whose key it does not know, a value it cannot read, and a structure library that is not there. The
    /// console asks this before a run, so that a typing error stops it instead of leaving a default in place.
    /// </summary>
    public static class MethodFileCheck
    {
        // The keys MsFinderIniParcer reads or writes, by what it expects of the value, without the DiagnosticRule
        // keys, which check themselves. CanExcuteMS1AdductSearch is written but has no effect.
        private static readonly HashSet<string> SwitchKeys = KeySet(
            "LewisAndSeniorCheck", "CommonRange", "ExtendedRange", "ExtremeRange", "ElementProbabilityCheck", "Ocheck",
            "Ncheck", "Pcheck", "Scheck", "Fcheck", "ClCheck", "BrCheck", "Icheck", "SiCheck", "IsTmsMeoxDerivative",
            "CanExcuteMS1AdductSearch", "CanExcuteMS2AdductSearch", "IsUseEiFragmentDB", "MinesNeverUse",
            "MinesOnlyUseForNecessary", "MinesAllways", "PubChemNeverUse", "PubChemOnlyUseForNecessary",
            "PubChemAllways", "HMDB", "YMDB", "PubChem", "SMPDB", "UNPD", "ChEBI", "PlantCyc", "KNApSAcK", "BMDB",
            "FooDB", "ECMDB", "DrugBank", "T3DB", "STOFF", "NANPDB", "LipidMAPS", "Urine", "Saliva", "Feces", "Serum",
            "Csf", "BLEXP", "NPA", "COCONUT", UserDefinedDbKey, "IsRunSpectralDbSearch",
            "IsRunInSilicoFragmenterSearch", "IsPrecursorOrientedSearch", "IsUseInternalExperimentalSpectralDb",
            "IsUseInSilicoSpectralDbForLipids", "IsUseUserDefinedSpectralDb", "IsUsePredictedRtForStructureElucidation",
            "IsUseRtInchikeyLibrary", "IsUseXlogpPrediction", "IsUseRtForFilteringCandidates",
            "IsUseExperimentalRtForSpectralSearching", "IsUsePredictedCcsForStructureElucidation",
            "IsUseCcsInchikeyAdductLibrary", "IsUseExperimentalCcsForSpectralSearching",
            "IsUseCcsForFilteringCandidates", "AllProcess", "FormulaFinder", "StructureFinder", "IsMmnLocalCytoscape",
            "IsMmnMsdialOutput", "IsMmnFormulaBioreaction", "IsMmnRetentionRestrictionUsed",
            "IsMmnOntologySimilarityUsed");

        private static readonly HashSet<string> NumberKeys = KeySet(
            "Ms1Tolerance", "IsotopicAbundanceTolerance", "Ms2Tolerance", "RelativeAbundanceCutOff",
            "StructureScoreCutOff", "MassRangeMin", "MassRangeMax", "ScoreCutOffForSpectralMatch",
            "Coeff_RtPrediction", "Intercept_RtPrediction", "RtToleranceForStructureElucidation",
            "RtToleranceForSpectralSearching", "CcsToleranceForStructureElucidation", "CcsToleranceForSpectralSearching",
            "FseaRelativeAbundanceCutOff", "FseaPvalueCutOff", "MmnMassTolerance", "MmnRelativeCutoff",
            "MmnMassSimilarityCutOff", "MmnRtTolerance", "MmnOntologySimilarityCutOff", "FormulaPredictionTimeOut",
            "StructurePredictionTimeOut");

        private static readonly HashSet<string> WholeNumberKeys = KeySet(
            "MinimumTmsCount", "MinimumMeoxCount", "FormulaMaximumReportNumber", "TreeDepth",
            "StructureMaximumReportNumber", "TryTopNMolecularFormulaSearch");

        private static readonly HashSet<string> TextKeys = KeySet(
            ToleranceUnitKey, "MS2PositiveAdductIonList", "MS2NegativeAdductIonList", "MS1PositiveAdductIonList",
            "MS1NegativeAdductIonList", UserDefinedDbPathKey, StructureDbKey, FormulaDbKey, "UserDefinedSpectralDbFilePath", "SolventType",
            "RtInChIKeyDictionaryFilepath", "RtSmilesDictionaryFilepath", "RtPredictionSummaryReport", "RetentionType",
            "CcsAdductInChIKeyDictionaryFilepath", "FseanonsignificantDef", "MmnOutputFolderPath");

        private const string ToleranceUnitKey = "MassToleranceType";
        private const string UserDefinedDbKey = "IsUserDefinedDB";
        private const string UserDefinedDbPathKey = "UserDefinedDbFilePath";
        private const string StructureDbKey = "StructureDbFileName";
        private const string FormulaDbKey = "FormulaDbFileName";

        public static IReadOnlyCollection<string> Switches => SwitchKeys;
        public static IReadOnlyCollection<string> Numbers => NumberKeys;
        public static IReadOnlyCollection<string> WholeNumbers => WholeNumberKeys;
        public static IReadOnlyCollection<string> Texts => TextKeys;

        private static readonly string[] KnownKeys = SwitchKeys.Concat(NumberKeys).Concat(WholeNumberKeys).Concat(TextKeys).ToArray();

        private static HashSet<string> KeySet(params string[] keys) => new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);

        /// <summary>Every problem of the file, one line of text each; empty when there is none.</summary>
        public static List<string> Problems(string path) {
            if (!File.Exists(path)) {
                return new List<string> { "The method file does not exist: " + path };
            }
            var problems = new List<string>();
            var number = 0;
            var isUserDefinedDb = false;
            var userDefinedDbPath = string.Empty;
            var organism = new MsfinderOrganismContextSettings();
            // In the encoding of the reader, so that a path is checked as the program will see it.
            foreach (var line in File.ReadLines(path, Encoding.ASCII)) {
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
                if (DiagnosticRuleIni.TryRead(line, new MsfinderDiagnosticRuleSettings()) || OrganismContextIni.TryRead(line, organism)) {
                    continue;
                }
                var problem = ProblemOf(key, value);
                if (problem != null) {
                    problems.Add($"line {number}{problem}");
                }
                if (key.Equals(UserDefinedDbKey, StringComparison.OrdinalIgnoreCase)) {
                    isUserDefinedDb = value.Equals("True", StringComparison.OrdinalIgnoreCase);
                }
                else if (key.Equals(UserDefinedDbPathKey, StringComparison.OrdinalIgnoreCase)) {
                    userDefinedDbPath = value;
                }
            }
            // The program would leave the library out and say nothing. The GUI refuses the same settings.
            if (isUserDefinedDb && userDefinedDbPath.Length == 0) {
                problems.Add($"{UserDefinedDbKey}=True needs the file of your structure library in {UserDefinedDbPathKey}");
            }
            else if (isUserDefinedDb && !File.Exists(userDefinedDbPath)) {
                problems.Add($"the structure library of {UserDefinedDbPathKey} does not exist: {userDefinedDbPath}"
                    + (userDefinedDbPath.Contains("?") ? "; a path with other than English letters is only read from a method file saved as UTF-8 with BOM" : string.Empty));
            }
            problems.AddRange(OrganismContextIni.Problems(organism));
            return problems;
        }

        /// <summary>What is wrong with one setting, to be put after the line number; null when nothing is.</summary>
        private static string ProblemOf(string key, string value) {
            if (SwitchKeys.Contains(key)) {
                if (value.Equals("true", StringComparison.Ordinal) || value.Equals("false", StringComparison.Ordinal)) {
                    return $": write {key}={(value == "true" ? "True" : "False")}, with a capital letter";
                }
                return value.Equals("True", StringComparison.OrdinalIgnoreCase) || value.Equals("False", StringComparison.OrdinalIgnoreCase)
                    ? null : $": {key} is True or False, not '{value}'";
            }
            if (NumberKeys.Contains(key)) {
                return DecimalText.TryParse(value, out double _) ? null : $": {key} is a number, not '{value}'";
            }
            if (WholeNumberKeys.Contains(key)) {
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? null : $": {key} is a whole number, not '{value}'";
            }
            if (!TextKeys.Contains(key)) {
                return $" has an unknown key '{key}'{Suggestion(key)}";
            }
            var database = key.Equals(StructureDbKey, StringComparison.OrdinalIgnoreCase) ? LocalDatabase.Structure
                : key.Equals(FormulaDbKey, StringComparison.OrdinalIgnoreCase) ? LocalDatabase.Formula : null;
            var missing = database?.Problem(value);
            if (missing != null) {
                return ": " + missing;
            }
            // The reader takes everything without "Da" for Ppm, also "da".
            return key.Equals(ToleranceUnitKey, StringComparison.OrdinalIgnoreCase) && value != "Da" && !value.Equals("Ppm", StringComparison.OrdinalIgnoreCase)
                ? $": {key} is Da or Ppm, not '{value}'" : null;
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
