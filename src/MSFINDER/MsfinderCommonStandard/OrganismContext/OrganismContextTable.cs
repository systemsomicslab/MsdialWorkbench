using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Riken.Metabolomics.MsfinderCommon.OrganismContext
{
    /// <summary>What the organism table says about one candidate structure.</summary>
    public sealed class OrganismContextScore
    {
        public OrganismContextScore(double score, string basis, string reportedIn, string reference) {
            Score = score;
            Basis = basis;
            ReportedIn = reportedIn;
            Reference = reference;
        }

        /// <summary>The points added to the total score, from 0 to <see cref="OrganismContextTable.MaximumScore"/>.</summary>
        public double Score { get; }
        /// <summary>The scaffold or ontology that gave the points, with its counts; empty when there are none.</summary>
        public string Basis { get; }
        /// <summary>The closest level the structure itself is reported in: species, genus, family or empty. Not scored.</summary>
        public string ReportedIn { get; }
        /// <summary>The DOI of one such report, or empty.</summary>
        public string Reference { get; }
    }

    /// <summary>
    /// The reports of structures in organisms, reduced to what one organism needs. A candidate gets points when its
    /// scaffold or its ontology is more frequent in the organism's family than in the whole table. A report of the
    /// candidate itself is returned as evidence but gives no points: in the evaluation that lowered the rank of
    /// structures the table does not know.
    /// </summary>
    public sealed class OrganismContextTable
    {
        public const string Magic = "#MSFINDER-ORGANISM-TABLE";
        public const string Version = "1";

        // Fixed before the confirmation run; see docs/msfinder-organism-context.md.
        private const double Cap = 0.25;
        private const double ScaffoldShare = 0.4;
        private const double OntologyShare = 0.2;
        private const double PriorReports = 20.0;
        private const double FullLift = 4.0;

        public const double MaximumScore = Cap * ScaffoldShare;

        private static readonly string[] LevelNames = { "", "family", "genus", "species" };

        private readonly Dictionary<string, Structure> structures = new Dictionary<string, Structure>();
        private readonly Dictionary<string, Report> reports = new Dictionary<string, Report>();
        private readonly Dictionary<string, Count> ontologies = new Dictionary<string, Count>(StringComparer.Ordinal);
        private readonly List<string> scaffolds = new List<string>();
        private Count[] scaffoldCounts = new Count[0];
        private int total;

        private OrganismContextTable() { }

        /// <summary>The name as it was asked for.</summary>
        public string Organism { get; private set; }
        /// <summary>What the name was found as: species, genus or family.</summary>
        public string FoundAs { get; private set; }
        /// <summary>True when the name has more than one word but the table has only the genus.</summary>
        public bool IsSpeciesUnknown { get; private set; }
        /// <summary>Empty when the name is a genus or a family.</summary>
        public string Species { get; private set; }
        /// <summary>Empty when the name is a family.</summary>
        public string Genus { get; private set; }
        public string Family { get; private set; }
        /// <summary>The number of structure-organism pairs of the family.</summary>
        public int FamilyReports { get; private set; }
        /// <summary>The number of structure-organism pairs of the table.</summary>
        public int TotalReports => total;
        public string Source { get; private set; } = string.Empty;
        public string Sha256 { get; private set; }

        /// <summary>Reads the table for one organism. Returns null, with the reason, when the file or the name cannot be used.</summary>
        public static OrganismContextTable Load(string path, string organism, out string error) {
            var table = new OrganismContextTable { Organism = organism };
            try {
                using (var file = File.OpenRead(path))
                using (var sha256 = SHA256.Create()) {
                    table.Sha256 = BitConverter.ToString(sha256.ComputeHash(file)).Replace("-", string.Empty).ToLowerInvariant();
                    file.Position = 0;
                    using (var unpacked = new GZipStream(file, CompressionMode.Decompress))
                    using (var reader = new StreamReader(unpacked, Encoding.ASCII)) {
                        error = table.Read(reader);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is FormatException
                || ex is IndexOutOfRangeException || ex is ArgumentOutOfRangeException || ex is OverflowException) {
                error = "The organism table cannot be read: " + ex.Message;
            }
            return error is null ? table : null;
        }

        /// <summary>Looks up a candidate by the first block of its InChIKey and by its ontology.</summary>
        public OrganismContextScore Evaluate(string inchikey, string ontology) {
            var block = inchikey is null ? string.Empty : inchikey.Split('-')[0];
            var best = 0.0;
            var basis = string.Empty;
            if (structures.TryGetValue(block, out var structure) && structure.Scaffold >= 0) {
                var count = scaffoldCounts[structure.Scaffold];
                best = ScaffoldShare * Lift(count);
                if (best > 0) basis = Describe("scaffold " + scaffolds[structure.Scaffold], count);
            }
            if (!string.IsNullOrEmpty(ontology) && ontologies.TryGetValue(ontology, out var ontologyCount)) {
                var share = OntologyShare * Lift(ontologyCount);
                if (share > best) {
                    best = share;
                    basis = Describe("ontology " + ontology, ontologyCount);
                }
            }
            return reports.TryGetValue(block, out var report)
                ? new OrganismContextScore(Cap * best, basis, LevelNames[report.Level], report.Reference)
                : new OrganismContextScore(Cap * best, basis, string.Empty, string.Empty);
        }

        /// <summary>
        /// 0 to 1: the binary logarithm of how much more frequent something is in the family than in the whole table, with
        /// the frequency in the family drawn to that of the table by the weight of <see cref="PriorReports"/> reports.
        /// </summary>
        private double Lift(Count count) {
            if (count is null || count.InFamily == 0) return 0.0;
            var expected = (double)count.InAll / total;
            var observed = (count.InFamily + PriorReports * expected) / (FamilyReports + PriorReports);
            return Math.Min(1.0, Math.Max(0.0, Math.Log(observed / expected, 2.0) / FullLift));
        }

        private string Describe(string what, Count count) {
            return string.Format(CultureInfo.InvariantCulture, "{0}: {1} of {2} reports in {3}, {4} of {5} in all",
                what, count.InFamily, FamilyReports, Family, count.InAll, total);
        }

        private string Read(TextReader reader) {
            var first = (reader.ReadLine() ?? string.Empty).Split('\t');
            if (first[0] != Magic) return "The organism table is not a file made by make_table.py.";
            if (first.Length < 2 || first[1] != Version) return "The organism table has another format version than " + Version + ".";

            var taxa = new List<Taxon>();
            byte[] levels = null;
            bool[] inFamily = null;
            var isComplete = false;
            string line;
            while ((line = reader.ReadLine()) != null) {
                var f = line.Split('\t');
                switch (f[0]) {
                    case "#source":
                        Source = f[1];
                        break;
                    case "#end":
                        isComplete = Number(f[1]) == total;
                        break;
                    case "T":
                        if (Number(f[1]) != taxa.Count) return "The organism table is damaged: " + line;
                        taxa.Add(new Taxon { Name = f[2], Species = f[3], Genus = f[4], Family = f[5] });
                        break;
                    case "F":
                        if (Number(f[1]) != scaffolds.Count) return "The organism table is damaged: " + line;
                        scaffolds.Add(f[2]);
                        break;
                    case "S":
                        structures[f[1]] = new Structure { Scaffold = f[2] == "" ? -1 : Number(f[2]), Ontology = f[3] };
                        break;
                    case "O":
                        if (levels is null) {
                            var problem = Find(taxa);
                            if (problem != null) return problem;
                            levels = taxa.Select(LevelOf).ToArray();
                            inFamily = taxa.Select(taxon => taxon.Family == Family).ToArray();
                            scaffoldCounts = scaffolds.Select(_ => new Count()).ToArray();
                        }
                        Add(f[1], levels[Number(f[2])], inFamily[Number(f[2])], f[4]);
                        break;
                }
            }
            if (!isComplete) return "The organism table is not complete.";
            return levels is null ? "The organism table has no reports." : null;
        }

        private void Add(string block, byte level, bool inFamily, string reference) {
            total++;
            if (inFamily) FamilyReports++;
            if (structures.TryGetValue(block, out var structure)) {
                if (structure.Scaffold >= 0) scaffoldCounts[structure.Scaffold].Add(inFamily);
                if (structure.Ontology != "") {
                    if (!ontologies.TryGetValue(structure.Ontology, out var count)) ontologies.Add(structure.Ontology, count = new Count());
                    count.Add(inFamily);
                }
            }
            if (level > 0 && (!reports.TryGetValue(block, out var known) || known.Level < level || (known.Level == level && known.Reference == ""))) {
                reports[block] = new Report { Level = level, Reference = reference };
            }
        }

        /// <summary>3 to 0: same species, genus, family, or none. A taxon without a family can match by its species or genus.</summary>
        private byte LevelOf(Taxon taxon) {
            if (Species != "" && taxon.Species == Species) return 3;
            if (Genus != "" && taxon.Genus == Genus && (taxon.Family == Family || taxon.Family == "")) return 2;
            return taxon.Family == Family ? (byte)1 : (byte)0;
        }

        /// <summary>
        /// Finds the name as a species, then as a genus; a single word as a family first, because taxa known only by their
        /// family have its name as their genus. An author name after the species is allowed.
        /// Returns the problem, or null.
        /// </summary>
        private string Find(List<Taxon> taxa) {
            var words = Organism.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return "The name of the organism is empty.";
            if (words.Length > 1) {
                foreach (var name in new[] { string.Join(" ", words), words[0] + " " + words[1] }) {
                    var species = taxa.Where(t => t.Species != "" && (Same(t.Name, name) || Same(t.Species, name))).ToList();
                    if (species.Count > 0) return Take("species", species);
                }
            }
            else {
                var family = taxa.Where(t => Same(t.Family, words[0])).ToList();
                if (family.Count > 0) return Take("family", family);
            }
            var genus = taxa.Where(t => Same(t.Genus, words[0])).ToList();
            IsSpeciesUnknown = words.Length > 1;
            if (genus.Count > 0) return Take("genus", genus);
            return $"The organism table does not know '{Organism}'. Write a species, genus or family name, such as Arabidopsis thaliana, Arabidopsis or Brassicaceae.";
        }

        private string Take(string rank, List<Taxon> found) {
            var families = found.Select(t => t.Family).Where(f => f != "").Distinct().OrderBy(f => f, StringComparer.Ordinal).ToList();
            if (families.Count == 0) return $"The organism table has no family for '{Organism}'. Write the name of its family or of a related genus.";
            if (families.Count > 1) return $"'{Organism}' is in more than one family of the organism table ({string.Join(", ", families)}). Write the name of the family.";
            var taxon = found.First(t => t.Family != "");
            FoundAs = rank;
            Family = taxon.Family;
            Genus = rank == "family" ? string.Empty : taxon.Genus;
            Species = rank == "species" ? taxon.Species : string.Empty;
            return null;
        }

        private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

        private static int Number(string text) => int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);

        private sealed class Taxon
        {
            public string Name, Species, Genus, Family;
        }

        private sealed class Structure
        {
            public int Scaffold;
            public string Ontology;
        }

        private sealed class Report
        {
            public byte Level;
            public string Reference;
        }

        private sealed class Count
        {
            public int InFamily;
            public int InAll;

            public void Add(bool inFamily) {
                InAll++;
                if (inFamily) InFamily++;
            }
        }
    }
}
