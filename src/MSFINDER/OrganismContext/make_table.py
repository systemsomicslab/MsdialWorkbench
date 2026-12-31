"""Makes the organism table that MsfinderConsoleApp reads (OrganismContextTable in the method file).

Input is the metadata file of a frozen LOTUS export (https://doi.org/10.5281/zenodo.19360665, CC BY 4.0) and the
MS-FINDER structure database (.esd). Output is one gzip text file; its format is in docs/msfinder-organism-context.md.
Needs pandas and RDKit.

    python make_table.py 260413_frozen_metadata.csv.gz MsfinderStructureDB-VS15.esd organism-table.txt.gz
"""
import argparse
import gzip
import hashlib
import io
from multiprocessing import Pool
from pathlib import Path

import pandas as pd
import rdkit
from rdkit import Chem, RDLogger
from rdkit.Chem.Scaffolds import MurckoScaffold

COLUMNS = {
    "structure_inchikey": "inchikey", "structure_smiles_2D": "smiles",
    "structure_taxonomy_classyfire_02superclass": "superclass", "structure_taxonomy_classyfire_03class": "class",
    "structure_taxonomy_classyfire_04directparent": "direct_parent", "organism_wikidata": "organism", "organism_name": "name",
    "organism_taxonomy_06family": "family", "organism_taxonomy_08genus": "genus", "organism_taxonomy_09species": "species",
    "reference_wikidata": "reference", "reference_doi": "doi",
}
LOTUS_V11 = "09885dcfb3bc0e6d700fefcd5778e91446a1f9d5d2fbbcbf00eb5d2e83b68844"
LOTUS_V11_SOURCE = "LOTUS v11, 2026-04-13, https://doi.org/10.5281/zenodo.19360665, CC BY 4.0"


def scaffold(smiles):
    """The Murcko scaffold without stereochemistry; empty for a structure without a ring or one RDKit cannot read."""
    RDLogger.DisableLog("rdApp.*")
    try:
        molecule = Chem.MolFromSmiles(smiles)
        if molecule is None:
            return ""
        Chem.RemoveStereochemistry(molecule)
        return MurckoScaffold.MurckoScaffoldSmiles(mol=molecule) or ""
    except Exception:  # RDKit raises plain exceptions for some valences
        return ""


def clean(text):
    """Text that fits one tab-separated ASCII field."""
    if not isinstance(text, str):
        return ""
    return " ".join(text.encode("ascii", "replace").decode("ascii").split())


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as file:
        for block in iter(lambda: file.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("lotus", type=Path)
    parser.add_argument("esd", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--source", help="release, date, link and license of the export; needed for another one than LOTUS v11")
    parser.add_argument("--processes", type=int, default=8)
    args = parser.parse_args()

    lotus_sha256 = sha256(args.lotus)
    if not args.source and lotus_sha256 != LOTUS_V11:
        parser.error("this is not the metadata file of LOTUS v11; describe it with --source")
    source = args.source or LOTUS_V11_SOURCE

    lotus = pd.read_csv(args.lotus, usecols=list(COLUMNS), dtype=str, keep_default_na=False, na_values=["", "NA"])
    lotus = lotus.rename(columns=COLUMNS)
    lotus["block"] = lotus["inchikey"].str[:14]
    lotus = lotus[lotus["block"].str.fullmatch("[A-Z]{14}")]
    lotus["genus"] = lotus["genus"].fillna(lotus["name"].str.split().str[0])
    lotus["species"] = lotus["species"].fillna(lotus["name"].where(lotus["name"].str.contains(" ")))

    # first() takes the first value that is not missing. ClassyFire's direct parent of a structure can be a class or a
    # superclass, and LOTUS leaves the direct parent empty then.
    structures = lotus.groupby("block", sort=False)[["smiles", "direct_parent", "class", "superclass"]].first()
    structures["ontology"] = structures["direct_parent"].fillna(structures["class"]).fillna(structures["superclass"])
    database = {}
    with open(args.esd, encoding="utf-8", errors="replace") as file:
        names = next(file).rstrip("\r\n").split("\t")
        if len(names) < 7 or names[2] != "Short InChIKey" or names[6] != "SMILES":
            parser.error(f"{args.esd.name} is not the text file of the structure database")
        for line in file:
            fields = line.rstrip("\r\n").split("\t")
            if len(fields) > 6 and fields[2] not in structures.index:
                database.setdefault(fields[2], fields[6])

    with Pool(args.processes) as pool:
        lotus_scaffolds = pool.map(scaffold, structures["smiles"], chunksize=1000)
        database_scaffolds = pool.map(scaffold, database.values(), chunksize=1000)
    ids = {text: number for number, text in enumerate(sorted({text for text in lotus_scaffolds if text}))}

    taxa = lotus.groupby("organism", sort=True)[["name", "species", "genus", "family"]].first()
    taxon_ids = {organism: number for number, organism in enumerate(taxa.index)}
    pairs = lotus.sort_values(["block", "organism", "doi"], kind="stable").groupby(["block", "organism"], sort=True)
    pairs = pairs.agg(references=("reference", "nunique"), doi=("doi", "first")).reset_index()

    header = [
        "#MSFINDER-ORGANISM-TABLE\t1", "#source\t" + clean(source),
        f"#lotus\t{args.lotus.name}\t{lotus_sha256}", f"#structures\t{args.esd.name}\t{sha256(args.esd)}",
        "#rdkit\t" + rdkit.__version__,
    ]
    in_database = 0
    unfinished = args.output.with_name(args.output.name + ".part")
    with open(unfinished, "wb") as raw, gzip.GzipFile(fileobj=raw, mode="wb", mtime=0, filename="") as packed, \
            io.TextIOWrapper(packed, encoding="ascii", newline="\n") as out:
        for line in header:
            out.write(line + "\n")
        for organism, row in taxa.iterrows():
            out.write("\t".join(["T", str(taxon_ids[organism]), *(clean(row[c]) for c in ("name", "species", "genus", "family"))]) + "\n")
        for text, number in ids.items():
            out.write(f"F\t{number}\t{text}\n")
        for block, text, ontology in zip(structures.index, lotus_scaffolds, structures["ontology"]):
            out.write(f"S\t{block}\t{ids.get(text, '')}\t{clean(ontology)}\n")
        for block, text in zip(database, database_scaffolds):
            if text in ids:
                in_database += 1
                out.write(f"S\t{block}\t{ids[text]}\t\n")
        for row in pairs.itertuples(index=False):
            out.write(f"O\t{row.block}\t{taxon_ids[row.organism]}\t{row.references}\t{clean(row.doi)}\n")
        out.write(f"#end\t{len(pairs)}\n")
    unfinished.replace(args.output)
    print(f"organisms {len(taxa)}, scaffolds {len(ids)}, structures {len(structures)} + {in_database} of {len(database)}, pairs {len(pairs)}")
    print(f"{args.output.name} {args.output.stat().st_size} bytes, sha256 {sha256(args.output)}")


if __name__ == "__main__":
    main()
