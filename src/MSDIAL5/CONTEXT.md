# MSDIAL5

Current mainline MSDIAL development. Unless told otherwise, this is the primary context to work in.

## What lives here

- MSDIAL5 application code and supporting libraries.
- Feature work, bug fixes, and refactors currently under active development.

## How to work here

- Prefer this context for all default development tasks.
- Always read `src\Common\CONTEXT.md` because MSDIAL5 depends on the shared foundation code.
- If a change touches shared behavior, check whether the same path exists in MSDIAL4 before editing.

## Vocabulary

- Use the names already established by the MSDIAL5 code paths and UI.
- If a term is shared with Common, keep the wording consistent across both contexts.

## Language

**Peak information panel**:
The detail panel for the selected peak in an analysis file or the selected spot in an alignment result. It is labeled “Peak” in the main result views and “Peak information” in imaging views.

**Peak spot table**:
The table listing the alignment spots of an alignment result, or the peaks of an analysis file, with their name, ontology and comment. The UI opens it from "Show ion table".
_Avoid_: ion table (except when naming the UI command)

**Sample chromatogram table**:
The table of one alignment spot's samples: one row per sample, with its chromatogram and its aligned peak's height and area. It follows the spot selected in the Peak spot table.
_Avoid_: sample table viewer

**Manual peak editor**:
The window where the person sets one sample's aligned peak by hand: its top and its left and right edges on that sample's chromatogram. It is opened from a row of the Sample chromatogram table.
_Avoid_: manual peak picking viewer

**Method file**:
A plain-text `Key: value` file that declares analysis settings for a processing mode.
_Avoid_: config file, parameter file (when referring to the text format)

**Binary parameter file**:
An `.mdparameter` file containing the analysis parameters saved from a dataset in the GUI.

### Lipid annotation

**Species-level annotation (SL)**:
A lipid annotation that gives the lipid class and the combined composition of its chains, for example `PC 34:1`.

**Molecular species-level annotation (MSL)**:
A lipid annotation that identifies the composition of each chain without assigning the chains to specific positions, for example `PC 16:0_18:1`.

**Position-level annotation**:
A lipid annotation that assigns each chain composition to its position in the lipid structure. For glycerolipids this specifies sn positions, as in `PC 16:0/18:1`. For sphingolipids this distinguishes the sphingoid base from the N-linked chain.

**Double bond position annotation**:
A lipid annotation that locates a double bond within a chain, for example `PC 16:0_18:1(9)`. The double bond position and the chain's position in the lipid describe different structural features.

### Peak spot curation

**Standard curation tag**:
A curation tag provided by MS-DIAL. The standard manual tags are Confirmed, Low quality spectrum, Misannotation, Coelution (mixed spectra), and Overannotation.

**Confirmed**:
A curation tag indicating that a person reviewed the current annotation of a peak or alignment spot and judged it acceptable.

**Lipid RT check passed**:
A curation tag indicating that the automated lipid retention-time check passed for the current annotation of a peak or alignment spot. The check controls this tag.

**Misannotation**:
A curation tag indicating that a person judged the current annotation to be incorrect. It can coexist with Lipid RT check passed.

**Project curation tag definition**:
A definition for a user-defined curation tag that belongs to a project and is available to anyone who opens it.

**Personal curation tag defaults**:
A user's preferred tag definitions for new analysis projects.

**Tag cell**:
The Peak spot table cell that shows pinned tags in consistent positions across rows and fills the remaining slots with tags applied to that row. A count of hidden tags opens the complete list of applied tags for the row.

**Pinned curation tag**:
A curation tag with a dedicated slot on each row of the Peak spot table, offering one-click editing for manual tags and a status indicator for Lipid RT check passed. Confirmed is the only default pin, and additional pins are personal preferences.

**Basic tag filter**:
A Peak spot table filter where each tag can be included, excluded, or left unspecified. A row must match at least one included tag when any are specified and must be free of every excluded tag.
