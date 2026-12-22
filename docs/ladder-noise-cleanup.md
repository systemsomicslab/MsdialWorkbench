# Optional cleanup of ladder noise

A persistent ion, such as a solvent cluster or a contaminant, gives a signal
through the whole run. Its fluctuations are detected as many small peaks at one
m/z, which stand above each other as a ladder in the peak spot viewer and add
rows to the alignment. This **LC-MS** option removes them. It is off by default,
in new and in existing projects and method files.

A real peak can be as small as a rung of such a ladder. The size, the width or
the number of peaks at one m/z are therefore not used. A peak is judged only by
its neighbours on the same extracted ion chromatogram.

## The two tests

The chromatogram of the peak's own m/z is extracted with the MS1 tolerance and
smoothed as in the detection. The **prominence** of a maximum is its rise above
the higher of its two valleys, each valley being the lowest point before the
signal rises above the maximum.

1. **Ladder noise.** A **ripple** is a maximum whose prominence is below the
   *maximum prominence*. The ripples within the *ripple window* around the peak,
   without those between the peak's own edges, are ordered by prominence; the
   one whose rank is the *minimum number of ripples* is the reference. The peak
   is removed when it is itself below the maximum prominence and its prominence
   is less than *minimum ratio* times that of the reference. Where fewer ripples
   exist, every peak stays.
2. **Regular ladders.** A pulsation of the pump or the spray gives equally
   spaced peaks that can be deeper than ripples. The peak is removed when it
   belongs to a run of at least *minimum peaks* maxima whose distances vary by
   less than *maximum spacing variation*. The maxima of a run have prominences
   within a factor of three of the peak's. A peak that falls to less than 5 % of
   its height on both sides is not part of a ladder and stays.

**A larger peak keeps one of its ripples.** The detected top of a broad or noisy
peak can be any ripple on it, and the first test alone would then remove the
larger peak from the result. Of the ripples on the top of a larger peak the
highest stays, unless another detected peak on it does. The top is the part above
(100 - maximum prominence) % of the ripple's height, and it must end within the
ripple window; where it does not, it is a background and not a peak.

## Settings

The switch and its numbers are in the **Peak cleanup** group in the Advanced
panel of the Peak detection page, shown for LC-MS, and in the method file:

| Method-file key | Unit | Default | Range |
| --- | --- | ---: | --- |
| `Remove ladder noise` | True or False | False | |
| `Ladder noise minimum ratio to ripples` | times the reference ripple | 2.5 | 1-10 |
| `Ladder noise maximum prominence` | % of the peak's height | 30 | 5-80 |
| `Ladder noise ripple window` | MS1 scans on each side | 120 | 30-1000 |
| `Ladder noise minimum ripples` | ripples | 5 | 3-20 |
| `Remove regular ladders` | True or False | True | |
| `Regular ladder minimum peaks` | peaks | 9 | 6-50 |
| `Regular ladder maximum spacing variation` | standard deviation, % of the mean distance | 10 | 1-30 |

A higher ratio or a higher maximum prominence removes more, and so, usually, does
a wider ripple window. More ripples, more regular peaks or a smaller spacing
variation remove less. A key left out has its
default. A value outside the range is reported and not used.

The defaults were chosen on sets with replicate injections, by the peaks removed
from one injection that the others show at the same retention time. A maximum
prominence of 40 % removes about a quarter more peaks and loses one and a half to
four times as many real ones; a ratio of 3 removes a tenth more and loses up to
twice as many.

## Looking at what was removed

Each file's `.mdremovedpeaks.tsv` lists every removed peak with its retention
time, m/z, edges and height, the test that removed it (`ladder noise` or
`regular ladders`) and what was measured: the prominence, its ratio to the
reference ripple, the number of ripples, and the spacing and spacing variation of
the most regular run. The table is beside the file's `.pai2` in the application
and in the output folder in the Console. The application shows the counts of all
files when the run is finished; the Console log has them per file:

```text
Peak cleanup (sample01): 312 of 4210 detected peaks removed (ladder noise: 270, regular ladders: 42); listed in sample01.mdremovedpeaks.tsv
```

## What it does not do

- It runs after the masses are recalculated and after the
  [tail-spike cleanup](tailing-peak-cleanup.md), and before the final IDs, ranks
  and isotope estimation. The peaks that stay keep their mass, edges, height,
  area and S/N; IDs and ranks close up.
- It judges one file at a time. A rung that is higher than its neighbours in one
  file stays there, and its alignment row is then filled in the other files as
  before. The number of alignment rows falls less than the number of peaks, and a
  strong persistent ion can keep half of its rows or more.
- A weak real compound on a strongly fluctuating background cannot be told from
  the fluctuation by its chromatogram and can be removed. Its row stays when
  another file keeps the peak.
- It cannot tell a dense series of isomers from a ladder. Isomers that are not
  resolved from each other are each other's ripples: with six or more such
  shallow peaks in the ripple window the shallowest can be removed, also on a
  clean chromatogram, and the more of them the wider the limits are. Series of
  nine or more that happen to be evenly spaced count as a regular ladder. Look at
  the table of removed peaks when such isomers matter, and lower the maximum
  prominence or switch the regular ladders off.
- The peaks of RT anchors and of a targeted compound list always stay. LC-IM-MS,
  IM-MS, GC-MS and direct infusion are not changed.
