# Domain Docs

How the engineering skills should consume this repo's domain documentation when exploring the codebase.

## Before exploring, read these

- **`CONTEXT-MAP.md`** at the repo root if it exists — it points at one `CONTEXT.md` per context. Read the relevant one first.
- **`CONTEXT.md`** for the context you're working in.
- **`docs/adr/`** — read ADRs that affect the area you're about to change. Write all ADRs here, including decisions specific to one context. Identify the context in the decision.

If any of these files don't exist, **proceed silently**. Don't flag their absence; don't suggest creating them upfront.

## File structure

Multi-context layout:

```
/
├── CONTEXT-MAP.md
├── docs/adr/
└── src/
    ├── ordering/CONTEXT.md
    └── billing/CONTEXT.md
```

Single-context repositories keep `CONTEXT.md` at the root and ADRs in `docs/adr/`.

## Use the glossary's vocabulary

When your output names a domain concept (in an issue title, a refactor proposal, a hypothesis, a test name), use the term as defined in `CONTEXT.md`. Don't drift to synonyms the glossary explicitly avoids.

If the concept you need isn't in the glossary yet, note it as a gap for later documentation.

The glossary also names what users see (window titles, labels, menu items), but it is not a reason to change them: changing anything user-visible needs a reason of its own, and that rule wins. A user-visible string that differs from the glossary is not a defect by itself.

## Flag ADR conflicts

If your output contradicts an existing ADR, surface it explicitly rather than silently overriding:

> _Contradicts ADR-0007 (event-sourced orders) — but worth reopening because…_
