# LC-MS Console stages

`MSDIALCUI lcms` does peak picking, annotation and alignment in one run. `--stage`
runs one of them, and `--resume` continues from the project the first one saved:

```sh
MSDIALCUI lcms --stage pick     -i raw -o out -m method.txt --acquisitiontype DDA
MSDIALCUI lcms --stage annotate --resume out/Project-<timestamp>.mdproject -o out -m method.txt
MSDIALCUI lcms --stage align    --resume out/Project-<timestamp>.mdproject -o out -m method.txt
```

`pick` and `annotate` print the command that follows them. The three together write
the same files to `-o` as one run without `--stage`.

## Why annotation comes before alignment

An aligned spot takes its name and match results from the annotated peak that
represents it, and no step annotates spots afterwards. The order is therefore fixed:
`align` refuses a project whose peaks are not annotated yet.

## What each stage does

| Stage | Reads | Writes to `-o` | Project |
|---|---|---|---|
| `pick` | Raw files. The MSP and LBM libraries only with `Mass recalibration: True` | The `.mdproject`, and the mass recalibration audit if that is on | Always saved |
| `annotate` | The picked peaks and MS/MS spectra, the raw files, and the libraries the method file names | `.mdpeak` and `.mdmsp` | Always saved |
| `align` | The annotated peaks and the libraries stored in the project | `.mdalign`, mzTab-M and the other alignment exports | Saved only with `-p` |

`-i`, `-t` and `--acquisitiontype` belong to `pick`; the project remembers them. The
project file is updated where it is, also when `-o` names another folder. Keep the raw
files and the working files beside them, because every stage reads them.

## Repeating a stage

- **Other libraries or annotation settings:** run `annotate` again, then `align`. It
  starts from the peaks as they were picked, which `pick` keeps as `_picked.pai2` beside
  the raw files, so the result does not depend on the earlier annotation. Alignments
  saved in the project are taken off its list, because their names are out of date;
  their files stay.
- **Other alignment settings:** run `align` again. With `-p`, each alignment is added to
  the project.
- **Other peak picking settings:** run `pick` again, which starts a new project.

A method file that changes a setting of a finished stage is refused, because the
setting could no longer take effect although the exports would report it. The message names the
settings and the stage to repeat. Two things are not compared: the contents of the
library files, and the annotator settings tables. If you change either, run `annotate`
again.

A project saved by a full run with `-p` can be aligned again but not annotated again,
as such a run keeps no `_picked.pai2`.

## Limits

- `lcms` only.
- The `preview only` keys cannot be combined with `--stage`.
- The check that the analysis order suits automatic RT correction is made by `pick`.
  Turn that correction on before picking if you plan to use it.
- Working files and projects are named to the minute, so do not start two `pick` runs on
  the same folder within one minute.
- In the `.pai2` and `.arf2` working files, the collision energy noted with a match can be
  -1 (unknown) where a full run has the value. This happens for files with one MS/MS
  spectrum per peak, where nothing reads it, and re-identification in the GUI does the
  same.
