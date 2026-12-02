# Import existing analysis parameter formats

MSDIAL5 uses its existing text method file and binary parameter file formats for exchange between the GUI and console. Import applies the analysis settings the destination can use and reports the settings it skipped. A text import in the GUI overlays the current settings, since omitted keys should not erase edits in progress.

The binary parameter file remains compatible with existing files. The console uses the first current input for ordinary alignment and selects an automatic RT correction reference from the current inputs. Dataset-specific calibration, reference IDs and annotation settings are excluded from binary import, including library paths saved in older files. Exchanging annotation configuration is a future extension.
