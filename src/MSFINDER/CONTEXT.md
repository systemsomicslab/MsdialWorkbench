# MSFINDER

MSFINDER application code and supporting libraries.

## What lives here

- MSFINDER application code.
- MSFINDER-specific support libraries and console app core code.

## How to work here

- Use this context when the task is specifically about MSFINDER.
- If a change touches shared infrastructure, read `src\Common\CONTEXT.md` as well.
- Make a release archive with `build_msfinder_release.ps1` in the repository root, not from a `bin` folder: the GUI project does not build the console, and the script checks that both programs and all databases are in the archive.

## Vocabulary

- Prefer the MSFINDER terms already used in this area.
