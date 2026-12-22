# Suspected in-source fragment

The built-in curation tag 7 (glyph IF) marks an ion that is likely a fragment of a heavier, coeluting ion and was made
in the ion source. It is a read-only automatic status like Lipid RT check passed. It neither sets Confirmed nor removes
a feature, and heights, areas, adduct types, peak links and peak groups do not depend on it. Use the tag filter to
include or exclude the candidates.

## Which ions are tagged

Characterization links an ion to a heavier, coeluting ion when its m/z is a product ion (at least 10 % of the base peak)
of the heavier ion. This link ("found in upper MS/MS") is a candidate only: it also joins [M+H]+ to [2M+H]+, and two
unrelated ions that happen to coelute. `InSourceFragmentDetector` judges every link in each analysis file. The heavier
ion is called the parent below.

The link is likely an in-source fragment when all of the following hold.

| Criterion | Default |
| --- | --- |
| The ion has the m/z of the product ion. The link allows the MS/MS tolerance, which joins neighboring ions too. | 5 mDa, or 15 ppm if wider |
| The ion does not have more charges than the parent. Charges are read from the isotope peaks. | |
| The ion is not a molecular ion (next section). | |
| The difference is the mass of a neutral loss: a formula of C, H, N, O, P, S and at most one halogen, the methyl radical, or above 200 Da a possible mass defect. | 3 mDa, or 5 ppm of the parent if wider |
| The two chromatographic peaks have the same shape: Pearson correlation of the MS1 chromatograms within the edges of the ion. | at least 0.8 |
| The ion is not much more intense, relative to the parent in MS1, than the product ion is relative to the precursor in the MS/MS spectrum. | at most 5 times |

An ion can have several parents. One likely link is enough.

## Molecular ions

An ion is taken as a molecular ion, and is not tagged for any parent, when other ions show it:

- the parent is its dimer or trimer, a salt or solvent cluster, or an adduct with another cation. A multimer must be
  noncovalent: in its MS/MS spectrum the monomer outweighs all heavier products, and the monomer is not lower than 0.3
  times the multimer. A disaccharide does not pass this test, so its hexose fragment can be tagged.
- its [M+Na]+ or [M+K]+, or [M+Cl]-, [M+Na-2H]-, [M+HCOO]- or [M+CH3COO]-, coelutes with the same peak shape (positive
  and negative mode, 5 mDa or 5 ppm). An in-source fragment rarely forms them.

Two cases are decided for one parent only:

- NH3 (positive mode), HCOOH and CH3COOH (negative mode) are losses and adducts. A library match of the parent decides.
  Without it, a parent 17.027 heavier is [M+NH4]+ if the ion has at least 0.3 times its height and the parent has no
  sodium or potassium adduct or dimer of its own; a parent heavier by HCOOH or CH3COOH is the formate or acetate adduct.
  [M+HCOO]- of a choline lipid loses HCOOCH3, which has the mass of CH3COOH; if the library matches of the file show
  formate adducts, that difference is a loss.
- an ion whose library match includes the retention time is not tagged for a parent without such a match. A match by m/z
  and MS/MS alone does not protect an ion, because an in-source fragment has the MS/MS spectrum of the free compound.

## Alignment

A spot does not take the tag of its representative file. It is tagged when

1. of the files that judged its peak, at least half say likely, and more say likely than molecular ion, and
2. its abundance does not contradict it. If both ions were detected in at least 5 files and their heights vary (standard
   deviation of the natural logarithm of at least 0.4), the logarithmic heights of the ion and the parent found in most
   files, or another likely parent, must correlate (r of at least 0.5).

## Limits

- The tag needs a product-ion link, which is made from precursor-selected MS/MS spectra. Data without these links (AIF,
  SWATH) and fragments below 10 % of the base peak get no tag. No tag does not mean that an ion is not a fragment.
- In direct infusion the peak shape and the coeluting adducts are not evaluated.
- Two coeluting compounds, one of which has the m/z of a product ion of the other, cannot be told from a fragment
  within one file. Only a library retention time or the abundances over the files tell them apart.

## Storage and existing projects

The judgment is stored in the peak link of the lighter ion (`LinkedPeakFeature.InSourceFragment`), and the tag in the
existing `_tags.xml` sidecar, keyed by master peak or master alignment ID:

```xml
<Tag Source="MsdialInSourceFragment/2">7</Tag>
```

Opening a result reads its saved tags and judges nothing. The first version tagged every linked ion with the source
`FoundInUpperMsMs`; these tags stay until the data are processed again. To refresh them, run the analysis again from
the identification step, with the alignment. This needs the raw data for the chromatograms. An alignment alone uses the
judgments saved with the peaks; peaks of the first version have none, so that the new alignment has no such tags.

Reprocessing replaces only the tags of these two sources. Tags of other sources and suppressions are respected.

## Background

- The three kinds of evidence (coelution with peak shape, the m/z in the MS/MS spectrum of the parent, and similar MS/MS
  spectra) and the correlation of 0.8 follow ISFrag: Guo et al., Anal. Chem. 2021, 93, 10243-10250,
  [doi:10.1021/acs.analchem.1c01644](https://doi.org/10.1021/acs.analchem.1c01644). The similarity of the MS/MS spectra
  is not a criterion here, because the spectrum of a weak fragment is often dominated by other ions of the isolation
  window, and true fragments such as hypoxanthine of inosine failed it.
- Many in-source fragments have the mass of a common metabolite, for example nucleotide diphosphates of triphosphates,
  so that the m/z and the MS/MS spectrum do not prove a metabolite: Xu, Lu and Rabinowitz, Anal. Chem. 2015, 87,
  2273-2281, [doi:10.1021/ac504118y](https://doi.org/10.1021/ac504118y).
