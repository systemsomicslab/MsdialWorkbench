# MS-FINDER: ranking with the organism of the sample

Experimental, console `predict` only, and off unless the method file names an organism. Without it, every output of
MS-FINDER is the same as before.

```
OrganismContextName=Arabidopsis thaliana
OrganismContextTable=C:\msfinder\organism-table.txt.gz
```

The name is a species, a genus or a family. An author name after the species is allowed. A species the table does not
have is looked up by its genus, and the console and `Organism context-*.txt` warn about it: an animal and a plant can have
the same genus name, for example Morus (gannets and mulberries), so check the family that is shown. If the name is unknown, has no family in the table, or belongs to more than one family,
the run stops with a message, because a score of 0 for every candidate would look like a result.

The two keys cannot be combined with `DiagnosticRuleEvaluation=True`. `MSFINDER.exe` keeps them in its settings file but
does not use them.

## Output

The `.sfd` files do not change. `Structure result-*.txt` has the same rows, columns and values as without the organism,
in the order of the new ranking, and these columns more:

| Column | Content |
| --- | --- |
| Rank with organism | Place in the list by total score and organism score |
| Rank without organism | Place by the total score alone, the usual order |
| Total score with organism | Sum of the two scores |
| Organism score | 0 to 0.1 |
| Organism score basis | The scaffold or the ontology that gave the score, with its counts |
| Reported in | The closest level the structure itself is reported in: species, genus or family |
| Report | The DOI of one such report, if the table has one |

`Organism context-*.txt` records the organism as it was found, and the source and checksum of the table.

## Score

A pair is one structure (first block of the InChIKey) in one organism. For the Murcko scaffold of a candidate, and for
its ontology (ClassyFire direct parent), the lift compares the family of the organism with the whole table:

    lift = max(0, log2(((k + 20 p) / (N + 20)) / p)),   p = t / M

- k of the N pairs of the family, and t of the M pairs of the table, have the scaffold or the ontology.
- The ontology of a candidate is the one MS-FINDER writes for it. A candidate without one can score by its scaffold only.
- The ontology of a structure in LOTUS is its direct parent there. LOTUS leaves that empty when the direct parent is a class
  or superclass, such as Stilbenes; the table then takes the class, or else the superclass.
- The 20 draws a family with few pairs to the frequency in the whole table.

    organism score = 0.25 max(0.4 min(1, lift(scaffold) / 4), 0.2 min(1, lift(ontology) / 4))

It is never negative: a structure that is rare or unknown in the family loses nothing. Only candidates that are already in
the list are scored, after the cut at `StructureMaximumReportNumber`.

A report of the candidate itself is shown but does not count. Scoring it raised the rank of structures the table knows and
lowered the rank of correct structures it does not know, which are the interesting ones.

A structure that is neither in the structure database nor in LOTUS (a user-defined library, PubChem) has no scaffold in
the table, so that only its ontology counts.

## What was measured

600 compounds with public reference spectra, not used to choose the score; settings and tests were fixed before the run.
In 533 the correct structure was in the candidate list. For the 424 compounds in LOTUS, the compound and all pairs known
only from its references were removed from the table before scoring.

| Correct structure in first place, change in percentage points | Difference | Lower limit (95 %) |
| --- | --- | --- |
| 424 compounds, own organism | +2.98 | +1.08 |
| The same with a wrong organism | -0.22 | -0.66 |
| 109 compounds not in LOTUS | -0.37 | -1.01 |
| Own organism against a wrong one of the same kingdom | +3.24 | +1.43 |

In this run the ontology counts used MS-FINDER's ontology for the structures in the candidate lists and the direct parent of
LOTUS for the others. The table takes all of them from LOTUS, as described above. Repeated on the same compounds with these
counts, all four tests pass again: +3.03 (lower limit +1.13), -0.22 (-0.67), -0.23 (-0.78) and +3.22 (+1.44).

Limits:

- 284 of the 424 are plant compounds. For the 140 animal compounds alone no benefit was shown (+1.64, lower limit -1.43),
  and with human as the organism (80 compounds) the change was -1.2 (-3.8 to 0). The table has 1,372 pairs for human.
- The gain in first places came from spectra of MassSpecGym (233 compounds, +5.4). For the other 191 it was +0.05. This
  split was made afterwards, and its cause is not known.
- The organisms come from LOTUS and the spectra from libraries. Samples were not tested.

## The table

The table is a separate file and not part of MS-FINDER. `src/MSFINDER/OrganismContext/make_table.py` makes it in about a
minute from the metadata file of a frozen LOTUS export (<https://doi.org/10.5281/zenodo.19360665>, CC BY 4.0) and the
structure database. Another export than LOTUS v11 has to be described with `--source`. The scaffolds are computed there with RDKit, for LOTUS and the database alike, so that the program
only looks them up.

It is a gzip file of tab-separated ASCII lines. The first line is `#MSFINDER-ORGANISM-TABLE` and the format version, 1.

| Line | Fields |
| --- | --- |
| `#source`, `#lotus`, `#structures`, `#rdkit` | Source and license; names and SHA-256 of the input files; RDKit version |
| `T` | Organism number, name, species, genus, family |
| `F` | Scaffold number, SMILES |
| `S` | InChIKey first block, scaffold number or empty, ontology or empty |
| `O` | InChIKey first block, organism number, number of references, one DOI or empty |
| `#end` | Number of `O` lines; a table without it is refused as incomplete |

Organisms and scaffolds are numbered from 0 in the order of the file, and the lines are in the order above.
