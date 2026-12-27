using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CompMs.Common.MessagePack;
using Rfx.Riken.OsakaUniv;

namespace Riken.Metabolomics.MsfinderCommon.Utility
{
    /// <summary>
    /// The structure database or the formula database, each one file of the Resources folder. A setting names the
    /// file; an empty setting means the file MS-FINDER is shipped with.
    /// </summary>
    public sealed class LocalDatabase
    {
        public static readonly LocalDatabase Structure = new LocalDatabase("structure database", "ExistStructureLib");
        public static readonly LocalDatabase Formula = new LocalDatabase("formula database", "ExistFormulaLib");

        private static readonly ConcurrentDictionary<string, string> ChecksumsOfReadFiles = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private readonly string _kind;
        private readonly string _folder;

        private LocalDatabase(string kind, string resourceKey) {
            _kind = kind;
            var path = FileStorageUtility.GetResourcesPath(resourceKey);
            _folder = Path.GetDirectoryName(path);
            ShippedFile = Path.GetFileName(path);
        }

        /// <summary>The name of the file an empty setting means.</summary>
        public string ShippedFile { get; }

        /// <summary>The names of the files a setting can name.</summary>
        public List<string> Files() {
            if (!Directory.Exists(_folder)) {
                return new List<string>();
            }
            return Directory.GetFiles(_folder).Select(Path.GetFileName)
                .Where(file => Path.GetExtension(file).Equals(Path.GetExtension(ShippedFile), StringComparison.OrdinalIgnoreCase) && !MessagePackMsFinderHandler.IsBinaryCopy(file))
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The path of the file a setting names, with or without the extension; null when there is no such file.</summary>
        public string Find(string setting) {
            if (string.IsNullOrWhiteSpace(setting)) {
                return Path.Combine(_folder, ShippedFile);
            }
            var name = setting.Trim();
            var found = Files().FirstOrDefault(file => file.Equals(name, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileNameWithoutExtension(file).Equals(name, StringComparison.OrdinalIgnoreCase));
            return found is null ? null : Path.Combine(_folder, found);
        }

        /// <summary>What to tell the user when there is no such file; null when there is one.</summary>
        public string Problem(string setting) {
            if (Find(setting) != null) {
                return null;
            }
            var files = Files();
            return $"there is no {_kind} '{setting}' in {_folder}; "
                + (files.Count == 0 ? "there is none at all" : "there is " + string.Join(", ", files));
        }

        /// <summary>
        /// Keeps the SHA-256 of a database file that was read just now, for <see cref="WriteUsed"/>: the program with
        /// windows holds the databases for hours, and the file can be another one by the time of a batch job.
        /// </summary>
        public static void KeepChecksum(string path) => ChecksumsOfReadFiles[path] = MessagePackMsFinderHandler.GetSha256(path);

        /// <summary>
        /// Writes the names and the SHA-256 of the database files a run uses, one line each, or "not read" for a file
        /// that was missing or could not be read. A structure library of the user is named without its folder.
        /// </summary>
        public static void WriteUsed(string path, AnalysisParamOfMsfinder param, string userDefinedDbFilePath) {
            var used = new List<(string Database, string Path)> {
                ("Structure", Structure.Find(param.StructureDbFileName)),
                ("Formula", Formula.Find(param.FormulaDbFileName)),
                ("Compound classes", FileStorageUtility.GetResourcesPath("InchikeyClassyfireLib")),
            };
            if (param.IsMinesAllTime || param.IsMinesOnlyUseForNecessary) {
                used.Add(("Structure (MINEs)", FileStorageUtility.GetResourcesPath("MinesStructureLib")));
            }
            if (!string.IsNullOrEmpty(userDefinedDbFilePath)) {
                used.Add(("Structure (user-defined)", userDefinedDbFilePath));
            }
            File.WriteAllLines(path, new[] { "Database\tFile\tSHA-256" }
                .Concat(used.Select(file => $"{file.Database}\t{Path.GetFileName(file.Path)}\t{(ChecksumsOfReadFiles.TryGetValue(file.Path, out var checksum) ? checksum : "not read")}")));
        }
    }
}
