# Console target mode audit

## Supported development behavior

`lcms`, `imms` and `lcimms` accept one finite positive m/z with `-t`, `-target` or
`--target`. They pass that mass to the existing targeted chromatogram peak-detection
path instead of scanning every mass slice. The EIC extraction half-window is the
method file's `Mass slice width` in Da. This is peak detection, not a post-detection
annotation-library filter. Without `-t`, ordinary detection is unchanged.

```sh
MSDIALCUI lcms -i raw -o output -m method.txt -t 200.1
```

A list, a filename, zero, negative values, NaN and infinity are not valid `-t`
arguments. DI-MS uses a different, mass-spectrum peak detector and has no target
detection branch. `dims -t` is now rejected explicitly rather than ignored; running
`dims` without it is unchanged. Implementing targeted DI-MS needs separate review.

## What was broken

The two Console library readers constructed an out-parameter target list from
`-t`, but never assigned it to `ParameterBase.CompoundListInTargetMode`. The LC-MS,
LC-IM-MS and IM-MS detectors read the latter, so they silently ran ordinary
detection. DI-MS never read either list. The fix connects the single CLI mass to
the existing three targeted detector paths. It does not add a new peak picker.

## Small-data verification

Five Gaussian peaks were generated using the repository's `SyntheticLcmsMzml`
fixture at m/z 150.1, 200.1, 300.2, 400.3 and 500.4. Each run used its own copied
mzML, fresh intermediates, one thread and no alignment. Three repetitions were run
serially for each condition; committed memory was checked below 190 GiB before
each Console invocation. No campaign data or production executable was used.

| Build / condition | Detected peaks | m/z range | Median seconds |
|---|---:|---|---:|
| Before fix, ordinary | 5 | 150.1-500.4 | 0.69 |
| Before fix, `-t 200.1` | 5 | 150.1-500.4 | 0.70 |
| Fixed, ordinary | 5 | 150.1-500.4 | 0.70 |
| Fixed, `-t 200.1` | 1 | 200.1 | 0.55 |

The downloaded published 5.5.261105 Windows net48 Console was also checked on the
same fixture: both ordinary and `-t 200.1` runs retained all five peaks in all three
repetitions (medians 0.92 and 0.90 seconds). That release must not be described as
performing target-restricted peak detection.

This tiny fixture verifies functional restriction; its startup-dominated timings
are not a performance prediction for real vendor data. Regression tests also run
the LC-MS target path with one and two threads. IM-MS/LC-IM-MS are traced through
their existing detector code, not claimed to have a real-data benchmark here.

## Target lists and individual tolerances: proposal only

The existing `Compounds library file path for target detection` reader accepts a
tab-separated file: name, m/z, optional mass tolerance, optional RT and optional RT
tolerance. That list was also returned but disconnected from processing. Moreover,
the targeted LC-MS/IM-MS/LC-IM-MS extraction paths use the global `Mass slice width`,
not the stored `MoleculeMsReference.MassTolerance` or per-target RT limits.

This change deliberately does **not** activate that method-file list or silently
claim that its per-row tolerances work. A positive CLI `-t` supplies only its own
mass, not extra masses from a legacy file. Saved binary target lists retain their
pre-existing behavior when no CLI mass replaces them.

A follow-up, requiring author approval, can expose `--targets targets.tsv`, define
its interaction with `-t` and binary targets, validate positive finite tolerances,
and use each target's mass tolerance in extraction (with an explicit global default
when omitted). Optional RT windows and a dedicated DI-MS implementation should be
reviewed separately. The current single-float CLI has no independent tolerance
argument; changing the stored number alone cannot implement that behavior.

## Reproduce the Windows benchmark

Build the Console and `MsdialCoreTestAppTests` in `Debug vendor unsupported`, then
run the PowerShell 7 script with their executable/assembly paths and an empty
scratch parent directory. It uses the existing test fixture writer, copies each
input before processing, and retains logs and `results.json` under a unique folder.

```powershell
./benchmark/console-target-mode/Measure-TargetMode.ps1 -ConsolePath <MSDIALCUI.exe> -TestAssembly <MsdialCoreTestAppTests.dll> -WorkRoot <scratch-folder>
```
