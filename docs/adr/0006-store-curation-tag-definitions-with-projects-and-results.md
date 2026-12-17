# Store curation tag definitions with projects and results

Keep user-defined curation tag definitions in the project so its analysis peaks and alignment spots use the same definitions and collaborators can open the project with the same tag names. Personal curation tag defaults supply the initial definitions when a project is created.

When writing a result's `_tags.xml`, include the definitions as they stand at save time in `<Definitions>` so an external tool can resolve the tag IDs to names from the result and its tag file alone. Within MS-DIAL, an open project uses its own definitions for its results, so a rename appears consistently across its peak spot tables.
