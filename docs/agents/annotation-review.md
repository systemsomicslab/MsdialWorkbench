# Annotation review

Compare the PR base and head on the same input and settings. Include the peaks that demonstrate the intended change and check whether any other peaks gained or lost an MS/MS or chain match. If peak IDs differ between runs, match the peaks by retention time, precursor m/z, and adduct.

For OAD or EAD seeded by LBM, also run the base with generated references disabled to capture LBM-only results for the same peaks. For other annotation workflows, label the base and head rows with the workflow under review.

Include this table in the review evidence. Take the representative annotation, match flags, and structure fields from the result for each run. Use `empty` for blank export fields, `n/a` for fields that do not apply, and `unverified` for fields you could not check.

| Peak ID | Run | Representative annotation | MS/MS matched | Chain matched | SMILES | InChIKey |
| --- | --- | --- | --- | --- | --- | --- |
| … | LBM only, PR base | … | … | … | … | … |
| … | OAD/EAD, PR base | … | … | … | … | … |
| … | OAD/EAD, PR head | … | … | … | … | … |

Use the base rows to establish whether each reported behavior predates the PR. Compare the identities of matched peaks when reporting match totals. When the representative annotation changes level, check the exported SMILES and InChIKey against the selected reference and report which fields changed.
