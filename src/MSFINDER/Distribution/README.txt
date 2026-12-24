MS-FINDER
=========

This folder has two programs that share one set of databases:

  MSFINDER.exe             the program with windows
  MsfinderConsoleApp.exe   the same calculations from the command line

Both need Windows (64-bit) with .NET Framework 4.7.2 or later; Windows 10 and 11 have it.
BUILD-INFO.txt names the source commit and the databases, SHA256SUMS.txt has the checksum of every file.


Install
-------

Unzip the whole folder. Keep its files together: both programs look for the databases in the Resources folder
beside them. Use a place you can write to, not Program Files, because MSFINDER.exe keeps its settings
(MSFINDER.INI, LipidQueries.INI) in this folder.


Databases
---------

Both programs search the structures in MsfinderStructureDB-VS16.esd and the formulas in MsfinderFormulaDB-VS14.efd.
Resources\sources.md names the sources of both, their terms of use, and what to cite.

v3.61 to v3.74 used MsfinderStructureDB-VS15.esd and MsfinderFormulaDB-VS13.efd. To go on with these two, copy
MsfinderStructureDB-VS15.esd from the Resources folder of the old version into the new one, and choose both files:
in the parameter window of MSFINDER.exe, or with StructureDbFileName and FormulaDbFileName in the method file.
The compound classes of the structures come from InchikeyClassyfireDB-VS6.icd in either case.


Command line
------------

In a command prompt opened in this folder, this runs the example:

  MsfinderConsoleApp.exe predict -i Example -o Example-result -m MsfinderConsoleApp-Param.txt

  predict    molecular formula and structure prediction
  mssearch   search in the spectral library
  annotate   assign fragments to spectra whose structure is known (only -i and -m)
  generate   in silico fragments of the SMILES in a text file (-i <file> -o <file>)
  diagrules  evaluate the diagnostic-ion rules on an MSP file (experimental)

  -i  a folder with .mat or .msp files, one spectrum per file, or a text file that lists such folders
  -o  the folder for the result tables; make it first for mssearch
  -m  the method file; MsfinderConsoleApp-Param.txt explains its keys

Put a path with spaces in quotation marks. Do not end a quoted path with a backslash.

predict writes "Formula result-<number>.txt" and "Structure result-<number>.txt" into the output folder, and
one .fgt file and one folder of .sfd files per spectrum beside the input files. "Databases-<number>.txt" in the
output folder has the names and the SHA-256 of the database files the run used.

predict, mssearch, annotate and generate end with the exit code 1 when they finished. Every other code is a
failure: -1 when they stopped with a message, another number when the program broke off with an error.
diagrules ends with 0 when it finished.


Citation
--------

Tsugawa et al. Hydrogen Rearrangement Rules: Computational MS/MS Fragmentation and Structure Elucidation Using
MS-FINDER Software. Anal. Chem. 2016, 88, 7946-7958.

Source and questions: https://github.com/systemsomicslab/MsdialWorkbench
