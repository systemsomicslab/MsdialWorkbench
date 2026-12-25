# Optional cleanup of protrusions on chromatographic tails

This **LC-MS** option removes detected features resembling weak
protrusions on a much larger unresolved descending tail. It is not a chemical
identity test. A small genuine coeluting compound may still be removed.

## Controls

The **Peak cleanup** group in the Advanced panel of the Peak detection page has
the switch **Remove small spike peaks on unresolved tails**, a preset, and the
six numbers a removed peak has to meet, all of them:

| Setting, and its method-file key | Unit | Conservative | Balanced | Strong | Range |
| --- | --- | ---: | ---: | ---: | --- |
| Maximum height: `Tailing peak maximum height` | % of the larger peak's height | 20 | 30 | 50 | 0-100 |
| Maximum prominence: `Tailing peak maximum prominence` | rise above the valley, % of the spike's own height | 20 | 40 | 60 | 0-100 |
| Maximum width: `Tailing peak maximum width` | width at half of the spike's rise, % of the larger peak's half-height width | 50 | 100 | 150 | 0-1000 |
| Maximum distance: `Tailing peak maximum distance` | half-height widths of the larger peak, from its top | 6 | 8 | 10 | 0-100 |
| Minimum decline: `Tailing peak minimum decline` | fall of the tail before the spike, % of the spike's height | 10 | 8 | 4 | 0-100 |
| Raw signal support that keeps the peak: `Tailing peak minimum raw support` | times the noise of the tail | 3 | 3 | 3 | 0-1000 |

A preset fills in its numbers; a number changed afterwards makes it Custom. In a
method file the preset is `Tailing peak cleanup strength`. A limit without a
line of its own is the preset's, and a line of its own wins over the preset,
wherever the two stand in the file:

```text
Remove tailing peak artifacts: True
Tailing peak cleanup strength: Balanced
Tailing peak maximum height: 35
```

The switch defaults to **False** and the preset to **Conservative**. Projects and
method files that name a preset, or none, use the preset's numbers and give the
same peaks as before the numbers could be set. The parameter report writes the
preset and all six numbers. MSDIAL4 and other modalities are not changed.

The numbers are heuristic limits, not calibrated error rates. Strong relaxes
the five shape limits but not the raw signal support. It need not remove every
visible tail shoulder.

## Looking at what was removed

Every file processed with the cleanup on gets a table of the peaks that were
removed, `<file>.mdremovedpeaks.tsv`: beside the file's `.pai2` in the
application, in the output folder in the Console. A row has the peak's retention
time, m/z, edges and height, the larger peak whose tail it was on, and the
measured value of each limit above, so that a peak that should have stayed shows
which number to change. The application shows the counts of all files when the
run is finished; the Console log has them per file:

```text
Peak cleanup (sample01): 57 of 4210 detected peaks removed (tail spikes: 57); listed in sample01.mdremovedpeaks.tsv
```

A run without the cleanup writes no table and removes the one an earlier run of
the same file left. A table that is open in another program, such as a
spreadsheet, cannot be replaced: the application and the Console say so before
anything is processed, so close it and run again. One opened during the run does
not stop it; the run reports the table it could not write. The
[ladder noise cleanup](ladder-noise-cleanup.md), which runs after this one, lists
its peaks in the same table.

## Decision and preservation

Inspect the smoothed EIC at the candidate's final centroid mass, using the
configured MS1 tolerance, smoothing method and level. Compare it with earlier,
larger detected peaks at the same mass. Require all geometric criteria in the
table: small relative height, shallow intervening valley, narrow local bump,
limited time separation and a preceding decline. A plateau or rising background
alone is not a tail. Stop across a baseline return. Widths use retention time,
not a fixed number of scans.

A putative parent must still form a genuine local maximum on the candidate's
EIC, above both edges and with both half-height crossings available. A nearby
mass that contributes only a slope or plateau cannot serve as parent evidence.
Extraction includes noise flanks and smoothing margins. Time-based smoothing
uses the configured RT range to keep its sampling-interval estimate consistent.

Protect a candidate when its local raw-signal support score is at least the
number set (3 by default):

```text
support = (median(raw intensity at apex +/- 1 point) - smoothed valley)
          / (1.4826 * MAD(raw - smoothed in the local tail))
```

This is an uncalibrated heuristic, **not** a p-value or the feature's reported
S/N. Fewer than twelve usable flank residuals or zero MAD preserve the peak
rather than guessing. A true peak sampled effectively at only one point remains
indistinguishable from a spike by this evidence alone. No fitting of
an exponential tail, probability classifier or annotation-name deduplication is
used. Parent evidence comes from the original feature set, not progressively
from the surviving set, so a stronger profile cannot undo a weaker rejection.

Cleanup runs **after** centroid-mass recalculation and existing duplicate cleanup,
but **before** final IDs, population ranks and isotope estimation. It filters
existing feature objects; it does not change retained masses, apexes, edges,
areas, heights, spectrum associations or S/N. IDs and ranks may change when the
list shrinks, and downstream isotope relationships may legitimately change.

OFF preserves historical peak results, not byte-identical parameter reports or
binary parameter files. ON intentionally differs from the initial experimental
implementation: early mass-slice filtering could alter which slice supplied a
retained feature's quantification. Final-feature filtering avoids that side effect.

## Alignment and anchors

Removing the only feature that seeds an alignment row can prevent a spurious
row from being created. If another file retains a matching feature, that row
can remain and gap filling can quantify its tail again. Cleanup does **not**
disable gap filling or guarantee that a rejected per-file feature can never
appear as a nonzero gap-filled cell. Detection-rate and QC filters also affect
which master rows survive. No gap-filling behavior is changed here.

User-defined RT correction and user-library automatic-alignment anchors bypass
ordinary feature cleanup. Automatically learned anchors use the final retained
feature list. Original raw data are never rewritten.

## Validation

Compare OFF and each profile on the same data and method. Require an unchanged
OFF baseline and zero retained measurement changes. Inspect rejected and retained
chromatograms, especially low-abundance coeluters and broad shoulders. Removal
percentage alone is not sensitivity or specificity; chemical ground truth is
needed to establish those.

Common tests use synthetic EICs; Core tests cover finalization and anchor bypass.
Parameter tests cover missing binary keys and method round trips; GUI tests
exercise the buffered checkbox, the preset list and the numbers. Private-data figures and
per-sample tables are kept outside the source repository.

The earlier `benchmark/PeakTailAudit` utility is a bounded, direct-EIC detector
audit, **not** full mass-slice/final-feature validation. It does not measure
alignment-row or gap-filling effects.
