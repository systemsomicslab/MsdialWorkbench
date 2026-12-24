using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Riken.Metabolomics.MsfinderCommon.Utility;

namespace Riken.Metabolomics.MsfinderCommon.Tests;

/// <summary>
/// The release archive of MS-FINDER: the checks of build_msfinder_release.ps1 on a made-up package folder, and
/// the sample method file it ships.
/// </summary>
[TestClass]
public class ReleasePackageTests
{
    private const string Missing = "missing: ";
    private const string Secret = "NOT-A-REAL-KEY-0123456789-abcdefghij";

    private string _folder = string.Empty;
    private string _package = string.Empty;
    private string _secrets = string.Empty;

    [TestInitialize]
    public void Initialize() {
        if (Environment.OSVersion.Platform != PlatformID.Win32NT) {
            Assert.Inconclusive("The release script is run with Windows PowerShell.");
        }
        _folder = Path.Combine(Path.GetTempPath(), "MsfinderReleasePackageTests", Guid.NewGuid().ToString("N"));
        _package = Path.Combine(_folder, "a package");
        Directory.CreateDirectory(_package);
        _secrets = Path.Combine(_folder, "secrets.txt");
        File.WriteAllLines(_secrets, new[] { "another string that is private", Secret });
    }

    [TestCleanup]
    public void Cleanup() {
        if (Directory.Exists(_folder)) {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [TestMethod]
    public void EmptyFolder_NamesBothProgramsAndEveryDatabase() {
        var missing = Verify().Where(p => p.StartsWith(Missing)).Select(p => p.Substring(Missing.Length)).ToList();

        var databases = new[] {
            "AdductNegativeLib", "AdductPositiveLib", "ChemOntologyLib", "EiFragmentLib", "EimsSpectralLib", "ExistFormulaLib",
            "ExistStructureLib", "InchikeyClassyfireLib", "LipidQueryMaster", "MinesStructureLib", "MsmsSpectralLib",
            "NeutralLossLib", "ProductIonLib", "UniqueFragmentLib",
        };
        var expected = databases.Select(key => "Resources/" + Path.GetFileName(FileStorageUtility.GetResourcesPath(key)))
            .Concat(new[] { "MSFINDER.exe", "MsfinderConsoleApp.exe", "MsfinderConsoleApp.exe.config", "MsfinderConsoleApp-Param.txt", "RawDataHandler.dll" });
        CollectionAssert.IsSubsetOf(expected.ToList(), missing);
    }

    [TestMethod]
    public void Package_FailsForWhatIsWrongInIt() {
        FillPackage();

        // The databases are placeholders here, so the complete package has these four problems and no other.
        var placeholders = Verify();
        Assert.AreEqual(4, placeholders.Count, string.Join("\n", placeholders));
        Assert.IsTrue(placeholders.All(p => p.StartsWith("not the published file (checksum): Resources/")), string.Join("\n", placeholders));

        CollectionAssert.AreEqual(
            new[] { "license keys not checked: a package with the vendor readers needs -ForbiddenStringsFile" },
            Verify(withSecrets: false).Except(placeholders).ToList());

        File.Delete(Path.Combine(_package, "MsfinderConsoleApp.exe"));
        var foreign = new[] {
            "Resources/laboratory.msp", "laboratory.txt", "laboratory.etm", "lib/Shimadzu/laboratory.xml", "lib/Shimadzu/x64/.svn/entries",
            "lib/Shimadzu/x64/.svn/text-base/IoModule.dll.svn-base", "x64/laboratory.esd", "Common.pdb", "MSFINDER.INI", "NuGet.Config",
        };
        foreach (var name in foreign.Concat(new[] { "Another.dll", "lib/Shimadzu/x64/IoModule.dll" })) {
            var path = Path.Combine(_package, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "content");
        }
        File.WriteAllBytes(Path.Combine(_package, "Common.dll"), Encoding.Unicode.GetBytes("text " + Secret + " text"));
        File.WriteAllText(Path.Combine(_package, "StructureFinder.dll"), new string('A', 80) + "|");
        WriteChecksums();
        File.AppendAllText(Path.Combine(_package, "README.txt"), "changed afterwards");

        CollectionAssert.AreEquivalent(
            new[] {
                "missing: MsfinderConsoleApp.exe",
                "readable forbidden string (line 2 of the private file): Common.dll",
                "text that looks like a license key: StructureFinder.dll",
                "differs from SHA256SUMS.txt: README.txt",
            }.Concat(foreign.Select(name => "not a file of the package: " + name)).ToList(),
            Verify().Except(placeholders).ToList());
    }

    /// <summary>
    /// Every key of the sample is one the reader knows, with a value it reads as written: the settings read from
    /// it are written again with the same keys and values.
    /// </summary>
    [TestMethod]
    public void SampleMethodFile_IsReadAsWritten() {
        var sample = Path.Combine(RepositoryRoot(), "src", "MSFINDER", "Distribution", "MsfinderConsoleApp-Param.txt");
        var written = Path.Combine(_folder, "written.ini");
        MsFinderIniParcer.Write(MsFinderIniParcer.Read(sample), written);

        var expected = Settings(sample);
        var actual = Settings(written);
        Assert.IsTrue(expected.Count > 60, $"{expected.Count} settings");
        foreach (var setting in expected) {
            Assert.IsTrue(actual.TryGetValue(setting.Key, out var value), $"{setting.Key} is not a setting of MS-FINDER");
            Assert.AreEqual(setting.Value, value, ignoreCase: true, setting.Key);
        }
    }

    private static Dictionary<string, string> Settings(string path) => File.ReadAllLines(path)
        .Where(line => line.Length > 0 && line[0] != '#')
        .Select(line => line.Split(new[] { '=' }, 2))
        .ToDictionary(parts => parts[0], parts => parts[1]);

    /// <summary>A placeholder for each file the script asks for, and the checksum list.</summary>
    private void FillPackage() {
        foreach (var name in Verify().Where(p => p.StartsWith(Missing)).Select(p => p.Substring(Missing.Length))) {
            var path = Path.Combine(_package, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "placeholder of " + name);
        }
        WriteChecksums();
    }

    private void WriteChecksums() {
        var list = Path.Combine(_package, "SHA256SUMS.txt");
        var lines = Directory.GetFiles(_package, "*", SearchOption.AllDirectories).Where(path => path != list).Select(path => {
            using var sha = SHA256.Create();
            var hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", string.Empty).ToLowerInvariant();
            return $"{hash} *{path.Substring(_package.Length + 1).Replace('\\', '/')}";
        }).ToList();
        File.WriteAllLines(list, lines);
    }

    /// <summary>Runs the script's checks on the package folder; the problems it lists.</summary>
    private List<string> Verify(bool withSecrets = true) {
        var script = Path.Combine(RepositoryRoot(), "build_msfinder_release.ps1");
        var arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" -VerifyPackage \"{_package}\"";
        if (withSecrets) {
            arguments += $" -ForbiddenStringsFile \"{_secrets}\"";
        }
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe", arguments) {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        var lines = output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        CollectionAssert.Contains(lines, "The package is not fit for release:", output);
        Assert.AreNotEqual(0, process.ExitCode, output);
        return lines.Where(line => line.StartsWith("  ")).Select(line => line.Substring(2)).ToList();
    }

    private static string RepositoryRoot() {
        var folder = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "build_msfinder_release.ps1"))) {
            folder = folder.Parent;
        }
        Assert.IsNotNull(folder, "build_msfinder_release.ps1 is not above the test's folder.");
        return folder!.FullName;
    }
}
