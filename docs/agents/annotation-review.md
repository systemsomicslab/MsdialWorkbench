# Annotation review

## Choose what to validate

- **Fixed-reference check.** Pass a known reference and an observed spectrum to the annotation routine to check how it evaluates that pair.
- **Automatic annotation.** Reprocess the same raw data on the PR base and head, starting with peak detection and candidate search. Check whether the expected candidate was available to the search and which candidate became the representative annotation.
- **Comparison with curated annotations.** When a curated table or project is available, use it as the expected result for the comparison. Keep curated labels out of the automatic annotation inputs and identify them separately in the review evidence.

Before reprocessing, record the raw files, polarity, fragmentation method, library version, and search settings used in each run. Check for duplicate copies or different formats of the same acquisition. Check that the target lipid class is enabled where the method filters by class. For candidates expected from an LBM search, check that the selected LBM contains the relevant references. If the available data cannot exercise a workflow, mark that workflow as `unverified`.

## Compare results

Compare the PR base and head on the same input and settings. Include the peaks that demonstrate the intended change and check whether any other peaks gained or lost an MS/MS or chain match. If peak IDs differ between runs, match the peaks by retention time, precursor m/z, and adduct.

For OAD or EAD seeded by LBM, also run the base with generated references disabled to capture LBM-only results for the same peaks. For other annotation workflows, label the base and head rows with the workflow under review.

Include this table in the review evidence. Take the representative annotation, match flags, and structure fields from the result for each run. Use `empty` for blank export fields, `n/a` for fields that do not apply, and `unverified` for fields you could not check.

| Peak ID | Run | Representative annotation | MS/MS matched | Chain matched | SMILES | InChIKey |
| --- | --- | --- | --- | --- | --- | --- |
| … | LBM only, PR base | … | … | … | … | … |
| … | OAD/EAD, PR base | … | … | … | … | … |
| … | OAD/EAD, PR head | … | … | … | … | … |

Use the base rows to establish whether each reported behavior predates the PR. Compare the identities of matched peaks when reporting match totals. When the representative annotation changes level, check the exported SMILES and InChIKey against the selected reference and report which fields changed.
