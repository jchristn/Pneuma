# Temporal facts (v0.2.0)

Source plan: `ENTERPRISE_IMPROVEMENTS.md`, item E15. Conventions: `CLAUDE.md`.
Branch: `feature/v0.2.0` (unreleased; ships with E11, E13, and E16).

Relationships in the knowledge graph gain **valid time**: when the fact was true, as the source states it. Pneuma also
records when it learned the fact. A newer fact that replaces an older one closes the older relationship instead of
deleting it, so the graph answers both "who leads the department now" and "who led it in 1925".

## Scope

In scope: classification output, relationship consolidation, a one-at-a-time ontology rule, time-aware `MaxOutgoing`,
`asOf` on the graph read routes and MCP graph tools, the graph editor, both operator dashboards, the three SDKs,
Postman, documentation, and Touchstone tests.

Out of scope:

- `asOf` on `/v1.0/query` and chat. Answers are grounded in chunk text, which already carries its dates; edges never
  reach the answer prompt. Filtering neighbor expansion by valid time would change little and is left for later.
- Valid time on nodes. Entities persist; it is the relationships between them that change.
- Transaction-time history of edge edits beyond what the curation edit log already records.

## Design decisions

- **T1. Tags, not schema.** An edge carries `validFrom` and `validTo` (optional), `observedUtc` (set when Pneuma
  first created the edge), and `supersededBy` (the edge that closed it). They live in the LiteGraph edge tags, like
  `confidence` and `weight`, so no migration is needed and every existing reader still works.
- **T2. Partial dates.** `validFrom` and `validTo` are `YYYY`, `YYYY-MM`, or `YYYY-MM-DD`, kept at the precision the
  source gives ("1914" stays "1914"). A value denotes its whole period: `validFrom=1914` starts on 1914-01-01 and
  `validTo=1939` ends on 1939-12-31. Both bounds are inclusive. A missing bound is open. Anything else the model
  returns is dropped and the relationship is kept without that bound.
- **T3. The classifier extracts bounds only when the text states them.** The output format gains optional
  `validFrom` and `validTo` per edge. The seeded `ontology.classify.format` prompt is updated, and unedited stored
  copies are healed on boot (the existing `HealPromptAsync` mechanism).
- **T4. Re-assertion respects time.** A re-asserted relationship (same from, to, and type) consolidates into an
  existing edge only when their valid periods overlap or either is unbounded. The existing edge's missing bounds are
  filled from the new assertion. Disjoint periods ("affiliated 1914 to 1920, and again from 1931") become separate
  edges.
- **T5. Supersession is opt-in per edge type.** A new ontology rule type, `OneAtATime` (edge type, optional source
  node type), declares that a node has one current relationship of that type, such as `HEADED_BY` or
  `AFFILIATED_WITH`. When a new edge of that type arrives with a `validFrom`:
  - an existing open edge from the same node to a different target with an earlier (or missing) `validFrom` is
    closed: its `validTo` becomes the new edge's `validFrom`, and `supersededBy` names the new edge;
  - if instead an existing edge starts later, the new edge is the historical one and is closed at that start.

  Without a `validFrom` nothing is closed: ingestion order says nothing about which fact is newer. Curated edges are
  never closed by ingestion. Rules use the existing `ontologyrules` columns, so no migration is needed.
- **T6. `MaxOutgoing` counts concurrent relationships.** "At most one HEADED_BY" means at most one at any instant,
  so a sequence of heads over time is no longer a violation. An edge without bounds overlaps everything, so behaviour
  for undated graphs is unchanged.
- **T7. `asOf` on graph reads.** `asOf` (same partial-date format) on the subgraph, path, node edges, and node
  neighbors routes and the matching MCP tools keeps only relationships whose valid period overlaps the `asOf` period.
  Undated relationships always pass. Without `asOf`, every relationship is returned, closed ones included.
- **T8. The editor sets valid time.** Edge create and update accept `validFrom` and `validTo` (empty string clears on
  update). Bad dates or `validFrom` after `validTo` are **400**. The duplicate check allows the same relationship
  twice when the periods do not overlap. Edit snapshots carry the tags, so revert restores the bounds.
- **T9. Dashboards.** The explorer has an "As of" field, draws closed relationships dashed with their period in the
  label, and shows the valid period, observed time, and superseding edge in the inspector. The edge form has valid
  from and valid to. The ontology editor offers the `OneAtATime` rule.

## Work items

- [x] Plan.
- [x] Core: `TemporalPeriod` parsing and overlap, edge tag constants, `CandidateEdge` bounds, output contract and
  prompt heal, definition renderer, differ, validator.
- [x] Merge: time-aware consolidation (T4), supersession (T5), observed time.
- [x] Rules: `OneAtATime` rule type, time-aware `MaxOutgoing` on candidates and on the stored graph (T6).
- [x] Reads: `asOf` on explorer subgraph and path, node edges and neighbors routes, MCP tools (T7).
- [x] Editor: valid time on edge create and update, duplicate check (T8), MCP curation tools.
- [x] Dashboards: explorer, inspector, edge form, ontology rule editor (T9), both dashboards.
- [x] SDKs (C#, JS, Python), Postman.
- [x] Tests: period parsing and overlap, consolidation, supersession, rule engine, `asOf` routes, editor validation.
- [x] Docs: REST_API.md, MCP_API.md, docs/ONTOLOGY.md, README.md, CHANGELOG.md, ENTERPRISE_IMPROVEMENTS.md.

## Known limitations

- Supersession needs a dated new fact. "Y is now the director" with no date closes nothing; a curator can set the
  bounds in the editor.
- A relationship closed at the year it was replaced and its successor both overlap that year, so `asOf=1939` can
  show both the outgoing and incoming head. Use a finer `asOf` (`1939-06`) to separate them when the sources are
  precise enough.
- Small models extract dates unevenly. Bounds the model leaves out leave the relationship open, never wrong.

## Progress log

- 2026-12-16: Implemented server, MCP, SDKs, dashboards, docs, and the `TemporalFacts` suite (8 cases). Full automated
  run: 385 tests, 382 passed, 3 skipped, 0 failed. Found and fixed on the way: MCP edge tools ignored a numeric
  `validFrom`; the C# SDK `IngestionStageEnum` lacked seven server stages.
