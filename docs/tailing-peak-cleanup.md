# Optional cleanup of protrusions on chromatographic tails

This experimental **LC-MS** option removes detected features resembling weak
protrusions on a much larger unresolved descending tail. It is not a chemical
identity test. A small genuine coeluting compound may still be removed.

## Controls

The Peak detection page's Advanced panel contains **Remove small spike peaks
on unresolved tails (experimental)** and **Tail cleanup strength**. The Console
uses the same settings:

```text
Remove tailing peak artifacts: True
Tailing peak cleanup strength: Balanced
```

The enable flag defaults to **False**. Strength defaults to **Conservative** and
has no effect while disabled. Existing projects missing MessagePack keys 17 and
18 retain these defaults. There is no automatic activation or recommended
strength. Record the method file and source version when comparing strengths.
MSDIAL4 and other modalities are not changed.

| Maximum or minimum criterion | Conservative | Balanced | Strong |
| --- | ---: | ---: | ---: |
| Candidate / parent height, maximum | 0.20 | 0.30 | 0.50 |
| Local prominence / candidate height, maximum | 0.20 | 0.40 | 0.60 |
| Bump half-prominence width / parent FWHM, maximum | 0.50 | 1.00 | 1.50 |
| Parent-to-candidate distance / parent FWHM, maximum | 6 | 8 | 10 |
| Preceding decline / candidate height, minimum | 0.10 | 0.08 | 0.04 |

These thresholds are transparent heuristic profiles, not calibrated error
rates. Strong relaxes all geometric constraints but retains the same signal
protection safeguards. It need not remove every visible tail shoulder.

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

Protect a candidate when its local raw-signal support score is at least 3:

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
exercise the buffered checkbox and strength selector. Private-data figures and
per-sample tables are kept outside the source repository.

The earlier `benchmark/PeakTailAudit` utility is a bounded, direct-EIC detector
audit, **not** full mass-slice/final-feature validation. It does not measure
alignment-row or gap-filling effects.
