# LC-MS result interaction benchmark

Pass a saved LC-MS dataset with its alignment result to measure the real alignment model, filter checkbox binding, scatter plot, EIC, MS2 spectrum, peak information panel, and spot table. The benchmark adds these views in stages, drives the bindings, checks that the model received each change, and measures dispatcher work and WPF layout on a hidden surface. A second timing includes rendering to an off-screen bitmap. The table is embedded so that it can be measured alongside the plot.

The timings include work processed up to the dispatcher idle marker. Delayed results may arrive later, and neither timing includes pointer input or display presentation. The scenario allows pending work to settle between operations. It uses the dataset's saved annotation settings and reports the filtered spot count. Use `-Filter Ms2Acquired` as an additional case when the dataset has no reference matches.

Requires a locally built net48 MS-DIAL, the .NET Framework 4.8 targeting pack, and the .NET SDK. Use the same dataset, build configuration, and machine when comparing runs. The workload reads the saved dataset and its companion files. Each run stages DLLs from the supplied build in a fresh directory under `bin` and removes that directory afterward.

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

Add `-ProbeTable` to keep the same plot, details panel and table in each scenario. The probe sets the selection to spots roughly 490 rows apart. It first measures the table as shipped, then disables automatic scrolling to the selected row, then restores scrolling and removes the bar chart column.

| Table configuration | Selection during Ref. matched run | Ref. matched off | Selection during MS2 acquired run | MS2 acquired on |
| --- | ---: | ---: | ---: | ---: |
| As shipped | 152 ms | 383 ms | 136 ms | 359 ms |
| Automatic scrolling disabled | 25 ms | 398 ms | 24 ms | 361 ms |
| BarChart column removed | 76 ms | 305 ms | 104 ms | 326 ms |

Selection is measured before enabling either filter. The selection figures characterize jumps across the table. Clicking an already visible row may have a different cost. Disabling automatic scrolling saves most of the time for these jumps, while filtering the view still takes a similar amount of time. Removing the bar chart column reduces some of that filter cost.

Before the bar chart lifetime fix, the `Ref. matched` probe unloaded 17 bar charts, and all 17 data collections still had active loader subscriptions. The cell now creates and disposes the chart model when it loads, unloads, or changes row. After the fix, both filters unloaded 17 charts with zero collections still subscribed. The probe counts subscriptions and does not measure their memory footprint.

The table scenarios report WPF's row load and unload events and collection view resets for each operation. A row load can reuse a container, so these counts describe row turnover and do not count new control allocations.

### Timing breakdown from the investigation

These are historical measurements from temporary instrumentation on the same dataset, with the first iteration omitted. The committed benchmark measures the complete operations and row events. The breakdown below uses overlapping timing intervals.

| Operation | Dispatcher and layout | Work observed |
| --- | ---: | --- |
| Select a distant spot | 140 ms | 18 row loads and 17 unloads. The immediate `ScrollIntoView` call took 6 ms and the warm EIC file read took 1 ms. |
| Turn off `Ref. matched` | 336 ms | One view reset and 17 row loads. WPF measured rows 37 times, taking 113 ms. |

When turning off `Ref. matched`, the small bar chart controls took 23 ms to initialize and 14 ms to compile horizontal property accessors. Bar aggregation and drawing commands each took under 1 ms. The scatter plot spent 32 ms preparing points, 11 ms building its spatial index and 13 ms generating draw commands. Moving the small bar chart's single converter into local resources reduced chart initialization by about 11 ms in a separate comparison.
