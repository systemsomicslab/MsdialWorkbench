# Import existing analysis parameter formats

MSDIAL5 uses its existing text method file and binary parameter file formats for exchange between the GUI and console. Import applies the analysis settings the destination can use and reports the settings it skipped. A text import in the GUI overlays the current settings, since omitted keys should not erase edits in progress.

The binary parameter file remains compatible with existing files. A dataset's annotation library and annotator configuration is stored separately from its analysis parameters. Exchanging that configuration is a future extension.
