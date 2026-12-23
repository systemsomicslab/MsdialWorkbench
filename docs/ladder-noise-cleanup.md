# Optional cleanup of ladder noise

A persistent ion, such as a solvent cluster or a contaminant, gives a signal
through the whole run. Its fluctuations are detected as many small peaks at one
m/z, which stand above each other as a ladder in the peak spot viewer and add
rows to the alignment. This **LC-MS** cleanup removes them in two steps. The first
removes such peaks from the peak list of each file. The second
[removes the rows](#removing-the-rows-at-alignment) that the noise still has after
the alignment. Both are off by default, in new and in existing projects and method
files. In the application [one switch](#one-switch-for-both-steps) sets both, and
the second can be changed by itself.

A real peak can be as small as a rung of such a ladder. The size, the width or
the number of peaks at one m/z are therefore not used. A peak is judged only by
its neighbours on the same extracted ion chromatogram, and a row by whether the
other files show the peak too.

## One switch for both steps

| Where | What it switches |
| --- | --- |
| **Remove ladder noise**, on the Peak detection page | the first step, and with it the second one, on or off |
| **Remove shallow rows that only a few files show**, on the Alignment parameters page | the second step only |
| `Remove ladder noise` in a method file | the first step only |
| `Remove ladder noise at alignment` in a method file | the second step only |

A text under each of the two switches in the application says which steps the next
run will take and where the other switch is. The Advanced panel of the Alignment
parameters page opens when the second step is switched on, also when the first
switch or a loaded file does it.

- **The second step can be switched off or on by itself**, after the first one.
  Switching the first one again sets both again.
- **Only the alignment is repeated.** The peak lists are used as they are. The first
  step cannot run, and its page is disabled, so that the text there cannot be read.
  The text on the Alignment parameters page, in the Advanced panel, says whether the
  peak lists were made with the first step and whether the second one will run. The
  second step has the setting that the project was saved with and can be changed.
- **The second step without the first.** It works: it judges the rows and does not
  need cleaned peak lists. They keep the noise, and more rows are left, because a
  row that several files show stays.
- **Peak detection without an alignment.** The second step is saved with the project
  and is on when the peak lists are aligned later.
- **Fewer than four files.** The second step does nothing, and the text says so.

In a method file each key acts alone. A file that has only `Remove ladder noise: True`
therefore gives the same result as before the second step existed. Loaded into the
application it leaves the second switch as it is. The template has both keys; set both to
`True` for what the one switch of the application does. The Console log says at the
start which steps will run:

```text
Ladder noise cleanup: 'Remove ladder noise' (peak lists) on, 'Remove ladder noise at alignment' (aligned rows) off
```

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

## Settings of the first step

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

## Removing the rows at alignment

Seen in one file, some fluctuations look like a small compound: a bump on the
long tail of an intense ion can be clear and stand alone. It differs from a
compound in one respect, which only the alignment can see: the other files do not
show it at the same retention time. The second step removes a row that meets
all of these limits:

- in every file where the peak was detected it is **shallow**: it rises above the
  higher of the two [valleys](#the-rise-of-a-peak) beside it by less than the
  *maximum rise*, in % of its height. With the default a peak stays when the
  background under it is no more than one and a half times its own height;
- it was detected in no more than the *maximum number of files*, and in no more
  than a quarter of the files, whatever that number is. Files that were only
  gap-filled do not count. With fewer than four files nothing is removed;
- there are at least the *minimum number of rows* that are shallow at its m/z,
  itself included. Rows within half the MS1 tolerance have the same m/z.

A row identified in a library with its retention time stays.

### The rise of a peak

The rise is measured in the raw data when the alignment opens each file to fill
the gaps, on the chromatogram of the peak's own m/z, extracted and smoothed as in
the detection. A valley is the lowest point on its side of the peak before the
signal rises above the peak. It is sought no farther behind the detected edge
than the peak is wide from edge to edge.

- The edge itself would not do. The detection can set it on the shoulder of the
  peak, and a clear peak would then look shallow.
- With no limit nearly every fluctuation would be clear, because the signal under
  it falls to the baseline sooner or later. The limit goes with the width of the
  peak and not with the time, so that it is the same on a short and on a long
  gradient.

Nothing is stored with the peaks, so a project of an earlier version can be
aligned again with this step. A peak that is not found in the raw data counts as
clear, and its row stays.

### Settings of the second step

They are in the **Ladder noise, second step** group in the Advanced panel of the
Alignment parameters page and in the method file:

| Method-file key | Unit | Default | Range |
| --- | --- | ---: | --- |
| `Remove ladder noise at alignment` | True or False | False | |
| `Alignment ladder noise maximum rise` | % of the peak's height | 40 | 5-80 |
| `Alignment ladder noise maximum files` | files | 1 | 1-100 |
| `Alignment ladder noise minimum rows` | rows | 10 | 3-1000 |

A higher rise or more files remove more, more rows remove less.

The defaults were judged on one private set and on four public ones of 20 to 43
files, from Orbitrap and quadrupole time-of-flight instruments. One replicate
injection took part in the selection, and the others told which of its peaks are
real. Two estimates were made, one with the real peaks taken from the cleaned peak
lists and one from the lists without any cleanup. With the defaults four of the sets
lost at most 0.01 % of their real peaks by the first and 0.03 % by the second; for
the fifth, of fruit juices, see below. A maximum
rise of 50 % removes a sixth to a half more rows and loses no more by either
estimate, but one of 60 % loses 0.1 % on one set. A minimum of five rows loses up
to 0.3 %.

**The maximum number of files.** With one file, the default, a row stays as soon as
a second file shows the peak. A compound that only one sample has is then kept when
the sample was injected twice and both injections show it. Two files remove a fifth
to a third more rows and lose up to 0.16 % of the real peaks. On a set where every
sample was injected twice, about 12 of some 1500 rows of a single sample went.
Choose two only when every sample, or every group of samples that are alike, has
three injections or more, so that a compound shows in three files, and when noise
that two files share by chance is still in the way. Two files take effect with
eight files or more, because of the quarter. A project or method file that has the
number keeps it.

The removed rows are listed in `<alignment>.mdremovedrows.tsv`, in the project
folder in the application and in the output folder in the Console, with their
name, the number of files with the peak, its rise and the number of shallow rows
at the m/z. The application shows how many they are, with the name of the table,
in the same message at the end of the run as the counts of the first step; the
Console log has both after the alignment. Read this table before you rely on the
step: **a weak compound that only one injection shows, at an m/z crowded with
noise, is removed too.** How often this happens depends on how crowded the m/z are
and on how much the samples have in common. Of six different fruit juices 0.02 %
of the real peaks were lost. In the least favourable case, one blood sample
aligned with blanks only, it was 1.4 % of its peaks, and about half of what was
removed.
Switch this step off when single samples matter, as in a screening of unrelated
samples. The peaks stay in the peak lists of the files.

## What it does not do

- It runs after the masses are recalculated and after the
  [tail-spike cleanup](tailing-peak-cleanup.md), and before the final IDs, ranks
  and isotope estimation. The peaks that stay keep their mass, edges, height,
  area and S/N; IDs and ranks close up.
- The first step judges one file at a time. A rung that is higher than its
  neighbours in one file stays there, and its alignment row is then filled in the
  other files as before. The number of alignment rows falls less than the number
  of peaks, and a strong persistent ion can keep half of its rows or more. The
  second step is for these.
- Fragments made in the ion source from compounds that elute on the tail of an
  intense ion give real peaks at its m/z. They come back in the other files and
  stay.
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
