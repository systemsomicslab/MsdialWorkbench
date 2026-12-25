# Mode parity

MSDIAL5 has separate processing, setting and export code for each mode, and the GUI and the Console each call it from their own entry point. A change made for one mode or one application reaches the others only when someone carries it there.

## Where each mode is wired

The Console application is `tests/MSDIAL5/MsdialCoreTestApp`; it ships to users despite its location. Paths in the file processing column are under `src/MSDIAL5`, those in the GUI column under `src/MSDIAL5/MsdialGuiApp/Model`, and those in the Console column under `tests/MSDIAL5/MsdialCoreTestApp/Process`.

| Mode | File processing | GUI | Console |
| --- | --- | --- | --- |
| LC-MS | `MsdialLcMsApi/Process/FileProcess.cs` | `Lcms/LcmsMethodModel.cs` | `LcmsProcess.cs`; light alignment in `LcmsAlignmentLightRunner.cs` |
| LC-IM-MS | `MsdialLcImMsApi/Process/FileProcess.cs` | `Lcimms/LcimmsMethodModel.cs` | `LcimmsProcess.cs` |
| IM-MS | `MsdialImmsCore/Process/FileProcess.cs` | `Imms/ImmsMethodModel.cs` | `ImmsProcess.cs` |
| DI-MS | `MsdialDimsCore/ProcessFile.cs` | `Dims/DimsMethodModel.cs` | `DimsProcess.cs` |
| GC-MS | `MsdialGcMsApi/Process/FileProcess.cs` | `Gcms/GcmsMethodModel.cs` | `GcmsProcess.cs` |
| Imaging IM-MS | as IM-MS | `ImagingImms/ImagingImmsMethodModel.cs` | no processing command |
| Imaging DI-MS | as DI-MS | `ImagingDims/ImagingDimsMethodModel.cs` | no processing command |

`imagegen` in `ImageGenerationProcess.cs` reads an imaging project that the GUI has already processed.

These also split by mode:

- Alignment: `*AlignmentProcessFactory` and `*AlignmentRefiner` in each mode's project.
- Export columns: `*MetadataAccessor` in each mode's `Export` folder.
- GUI settings: one factory per mode in `Setting/MethodSettingModelFactory.cs`.
- Console method files: the `ReadFor…` methods of `Parser/ConfigParser.cs`, the template in `Parser/MethodFileTemplate.cs` and the checks in `Process/MethodFileValidation.cs`.

Two applications can call the same class with different arguments. The IM-MS `FileProcess` gets MSP and text annotators from the Console and `null` from the GUI, so that annotation path runs only in the Console.

## Account for every mode

For the behavior the change adds or fixes, give each row of the table, in the GUI and in the Console, one of these results:

- **Covered**: the change reaches it. Name the code or test that shows it.
- **Not applicable**: name the reason in the code, such as a setting the mode never reads.
- **Missing**: the mode has the same problem. Fix it, or report it as outside the change.

The check is done when no cell is blank. Put **Missing** results in the pull request description.

When a mode does not support a setting, check what happens to a value that is already saved or written in a method file: it is switched off, refused or reported as having no effect.

## Conditions that differ between modes

Test the ones the change can meet:

- **AIF with several collision energies.** LC-MS, LC-IM-MS and IM-MS deconvolute once per energy and write one `.dcl` file per energy. Check that readers use the energy the annotation was made at.
- **A peak without MS/MS.** An empty spectrum takes its number from the peak, so several energies can share one `RawSpectrumID`. Fixtures that give each energy its own number hide this.
- **Settings applied without running the alignment.** This path returns early in `AlignmentParameterSettingModel.TryCommit`.
- **A reopened project.** Its saved parameters can hold values the current screens no longer offer.
