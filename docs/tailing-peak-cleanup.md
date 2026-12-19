# Optional cleanup of spike peaks on chromatographic tails

The original detector, smoothing choice and peak quantification are unchanged.
MS-DIAL 5 can optionally reject small, narrow protrusions on the unresolved
descending tail of a much larger detected peak. This is experimental, not a
compound identity or coelution test. Keep the original results for comparison.

## Enable

The Peak detection page's Advanced panel contains **Remove small spike peaks
on unresolved tails (experimental)**. In a Console method file:

```text
Remove tailing peak artifacts: True
```

The default is False, including projects saved before MessagePack key 17 was
added to PeakPickBaseParameter. Text exports now explicitly report this setting;
historical compatibility means unchanged peak results when disabled, not
byte-identical method reports or binary parameter files. MSDIAL4 callers are
unchanged. The option is applied by MSDIAL5 PeakSpottingCore, shared by several
chromatographic modes; the supplied-data evaluation is LC-MS only.

## Rejection criteria

All criteria must hold on the same smoothed EIC used for detection:

- A preceding retained peak has at least five times the candidate's height
  above the preceding peak's baseline (the lower of its two edge intensities).
- The valley between apices remains elevated: candidate prominence above that
  valley is positive but at most 20% of its height above the preceding baseline.
- The candidate occurs within six preceding-peak FWHM estimates. Widths are
  measured in chromatographic time, not scan counts.
- The local bump's half-prominence width is at most half the preceding peak's
  FWHM estimate, and the right side actually falls below that half-prominence.
- Before the bump, the first and last thirds of a local preceding-width window
  show a decline of at least 10% of the candidate height. Elevated plateaus or
  rising backgrounds are not sufficient evidence of a descending tail.

Integer sampled crossings estimate widths without interpolating them. Invalid
indices are retained. Non-finite, negative or non-increasing-time EIC evidence
skips cleanup rather than guessing. Parent metrics are cached and expired
outside their time window, but exceptionally dense overlapping traces can
still require repeated pair comparisons. This is not a large-scale timing
benchmark.

The cleanup never merges peaks, extends their boundaries, recalculates retained
areas or removes a feature because it shares an annotation name. A genuine weak
coeluting peak can still meet these criteria, so this must remain opt-in pending
broader validation. Broad shoulders and unresolved features that do not meet all
conditions are deliberately retained.

## Anchor safety

User-defined RT correction and user-library anchors for automatic alignment RT
correction construct PeakSpottingCore with `applyTailingCleanup: false`. Changing
ordinary feature cleanup must not silently discard a person's chosen standard.
Fully automatic alignment anchors learned from the detected feature list still
use that list, as intended.

## Reproducible bounded EIC audit

`benchmark/PeakTailAudit` reads already-extracted CSVs with columns
`scan,rt_min,intensity`. It does not open vendor RAWs. Use a new output folder:

```powershell
dotnet run --project benchmark/PeakTailAudit -c Release -- <new-output-dir> <EIC.csv> [EIC.csv ...]
./benchmark/PeakTailAudit/Render-Audit.ps1 -AuditJson <output-dir>/audit.json -OutputHtml <output-dir>/report.html
```

This audit is specifically configured for Lys m/z 147.1128 +/- 0.005 Da, RT
3-7 min, minimum height 50,000, linear weighted moving average levels 3/6,
and minimum data points 5/10. It checks the fast EIC detection path, verifies
anchor bypass and verifies that retained boundaries and areas are unchanged.
It is not full mass-slice processing, annotation or alignment.

On the 11 supplied Orbitrap EICs, level 3 / minimum 5 gave 31 detections before
and 28 after cleanup. FruLys_A0h1 was 2 -> 1, FruLys_C30min1 was 3 -> 2,
and LysQC1 was 3 -> 2. The other eight traces were unchanged. These are not the
level-6 results (24 -> 20 across the same 11 traces), nor are they the
46 Lys annotation rows in the original alignment export: only 11 RAW files
were supplied, versus the export's 46 sample columns. See the external private
audit for plots and the full parameter comparison; private chromatograms are
not committed here.
