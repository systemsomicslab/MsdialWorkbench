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
| The ion is not a molecular ion, and the parent is not one of its clusters (next section). | |
| The difference is the mass of a neutral loss: a formula of C, H, N, O, P, S and at most one halogen, the methyl radical, or above 200 Da a possible mass defect. | 3 mDa, or 5 ppm of the parent if wider |
| The two chromatographic peaks have the same shape: Pearson correlation of the MS1 chromatograms within the edges of the ion. | at least 0.8, or 0.9 for an uncommon loss |
| For an uncommon loss, the ion has a distinct peak and is not a ripple of a background: mean height of the two peak edges relative to the top. | below 0.6 |
| The ion is not much higher than the parent. | at most 10 times |
| The ion is not much more intense, relative to the parent in MS1, than the product ion is relative to the precursor in the MS/MS spectrum. | at most 10 times; 3 times if the ion is higher than the parent and the correlation is below 0.95; 2 times for an uncommon loss |

An ion can have several parents. One likely link is enough.

A loss is common if many compounds have it: H2O, NH3, CO, CO2, CH3, CH2O, CH3OH, C2H4, HCN, ketene, acetic acid and
other small molecules, methylamines, H2S, CH3SH, SO2, SO3, HPO3, H3PO4, HNO2, hydrogen halides, one or two sugar
residues, and each of these with up to two of H2O, NH3, CO and CO2 more. Every other loss with a possible formula, for
example an acyl chain or an amino acid, is uncommon. Most mass differences above 60 Da have a formula, so that it is
weak evidence, and the peaks have to say more. Any loss between two metal ions (see below) is treated as uncommon.

## Molecular ions

An ion is taken as a molecular ion, and is not tagged for any parent, when other ions show it:

- the parent is its dimer or trimer, a salt or solvent cluster, or an adduct with another cation. A multimer must be
  noncovalent: the monomer is not lower than 0.3 times the multimer, and in the MS/MS spectrum of the multimer it
  outweighs the heavier products. Products that no neutral loss explains are not counted, because the spectrum of a weak
  dimer is mostly noise.
- its [M+Na]+ or [M+K]+, or [M+Cl]-, [M+Na-2H]-, [M+HCOO]- or [M+CH3COO]-, coelutes with the same peak shape (positive
  and negative mode, 5 mDa or 5 ppm). An in-source fragment rarely forms them.

The other cases are decided for one parent only, so that the ion can still be a fragment of another one:

- The parent is lower than the ion, and the dimer of the ion coelutes, often as this parent. The parent is then a cluster
  of the ion, whatever its MS/MS spectrum shows. A higher parent is not excluded: the anhydrohexose ion of a
  disaccharide seems to have a dimer as well (a fragment with both hexoses), but the disaccharide is higher.
- The parent is the cluster of two molecules: the "neutral loss" coelutes as an ion of its own, and both ions are at
  least 5 times as high as the parent.
- NH3 (positive mode), HCl, HCOOH and CH3COOH (negative mode) are losses and adducts. A library match of the parent
  decides. Without it, a parent 17.027 heavier is [M+NH4]+ if the ion has at least 0.3 times its height and the parent
  has no sodium or potassium adduct or dimer of its own; a parent heavier by HCl, HCOOH or CH3COOH is the chloride,
  formate or acetate adduct. [M+HCOO]- of a choline lipid loses HCOOCH3, which has the mass of CH3COOH; if the library
  matches of the file show formate adducts, that difference is a loss.
- Some clusters also have the mass of a loss, for example those with CH3CN, HBr, HNO3 or H2SO4 (H2SO4 in negative mode
  only). The parent is such a cluster only if the ion has at least 0.3 times its height.
- An ion whose library match includes the retention time is not tagged for a parent without such a match. A match by m/z
  and MS/MS alone does not protect an ion, because an in-source fragment has the MS/MS spectrum of the free compound.

## Water, methanol and 2-propanol

[M+H+CH3OH]+ and [M+H]+ differ as a methyl ester and its fragment do. The same holds for water, two CH3OH, CH3OH with H2O, and
2-propanol, for [M+Na]+, and for [M-H]- in negative mode. The difference is a loss unless there is evidence of a cluster of
the solvent:

- The ion has at least half the height of the parent, the precursor has less than 10 % of the base peak in the MS/MS spectrum
  of the parent, and the spectrum has no product that only a molecule gives. Such a product is heavier than the ion, has at
  least half the intensity of the ion, and comes from another loss than the replacement of CH3OH by H2O.
- Water is held more strongly, and its loss is the most common one. A difference of H2O is a cluster only if [ion + CH3OH]
  coelutes too: a correlation of at least 0.8 in the MS1 data, with or without a detected peak, and at least 0.2 times the
  height of the ion or the parent, whichever is lower. The precursor may then have up to half of the base peak. The same
  evidence, with [ion + H2O], applies to a difference of CH3OH.
- A parent with a library match as [M+H]+ or [M-H]-, or with a sodium, potassium or other adduct of its own, is a molecule and
  no cluster.

Metal ions with ligands of the solvent (water, methanol, formic acid, acetonitrile) are common in the background and in the
wash step. They exchange the ligands, so that two of them can also differ by CO, C2H4 or ketene. In positive mode, two singly
charged ions below m/z 500 whose masses are up to 0.15 below a whole number are taken as metal ions. If [ion + H2O] or
[ion + CH3OH] coelutes with the lighter one, the heavier one is its cluster, whatever the difference and the heights.

This rules out one parent only, because a fragment takes up solvent as well.

## Alignment

A spot does not take the tag of its representative file. It is tagged when

1. at least half of the files that judged its peak say likely, and fewer than one in five say molecular ion. A file
   without a judgment counts half against the tag if both the ion and a likely parent with an MS/MS spectrum were detected
   there. It is weak evidence, because a product ion below 10 % of the base peak has no link.
2. its abundance does not contradict it. If both ions were detected in at least 5 files and their heights vary (standard
   deviation of the natural logarithm of at least 0.4), the logarithmic heights of the ion and the parent found in most
   files, or another likely parent, must correlate (r of at least 0.5).

## Limits

- The tag is a suspicion. In a test with exchanged MS/MS spectra (each parent got the spectrum of another ion of similar
  m/z and another retention time), some ions passed all criteria by chance: 11 % of the number with the right spectra in
  a positive Orbitrap set, and 9 and 20 % in two negative Q-TOF sets. This is an upper estimate, because related
  compounds share fragments. Of the links, it was below 1 % for common losses below 30 Da in the Orbitrap set, 5 to 8 %
  for all common losses, and up to 24 % for uncommon ones.
- The neutral loss is a sharp criterion for small and common losses only. Of random mass differences with a usual mass
  defect, 9 % have a possible formula below 40 Da, 45 % at 60 to 80 Da, and 70 to 90 % above. The common losses cover 6 to
  16 % below 100 Da and less above.
- A cluster with solvent that is lower than half the parent, or that survives in MS/MS, looks like a loss and can be tagged.
  A methyl ester without a product of another loss, a precursor, an adduct or a library match looks like a cluster and is not
  tagged for this parent. A cluster with water in a solvent without methanol cannot be told from a loss.
- Fragments of an uncommon loss with a correlation of 0.8 to 0.9 are not tagged, for example in data with few MS1 scans per
  peak.
- An ion that is seen in one file only is judged by that file only. The slow tail of an intense peak, which is detected as
  many small peaks, can still give such tags.
- The tag needs a product-ion link, which is made from precursor-selected MS/MS spectra. Data without these links (AIF,
  SWATH) and fragments below 10 % of the base peak get no tag. No tag does not mean that an ion is not a fragment.
- A fragment that is more than 10 times as high as what is left of its parent is not tagged.
- In direct infusion the peak shape, the peak edges and the coeluting adducts and clusters are not evaluated.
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
