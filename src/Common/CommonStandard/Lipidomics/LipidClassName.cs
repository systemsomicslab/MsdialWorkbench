using CompMs.Common.Enum;
using CompMs.Common.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CompMs.Common.Lipidomics
{
    /// <summary>Class prefixes for annotation results. Library identifiers and EAD database keys stay unchanged.</summary>
    public static class LipidClassName
    {
        private static readonly Dictionary<LbmClass, (string Legacy, string Display)> Prefixes = new()
        {
            [LbmClass.NATau] = ("NATau", "NAT"),
            [LbmClass.PEtOH] = ("PEtOH", "PEth"),
            [LbmClass.MLCL] = ("MLCL", "LCL"),
            [LbmClass.LDGTS] = ("LDGTS", "MGTS"),
            [LbmClass.LDGCC] = ("LDGCC", "MGCC"),
            [LbmClass.LDGTA] = ("LDGTA", "MGTA"),
            [LbmClass.PMeOH] = ("PMeOH", "PMe"),
            [LbmClass.PBtOH] = ("PBtOH", "PBut"),
            [LbmClass.BisMeLPA] = ("BisMeLPA", "LPA-Me2"),
            [LbmClass.bmPC] = ("bmPC", "PC-betaMe"),
            [LbmClass.HexCer_NS] = ("HexCer", "Hex-Cer"),
            [LbmClass.HexCer_NDS] = ("HexCer", "Hex-Cer"),
            [LbmClass.HexCer_AP] = ("HexCer", "Hex-Cer"),
            [LbmClass.HexCer_HS] = ("HexCer", "Hex-Cer"),
            [LbmClass.HexCer_HDS] = ("HexCer", "Hex-Cer"),
            [LbmClass.HexCer_EOS] = ("HexCer", "Hex-Cer"),
            [LbmClass.SHexCer] = ("SHexCer", "SHex-Cer"),
            [LbmClass.AHexCer] = ("AHexCer", "AHex-Cer"),
            [LbmClass.ASHexCer] = ("ASHexCer", "ASHex-Cer"),
            [LbmClass.PE_Cer] = ("PE-Cer", "CerPE"),
            [LbmClass.PI_Cer] = ("PI-Cer", "IPC"),
            [LbmClass.MMPE] = ("MMPE", "PE-NMe"),
            [LbmClass.DMPE] = ("DMPE", "PE-NMe2"),
            [LbmClass.PC_d5] = ("PC_d5", "PC[D5]"),
            [LbmClass.PE_d5] = ("PE_d5", "PE[D5]"),
            [LbmClass.PG_d5] = ("PG_d5", "PG[D5]"),
            [LbmClass.PS_d5] = ("PS_d5", "PS[D5]"),
            [LbmClass.PI_d5] = ("PI_d5", "PI[D5]"),
            [LbmClass.DG_d5] = ("DG_d5", "DG[D5]"),
            [LbmClass.TG_d5] = ("TG_d5", "TG[D5]"),
            [LbmClass.SM_d9] = ("SM_d9", "SM[D9]"),
            [LbmClass.CE_d7] = ("CE_d7", "CE[D7]"),
            [LbmClass.LPC_d5] = ("LPC_d5", "LPC[D5]"),
            [LbmClass.LPE_d5] = ("LPE_d5", "LPE[D5]"),
            [LbmClass.LPG_d5] = ("LPG_d5", "LPG[D5]"),
            [LbmClass.LPS_d5] = ("LPS_d5", "LPS[D5]"),
            [LbmClass.LPI_d5] = ("LPI_d5", "LPI[D5]"),
        };

        // Several HexCer subclasses share one prefix. The parser still determines the subclass.
        private static readonly Dictionary<string, string> ParserPrefixes = Prefixes.Values
            .Distinct().ToDictionary(pair => pair.Display, pair => pair.Legacy, StringComparer.Ordinal);

        // Library filters and RT models use the enum identifier, not necessarily the name prefix.
        private static readonly Dictionary<string, string> ClassAliases = BuildClassAliases();

        private static Dictionary<string, string> BuildClassAliases()
        {
            var aliases = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["LPE-N"] = "LNAPE", ["LPE-N[FA]"] = "LNAPE",
                ["LPS-N"] = "LNAPS", ["LPS-N[FA]"] = "LNAPS",
                ["Cer_d7"] = "Cer_NS_d7", ["Cer-NS_d7"] = "Cer_NS_d7",
                ["Cer-AH_d9"] = "Cer_AH_d9", ["Cer-NH_d9"] = "Cer_NH_d9",
            };
            foreach (var entry in Prefixes)
            {
                var id = entry.Key.ToString();
                var (legacy, display) = entry.Value;
                // HexCer alone does not identify a subclass. Keep the supplied NS, AP, EOS, etc.
                if (id.StartsWith("HexCer_", StringComparison.Ordinal))
                {
                    var suffix = id.Substring(legacy.Length + 1);
                    aliases[legacy + "-" + suffix] = id;
                    aliases[display + "-" + suffix] = id;
                    aliases[display + "_" + suffix] = id;
                }
                else
                {
                    aliases[legacy] = id;
                    aliases[display] = id;
                }
            }
            return aliases;
        }

        public static string NormalizeClassName(string name)
        {
            return name != null && ClassAliases.TryGetValue(name, out var id) ? id : name;
        }

        // An exported annotation can contain an older species total. Rebuild it from the detail.
        internal static string GetDetailName(string name, out string species)
        {
            name = name.Trim();
            const string unsettled = "Unsettled:";
            if (name.StartsWith(unsettled, StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(unsettled.Length).TrimStart();
            }
            name = AnnotationName.WithoutPrefix(name);
            var separator = name.IndexOf('|');
            species = separator < 0 ? null : name.Substring(0, separator).TrimEnd();
            return separator < 0 ? name : name.Substring(separator + 1).TrimStart();
        }

        public static string ToDisplayName(LbmClass lipidClass, string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            // Legacy MSP headers counted one extra oxygen. Keep the esterified chain unchanged.
            if (lipidClass is LbmClass.GDCAE or LbmClass.GLCAE or LbmClass.TDCAE or LbmClass.TLCAE)
            {
                var header = LipidClassDictionary.Default.LbmItems[lipidClass].DisplayName;
                var conjugate = lipidClass is LbmClass.GDCAE or LbmClass.GLCAE ? "G(ly)?" : "T(au)?";
                return Regex.Replace(name, @"^BA 24:1;O[234];" + conjugate + "(?=/|$)", header);
            }
            if (name.Contains("OH)"))
            {
                // A hydroxyl carrying an additional fatty acid denotes an ester, not a free OH.
                name = Regex.Replace(name, @";?\((\d+)OH\)(?=\(FA )", ";$1O");
                name = Regex.Replace(name, @";?\((\d+OH(?:,\d+OH)*)\)", ";$1");
            }
            if (lipidClass is LbmClass.AHexBRS or LbmClass.AHexCAS or LbmClass.AHexCS
                or LbmClass.AHexSIS or LbmClass.AHexSTS)
            {
                return name.Replace(";Hex;FA ", ";Hex;FA");
            }
            if (lipidClass == LbmClass.Cer_NS_d7)
            {
                // D7 labels the sphingoid base. For species names the label follows the total.
                return Regex.Replace(name, @"^Cer(?:_d7)? ([^/|\[]+)(?=/|$)", "Cer $1[D7]");
            }
            if (lipidClass == LbmClass.ASM)
            {
                // A partial assignment has only the combined ceramide and the ester chain.
                return Regex.Replace(name, @"^(SM [^/|]+?)(/[^/|]+)?\(FA (\d+:\d+)\)$", "$1(FA$3)$2");
            }
            if (lipidClass == LbmClass.Cer_AH_d9 || lipidClass == LbmClass.Cer_NH_d9)
            {
                // The label belongs to the N-acyl chain, or to the total when chains are unresolved.
                if (name.StartsWith("Cer_d9 ", StringComparison.Ordinal))
                {
                    name = "Cer " + name.Substring("Cer_d9 ".Length);
                }
                return name.StartsWith("Cer ", StringComparison.Ordinal) && !name.EndsWith("[D9]", StringComparison.Ordinal)
                    ? name + "[D9]" : name;
            }
            if (lipidClass == LbmClass.LNAPE || lipidClass == LbmClass.LNAPS)
            {
                var header = lipidClass == LbmClass.LNAPE ? "LPE-N" : "LPS-N";
                if (name.StartsWith(header + " (FA", StringComparison.Ordinal))
                {
                    return Regex.Replace(name, @"^(\S+) \(FA( \d+:\d+)?\)\s*(?=\d+:)", "$1[FA$2] ");
                }
                // Both the class-only annotation and the reconstructed library total lack the FA group.
                if (Regex.IsMatch(name, @"^(?:" + header + "|" + lipidClass + @") \d+:\d+$"))
                {
                    return header + "[FA]" + name.Substring(name.IndexOf(' '));
                }
                return name;
            }
            if (!Prefixes.TryGetValue(lipidClass, out var prefix)
                || !name.StartsWith(prefix.Legacy + " ", StringComparison.Ordinal))
            {
                return name;
            }
            return prefix.Display + name.Substring(prefix.Legacy.Length);
        }

        // Keep the N-acyl group intact before the existing parsers split at the first space.
        internal static string NormalizeNAcylName(string name)
        {
            if (name.StartsWith("LPE-N[FA", StringComparison.Ordinal) || name.StartsWith("LPS-N[FA", StringComparison.Ordinal))
            {
                return Regex.Replace(name, @"^(LP[ES]-N)\[FA( \d+:\d+)?\] (?=\d+:)", "$1 (FA$2)");
            }
            return name;
        }

        // Interpret the position before splitting off the ester chain. Standalone ;3O still means three oxygens.
        internal static string NormalizeEsterPosition(string name)
        {
            return name.Contains("O(FA ")
                ? Regex.Replace(name, @";(\d+)O(?=\(FA )", "($1OH)")
                : name;
        }

        internal static string NormalizeCeramideD7(string name)
        {
            return name.StartsWith("Cer ", StringComparison.Ordinal)
                ? Regex.Replace(name, @"^Cer ([^/|]+?)\[D7\](?=/|\||$)", "Cer_d7 $1")
                : name;
        }

        // Existing chain parsers expect the ester last, after the optional N-acyl chain.
        internal static string NormalizeAsm(string name)
        {
            return name.StartsWith("SM ", StringComparison.Ordinal)
                ? Regex.Replace(name, @"^(SM [^/|]+?)\(FA(\d+:\d+)\)(/[^/|]+)?$", "$1$3(FA $2)")
                : name;
        }

        internal static string NormalizeCeramideD9(string name)
        {
            return name.StartsWith("Cer ", StringComparison.Ordinal) && name.EndsWith("[D9]", StringComparison.Ordinal)
                ? "Cer_d9 " + name.Substring("Cer ".Length, name.Length - "Cer ".Length - "[D9]".Length)
                : name;
        }

        // The sterol and retention-time parsers use a space to separate the acyl chain.
        internal static string NormalizeAsg(string name)
        {
            return name.StartsWith("ASG ", StringComparison.Ordinal)
                ? Regex.Replace(name, @";Hex;FA(?=\d+:)", ";Hex;FA ")
                : name;
        }

        public static string ToParserName(string name)
        {
            name = NormalizeAsg(name);
            name = NormalizeCeramideD7(name);
            name = NormalizeAsm(name);
            name = NormalizeCeramideD9(name);
            name = NormalizeNAcylName(name);
            name = NormalizeEsterPosition(name);
            if (name.Contains("OH"))
            {
                name = Regex.Replace(name, @";(\d+OH(?:,\d+OH)*)", "($1)");
            }
            var space = name.IndexOf(' ');
            return space > 0 && ParserPrefixes.TryGetValue(name.Substring(0, space), out var legacy)
                ? legacy + name.Substring(space)
                : name;
        }

        public static string FormatAnnotation(LipidMolecule molecule)
        {
            var species = ToDisplayName(molecule.LipidClass, molecule.SublevelLipidName);
            var detail = ToDisplayName(molecule.LipidClass, molecule.LipidName);
            return species == detail ? species : species + "|" + detail;
        }
    }
}
