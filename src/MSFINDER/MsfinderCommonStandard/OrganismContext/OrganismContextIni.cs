using Rfx.Riken.OsakaUniv;
using System;
using System.Collections.Generic;
using System.IO;

namespace Riken.Metabolomics.MsfinderCommon.OrganismContext
{
    /// <summary>
    /// Reads and writes the organism settings in MSFINDER.INI. Nothing is written while both are empty, so a settings
    /// file without them keeps its bytes.
    /// </summary>
    public static class OrganismContextIni
    {
        public const string BlockHeader = "#Organism of the sample (console, experimental)";
        public const string NameKey = "OrganismContextName";
        public const string TableKey = "OrganismContextTable";

        /// <summary>Takes one settings line when it is one of the two keys; false for any other line.</summary>
        public static bool TryRead(string line, MsfinderOrganismContextSettings settings) {
            if (settings is null) throw new ArgumentNullException(nameof(settings));
            if (Value(line, NameKey) is string name) {
                settings.Name = name;
                return true;
            }
            if (Value(line, TableKey) is string path) {
                settings.TableFilePath = path;
                return true;
            }
            return false;
        }

        public static void Write(TextWriter writer, MsfinderOrganismContextSettings settings) {
            if (writer is null) throw new ArgumentNullException(nameof(writer));
            if (settings is null || (settings.Name == "" && settings.TableFilePath == "")) return;

            writer.WriteLine(BlockHeader);
            writer.WriteLine(NameKey + "=" + settings.Name);
            writer.WriteLine(TableKey + "=" + settings.TableFilePath);
            writer.WriteLine();
        }

        /// <summary>What stops a run with these settings before anything is loaded; empty when nothing does.</summary>
        public static IEnumerable<string> Problems(MsfinderOrganismContextSettings settings) {
            if (!settings.IsOn) yield break;
            if (settings.TableFilePath == "") {
                yield return $"{NameKey} needs the file of the organism table in {TableKey}";
            }
            else if (!File.Exists(settings.TableFilePath)) {
                yield return $"the organism table of {TableKey} does not exist: {settings.TableFilePath}";
            }
        }

        private static string Value(string line, string key) {
            return line != null && line.Length > key.Length && line[key.Length] == '=' && line.StartsWith(key, StringComparison.OrdinalIgnoreCase)
                ? line.Substring(key.Length + 1).Trim() : null;
        }
    }
}
