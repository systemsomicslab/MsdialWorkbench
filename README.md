# MsdialWorkbench

MS-DIAL and MS-FINDER support untargeted metabolomics and lipidomics, from mass
spectrometry raw data to aligned features, spectral annotation and structure
elucidation.

## Applications

| Component | Purpose | Entry point |
|---|---|---|
| **MS-DIAL 5 GUI** | Interactive processing, annotation and visualization on Windows | [MsdialGuiApp](src/MSDIAL5/MsdialGuiApp) |
| **MS-DIAL Console (`MSDIALCUI`)** | Scriptable processing for LC-MS, GC-MS, DI-MS, IM-MS and LC-IM-MS | [Console project](tests/MSDIAL5/MsdialCoreTestApp) |
| **MS-FINDER** | Molecular formula prediction and structure elucidation from EI-MS and MS/MS spectra, using hydrogen rearrangement rules | [MS-FINDER source](src/MSFINDER) |
| **MS-DIAL 4** | Earlier generation, in maintenance only; active development is in version 5 | [Version 4 source](src/MSDIAL4) |

## Download and Learn

- Download packaged applications from [GitHub Releases](https://github.com/systemsomicslab/MsdialWorkbench/releases).
  Choose the GUI or Console package for your operating system.
- Start with the [MS-DIAL 5 tutorial](https://systemsomicslab.github.io/msdial5tutorial/),
  including the [Console tutorial](https://systemsomicslab.github.io/msdial5tutorial/consoleapp.html).
- The [MS-DIAL website](https://systemsomicslab.github.io/compms/msdial/main.html)
  and [MS-FINDER website](https://systemsomicslab.github.io/compms/msfinder/main.html)
  provide application background, libraries and publications.

Vendor raw readers are included in official release packages where supported.
Availability depends on the vendor, format and operating system; a format supported
by a Windows package is not necessarily supported by a Linux or macOS package.
For public source builds, use the vendor-unsupported configuration and mzML inputs.

## Console Quick Start

Unpack a Console release, open a terminal in that folder, and generate a **method
file** (a plain-text `Key: value` file):

```sh
./MSDIALCUI template lcms --ionmode Negative -o method.txt
```

On Windows use `.\MSDIALCUI.exe` instead of `./MSDIALCUI`. Edit `method.txt` for the
data: ion mode, target omics, peak detection and library paths.
The template contains built-in defaults, not settings optimized for every dataset.
Library paths can be absolute or relative to the method file's folder.

Development versions can check the edited file without reading raw data or
annotation libraries (this command is not in release 5.5.261105):

```sh
./MSDIALCUI validate lcms -m ./method.txt
```

It reads the file with the reader the `lcms` command uses, summarises what happened
to each key, and applies the run's refusals that the method file and the existence
of the files it names decide. It writes nothing beside the method file; add
`-o ./method.validate.keys.json` to write the key record a run writes. Exit code 0:
the run would start. 1: it would start, but a key has no effect, a file the method
names is missing, or the key record could not be written to `-o`. 2: the run would
be refused.

```sh
./MSDIALCUI lcms -i ./raw -o ./output -m ./method.txt -p --acquisitiontype DDA
```

`-i` accepts a raw-data folder or an analysis-files CSV containing paths and sample
metadata. `-o` receives text exports; `-p` additionally saves an MS-DIAL project.
Use `MSDIALCUI --help` and `MSDIALCUI <command> --help` for options. See the
[Console tutorial](https://systemsomicslab.github.io/msdial5tutorial/consoleapp.html)
for the CSV format and mode-specific settings.

The acquisition type (DDA, SWATH or AIF) is given with the files, not in the method
file. An analysis-files CSV needs an `acquisition_type` column with one of the three
on every row; a raw-data folder needs `--acquisitiontype`, which applies to every file
in it. A blank or other value (such as `DIA`) refuses the run instead of processing
the data as DDA. GC-MS does not read the column and reads every file as DDA. An
`Acquisition type` line left in a method file has no effect and is reported as such.

Development versions can also run `lcms` one step at a time, with `--stage pick`,
`--stage annotate` and `--stage align`, so that annotation or alignment can be repeated
without picking the peaks again. See [LC-MS Console stages](docs/console-lcms-stages.md).

### What Is Written Where?

| Location | Typical outputs |
|---|---|
| Output folder (`-o`) | Per-file `.mdpeak` and `.mdmsp` (GC-MS uses `.mdscan`); aligned `.mdalign` and `.mzTab` (mzTab-M); representative alignment `.mdmsp` for non-GC-MS modes; mode-dependent matrices; `.mdproject` with `-p`, and always with `--stage pick` |
| Beside each raw file | Working peak and deconvolution files, such as `.pai2`, `.dcl` and peak tags; `_picked.pai2` with `--stage pick` |
| Folder holding the first raw file | Alignment working files, such as `.arf2`, alignment `.dcl` and `.EIC.aef` |
| Beside the method file | `<method-name>.keys.json`, recording applied, ignored, unreadable and repeated keys |

Alignment is enabled by default (`Together with alignment: True`). mzTab-M is
written when alignment runs; without alignment, no mzTab-M file is written.
Development versions containing [PR #997](https://github.com/systemsomicslab/MsdialWorkbench/pull/997)
also accept `Export as mztabM format: False` to suppress it; omitting the key keeps
export enabled. This switch has **no effect in release 5.5.261105**.

The raw-data folders must be writable even when `-o` points elsewhere. Keep the
working files if you intend to reopen the saved project in the GUI. Project data
(`.mddata`) are stored in the input folder (or the CSV's folder), while the
`.mdproject` in `-o` points to them. Alignment-light mode intentionally omits some
GUI working files; do not assume that its text-first outputs form a full GUI project.

## Build From Public Source

The repository contains `MsdialWorkbench.sln` and individual projects. Use the
[CI build recipe](.github/workflows/dotnet_pr.yml) and
[CONTRIBUTING.md](CONTRIBUTING.md) for the reproducible configuration and tests.
The public configuration does not include proprietary vendor readers.

Install the .NET 8 SDK. On Windows, building the WPF GUI or .NET Framework targets
also requires the appropriate developer/targeting packs; Visual Studio 2022 with
the **.NET desktop development** workload is the recommended GUI development setup.

```powershell
git clone https://github.com/systemsomicslab/MsdialWorkbench.git
cd MsdialWorkbench
dotnet nuget add source "$PWD/Assemblies" --name MsdialWorkbenchAssemblies

# Console: .NET 8 (the project's target name is net8)
dotnet build tests/MSDIAL5/MsdialCoreTestApp/MsdialCoreTestApp.csproj --configuration "Debug vendor unsupported" --framework net8 -m:4

# Windows Console: .NET Framework 4.8
dotnet build tests/MSDIAL5/MsdialCoreTestApp/MsdialCoreTestApp.csproj --configuration "Debug vendor unsupported" --framework net48 -m:4

# Windows GUI: .NET Framework 4.8 / WPF
dotnet build src/MSDIAL5/MsdialGuiApp/MsdialGuiApp.csproj --configuration "Debug vendor unsupported" --framework net48 -m:4
```

The Console executable is placed under the project's `bin/<configuration>/<framework>/`
folder. In Visual Studio, open the solution, add `Assemblies` as a NuGet source,
select **Debug vendor unsupported**, and set **MsdialGuiApp** as the startup project.
Large GUI library downloads are opt-in: add `-p:DownloadLibraries=true` to its build
only if you want them.

## Cite the Software

Please cite the publications relevant to your analysis:

- Tsugawa et al. **MS-DIAL: data-independent MS/MS deconvolution for comprehensive metabolome analysis.**
  *Nature Methods* **12**, 523-526 (2015). [doi:10.1038/nmeth.3393](https://doi.org/10.1038/nmeth.3393)
- Tsugawa et al. **A lipidome atlas in MS-DIAL 4.**
  *Nature Biotechnology* **38**, 1159-1163 (2020). [doi:10.1038/s41587-020-0531-2](https://doi.org/10.1038/s41587-020-0531-2)
- For MS-FINDER: Tsugawa et al. **Hydrogen Rearrangement Rules: Computational MS/MS Fragmentation and Structure Elucidation Using MS-FINDER Software.**
  *Analytical Chemistry* **88**, 7946-7958 (2016). [doi:10.1021/acs.analchem.6b00770](https://doi.org/10.1021/acs.analchem.6b00770)

## Contribute, Ask and Report

Report reproducible problems through [GitHub Issues](https://github.com/systemsomicslab/MsdialWorkbench/issues),
and use [Discussions](https://github.com/systemsomicslab/MsdialWorkbench/discussions)
for questions and ideas. Include the application version, platform, command or
workflow, and a small shareable example; do not post credentials or private data.

Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request. Keep each PR
focused and add tests for changed behavior. For dependent changes, stack PRs on
their prerequisite branch and retarget them to `master` after that prerequisite
merges. Report the exact build/test commands and results.

Lead developer: Hiroshi Tsugawa (TUAT/RIKEN). Main developers include Hiroshi
Tsugawa, Mikiko Takahashi, Yuki Matsuzawa and Bujinlkham Buyantogtokh; past
developers include Diego Pedrosa and Ipputa Tada. See also the repository's
contributors and commit history.

## License

The source code is licensed under **GNU LGPL version 3**; see [LGPL.txt](LGPL.txt).
Third-party components have their own terms in
[THIRD-PARTY-LICENSE-README.md](THIRD-PARTY-LICENSE-README.md).
Release binaries, vendor readers and annotation libraries may carry separate
licenses; check the notices distributed with the files you use.
