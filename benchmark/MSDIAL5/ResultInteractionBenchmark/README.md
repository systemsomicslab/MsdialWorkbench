# LC-MS result interaction benchmark

Pass a saved LC-MS dataset with its alignment result to measure the real alignment model, filter checkbox binding, scatter plot, EIC, MS2 spectrum, peak information panel, and spot table. The benchmark adds these views in stages, drives the bindings, checks that the model received each change, and measures dispatcher work and WPF layout on a hidden surface. A second timing includes rendering to an off-screen bitmap. The table is embedded so that it can be measured alongside the plot.

The timings include work processed up to the dispatcher idle marker. Delayed results may arrive later, and neither timing includes pointer input or display presentation. The scenario allows pending work to settle between operations. It uses the dataset's saved annotation settings and reports the filtered spot count. Use `-Filter Ms2Acquired` as an additional case when the dataset has no reference matches.

Requires a locally built net48 MS-DIAL, the .NET Framework 4.8 targeting pack, and the .NET SDK. Use the same build configuration and machine when comparing runs. The workload reads the saved dataset and its companion files.

```powershell
./benchmark/MSDIAL5/ResultInteractionBenchmark/run.ps1 `
    -AppBin 'path/to/MsdialGuiApp/bin/Release/net48' `
    -DatasetFile 'path/to/Dataset.mddata' `
    -AlignmentFile 'path/to/AlignmentResult.arf2'
```

Early iterations include initialization and JIT costs. Omitting `-DatasetFile` runs the collection view and MSDec microbenchmark with the stored match flags. The benchmark uses reflection to reach the internal result models and view models in the supplied build.

The GUI mode finishes by making ten selections and waiting for each similarity calculation to publish its sample order. It reports how many entries the similarity map keeps in its lifetime disposal collection. The map is never opened during the run.

Add `-CheckSelectionRetention` to use the same dataset and selection handler without constructing the views. This check warms up with one selection, waits for each later selection to finish, and exits with an error if the similarity map's lifetime collection grows.

On the six-sample demo dataset, the focused check reported 14 → 74 lifetime entries before the fix and 8 → 8 after it. The spectra for a selection now belong to the disposable collection that is replaced on the next selection.

On the six-sample WIFF demo alignment with 3,930 spots, using a local net48 Debug build, the following are medians of seven measurements in milliseconds. They use the dispatcher and layout timing.

| Views | Ref. matched on | Ref. matched off | MS2 acquired on | MS2 acquired off |
| --- | ---: | ---: | ---: | ---: |
| Navigator | 12 | 7 | 17 | 10 |
| Navigator and scatter plot | 26 | 119 | 75 | 103 |
| Plot, navigator, EIC, MS2 and peak panel | 39 | 106 | 88 | 108 |
| Plot, navigator, MS2, peak panel and spot table | 75 | 395 | 367 | 385 |

`Ref. matched` left no spots visible and `MS2 acquired` left 1,926. The peak selection median rose from about 18 ms with the EIC and details visible to 132 ms in the spot table scenario in the `Ref. matched` run. The table had 17 realized rows with row virtualization enabled. The similarity map retained 60 additional lifetime entries after ten selections.
