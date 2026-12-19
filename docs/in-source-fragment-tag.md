# Suspected in-source fragment

Built-in curation tag 7 (glyph IF) is a read-only automatic status like Lipid RT
check passed. It neither sets Confirmed nor removes a feature. Use the existing
tag filter to include or exclude candidates. Molecular ion tests isotope weight
zero; a fragment can be monoisotopic and still pass that filter.

Analysis and alignment use the existing `_tags.xml` sidecar, keyed by master
peak or master alignment ID respectively. The selected entry is:

```xml
<Tag Source="FoundInUpperMsMs">7</Tag>
```

Characterization rebuilds product links from MS/MS evidence. Only the lower
m/z endpoint of a reciprocal link qualifies. Coelution and correlation alone
do not qualify. Alignment uses the refiner's file-based links, not a vote over
analysis tags. Rebuilding clears old alignment product links before mapping
file peak IDs to current alignment IDs, preserving the original file evidence.
Evidence omitted by representative-file selection may not reach alignment.

Reprocessing withdraws only tag 7 owned by this exact source when support
disappears. Other sources and suppressions are respected. Opening an older
result reads its saved tags; it does not rerun characterization.
