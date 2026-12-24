using Riken.Metabolomics.StructureFinder.Result;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Riken.Metabolomics.MsfinderCommon.OrganismContext
{
    /// <summary>One candidate with its place in the list before and after the organism score.</summary>
    public sealed class OrganismRankedResult
    {
        internal OrganismRankedResult(FragmenterResult result, OrganismContextScore organism, int rankWithoutOrganism) {
            Result = result;
            Organism = organism;
            RankWithoutOrganism = rankWithoutOrganism;
        }

        public FragmenterResult Result { get; }
        public OrganismContextScore Organism { get; }
        public int RankWithoutOrganism { get; }
        public int Rank { get; internal set; }
        public double TotalScore => Result.TotalScore + Organism.Score;

        /// <summary>The columns of <see cref="OrganismContextExport.Columns"/>, each after a tab.</summary>
        public string Columns => "\t" + string.Join("\t",
            Rank.ToString(CultureInfo.InvariantCulture),
            RankWithoutOrganism.ToString(CultureInfo.InvariantCulture),
            TotalScore.ToString("F4", CultureInfo.InvariantCulture),
            Organism.Score.ToString("F4", CultureInfo.InvariantCulture),
            Organism.Basis, Organism.ReportedIn, Organism.Reference);
    }

    public static class OrganismContextExport
    {
        /// <summary>The columns added to the structure result table. "Total score" stays the score without the organism.</summary>
        public const string Columns = "\tRank with organism\tRank without organism\tTotal score with organism\tOrganism score\tOrganism score basis\tReported in\tReport";

        /// <summary>
        /// Ranks the candidates of one spectrum, given in the order of their total score, by total score and organism score.
        /// Candidates without a positive total score are left out, as in the table without an organism.
        /// </summary>
        public static List<OrganismRankedResult> Rank(OrganismContextTable table, IEnumerable<FragmenterResult> results) {
            var ranked = results.Where(result => !(result.TotalScore <= 0))
                .Select((result, i) => new OrganismRankedResult(result, table.Evaluate(result.Inchikey, result.Ontology), i + 1))
                .OrderByDescending(candidate => candidate.TotalScore).ToList();
            for (var i = 0; i < ranked.Count; i++) {
                ranked[i].Rank = i + 1;
            }
            return ranked;
        }

        /// <summary>What was used, beside the result table: the organism as it was found, and the table.</summary>
        public static void WriteRun(string path, OrganismContextTable table, string tableFilePath) {
            using (var writer = new StreamWriter(path)) {
                foreach (var line in Describe(table)) {
                    writer.WriteLine(line);
                }
                writer.WriteLine("Table file: " + Path.GetFileName(tableFilePath));
                writer.WriteLine("Table SHA-256: " + table.Sha256);
                writer.WriteLine("Highest organism score: " + OrganismContextTable.MaximumScore.ToString(CultureInfo.InvariantCulture));
                writer.WriteLine("Note: a benefit was measured for plant compounds only, not for animals or human.");
            }
        }

        public static IEnumerable<string> Describe(OrganismContextTable table) {
            yield return "Organism: " + table.Organism + ", found as the " + table.FoundAs + " "
                + (table.FoundAs == "species" ? table.Species : table.FoundAs == "genus" ? table.Genus : table.Family)
                + (table.FoundAs == "family" ? string.Empty : ", family " + table.Family);
            if (table.IsSpeciesUnknown) {
                yield return "Warning: the table does not have this species. Check that " + table.Family
                    + " is its family; an animal and a plant can have the same genus name.";
            }
            yield return string.Format(CultureInfo.InvariantCulture, "Reports in the family: {0} of {1}", table.FamilyReports, table.TotalReports);
            yield return "Table source: " + table.Source;
        }
    }
}
