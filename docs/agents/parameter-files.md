# Analysis parameter files and adduct selection

Read this when changing or reviewing MSDIAL5 analysis parameter import/export or adduct selection.

## Where to look

- GUI import: `src/MSDIAL5/MsdialGuiApp/Model/Setting/MethodSettingModel.cs` and `MethodFileImport.cs`.
- Console processing inputs: `tests/MSDIAL5/MsdialCoreTestApp/Parser/ConfigParser.cs`.
- Shared method-file keys and readers: `src/MSDIAL5/MsdialIntegrate/Parser/MethodParameterKeys.cs` and `MethodParameterReader.cs`.
- Text export: `ParameterBase.ParametersAsText` in `src/MSDIAL5/MsdialCore/Parameter/ParameterBase.cs`; binary parameter storage is implemented by each mode's data storage.
- Format and transfer decisions: `docs/adr/0005-import-existing-analysis-parameter-formats.md`.

## Adduct identity and selection

`AdductIon.GetAdductIon` in `src/Common/CommonStandard/DataObj/Property/AdductIon.cs` returns the process-wide cached object for an adduct name. Its mutable `IsIncluded` flag is shared too. Preserve that identity when moving adducts into an editor or parameter; changing the flag can affect other holders of the same object.

The GUI's `AdductIonSettingModel` applies the saved selection to cached objects and adds missing adducts. The method-file export writes selected names; older text exports did not preserve which names were selected. A binary parameter stores each inclusion flag, while ordinary MessagePack deserialization combines that flag with the cached object's existing flag. GUI binary parameter import uses `AdductIon.CaptureSelections` to recover the saved flags without changing selection during deserialization, then applies them only after the file is accepted.

## Verify a transfer change

- Trace save and load through both formats and both applications where affected. Cover selected, unselected and newly added adducts, and verify identity with `GetAdductIon`. Include a previously checked adduct saved unchecked so a cached `true` cannot conceal a failure to restore `false`.
- Examine dataset-specific values such as file IDs, alignment and automatic RT correction references, CCS coefficients and library paths. Decide what can be transferred, retained or must be reported. Test different datasets whose numeric file IDs overlap as well as IDs that are absent.
- For GUI imports, check unsaved edits, read-only settings and messages for settings not applied. `tests/MSDIAL5/MsdialGuiAppTests/Model/Setting/MethodFileImportTests.cs` exercises the settings model; it does not replace actual GUI interaction.
- Follow `CONTRIBUTING.md` and `.github/workflows/dotnet_pr.yml` for the test commands. Check the relevant test categories and distinguish direct test-runner results from the normal MSTest/CI run.
