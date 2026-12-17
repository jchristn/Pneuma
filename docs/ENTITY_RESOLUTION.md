# Entity resolution

Documents name the same thing in different ways: "Ada Lovelace", "A. Lovelace", "Dr. Ada Lovelace (mathematician)";
"IBM", "I.B.M.", "International Business Machines". Without entity resolution each spelling becomes its own node and the
facts about one entity are split across several. Entity resolution matches each extracted entity to the node the subject
already has for it, records the other spellings as aliases, and asks a person when it cannot tell.

The REST contract is in [`REST_API.md`](../REST_API.md#entity-resolution), the MCP tools in [`MCP_API.md`](../MCP_API.md),
and the metric in [`TELEMETRY.md`](../TELEMETRY.md). The design decisions are recorded in
[`archive/ENTITY_RESOLUTION.md`](../archive/ENTITY_RESOLUTION.md).

## How ingestion resolves an entity

Entity resolution is its own ingestion stage, `EntityResolution`, between `OntologyCanonicalization` and `GraphMerge`.
It appears in every job's log with counts, for example "resolved 3 name variant(s) to existing entities (1 by alias,
1 by name similarity, 1 confirmed by the model); 1 queued for review".

For each extracted entity (system nodes such as `Source` and `Cell` are never resolved):

1. **Exact name.** If the subject already has a node of the same type with the same canonical name, the graph merge
   uses it, as it always has. Nothing is recorded.
2. **Alias.** If a node of the same type has the entity's normalized name as an alias, the entity resolves to it.
3. **Similarity.** The entity's name is compared with the names and aliases of the subject's nodes of the same type, and
   the best few (`MaxCandidates`) are kept.
   - At or above `AutoMergeThreshold` (0.95) the entity resolves to the best match.
   - Between `ReviewThreshold` (0.85) and `AutoMergeThreshold`, the entity is put to the **subject's completion model**
     as a multiple-choice question: which of its best matches (up to `MaxOptionsPerMention`, labeled A, B, C) is the same
     entity, if any? The model sees the mention's name, type, and what the document says about it, and each option's
     name, type, aliases, description, and neighbors. It may pick any option, not only the best-scoring one. A pick at
     or above `ModelConfirmThreshold` (0.7) resolves the entity to that option. *None* at that confidence marks
     **every** option shown **Distinct**. Anything else (unsure, low confidence, an unreadable answer, a label that was
     not offered, or no model) creates a new node and puts the pair with the best-scoring option in the **review queue**.
     The questions are not asked one at a time: they are collected for the whole document first and sent in batches
     (see [The model call](#the-model-call)).
   - Below `ReviewThreshold` the entity is new.
4. **Within the document.** New entities of one job that name the same thing (at or above `AutoMergeThreshold`) become one
   node.

When an entity resolves to an existing node, its name is added to that node's aliases, so the next document that uses
it resolves by alias without any scoring or model call. Pairs marked Distinct, by the model or by a person, are never
put to the model or the queue again.

The stage never fails a job: if it hits an error, the job carries a warning and the remaining entities are merged by exact
name, as before.

### Name normalization and scoring

Before comparing, a name is folded to a normal form: lower case; accents removed ("Müller" → "muller"); `&` read as
"and"; apostrophes dropped; other punctuation treated as spaces; a trailing parenthetical or bracket removed
("Mercury (planet)" → "mercury"); a leading "The" removed; honorifics removed ("Dr.", "Prof.", "Sir", ...); trailing
degrees and corporate suffixes removed ("PhD", "Inc.", "Corp.", "Ltd", "GmbH", ...); and dotted initials joined
("I.B.M." → "ibm"). If folding would leave nothing, the plain form is kept.

The score of two normal forms is the best of:

| Rule | Score | Example |
|---|---|---|
| Jaro-Winkler similarity of the whole names | 0–1 | "Jon Smith" / "John Smith" |
| Initials: same number of words and the same last word; every other word matches or is its initial (at least one is) | 0.92 | "A. Lovelace" / "Ada Lovelace" |
| Acronym: one name is a single 2–8 letter word equal to the initials of the other's words (small words such as "of", "and", "the", "for" may be skipped) | 0.90 | "IBM" / "International Business Machines" |

When the names carry different generation markers or numbers ("Jr." / "Sr.", "II" / "III", "Windows 10" / "Windows 11")
the score is capped at 0.80, below the default review threshold, so they are never merged automatically or queued.

With the defaults, initials and acronyms are always in the review band: the model decides, and without a model they are
queued for review. Lower `AutoMergeThreshold` to 0.9 to merge them without asking.

## Nodes from structured sources

A crawler that reads records (the rows of a SQL query in Mapping mode, or Confluence pages and their authors) knows the key of each entity, and the
node keeps it as a tag (`externalId.<space>:<key>`). These entities are resolved in this order:

1. A node that already has the key is the entity, whatever its name is now. A renamed record keeps its node, and the old
   name becomes an alias.
2. Otherwise the steps above run on the name, so the record joins the node your documents created. The node then has the
   key too.
3. Two records with different keys in one key space are never joined, even when their names match.

A node can have keys from several sources. Merging nodes by hand keeps the keys of both. When no model is in use for the
record, a doubtful match goes to the review queue.

## Aliases

A node's aliases are kept in two tags that Pneuma manages:

- `aliases` — a JSON array of the names as written, at most 50, shown in the node details panel.
- `alias.<normalized name>` = `true` — one tag per normal form, so ingestion can find the node by an exact tag lookup.
  A normal form longer than 200 characters is shortened to 180 characters plus a hash.

Both are reserved: the graph editor refuses them in `tags` (`400 ReservedTag`) and keeps them when a person replaces a
node's tags. They are added by ingestion when an entity resolves, by a merge, and when a new node is created with its
name.

## The review queue

The **Resolution** tab of the graph workspace (subject and admin dashboards) lists the subject's outcomes, newest first,
filtered to the review queue by default. Each row shows the extracted name, the node it resembled, the score, how it was
found, and the model's reason. For a queued pair:

- **Merge** merges the node ingestion created into the existing node (as a manual merge does, below) and marks the
  outcome Merged.
- **Not the same** keeps both nodes and marks the pair Distinct, so it is never suggested again.

Both record who decided, when, and why, and are audited. The same queue is available over REST
(`GET /v1.0/subjects/{id}/entity-resolutions?decision=Review`) and MCP (`pneuma_entity_resolutions_list`,
`pneuma_entity_resolution_decide`).

Permissions are the graph editor's (`GraphNode` with the subject as the resource id): `Read` to list, `Write` to mark a
pair distinct, `Delete` to merge (a merge deletes a node). The built-in `Editor` role can do all three; `Viewer` can only
read.

## Merging nodes by hand

Duplicates also turn up by browsing the graph. In the node details panel, **More → Merge into…** picks the node to keep
and asks for confirmation; `POST /v1.0/graph/nodes/{id}/merge { intoNodeId, reason }` and the MCP tool
`pneuma_graph_merge_nodes` do the same. A merge:

1. moves every relationship of the merged node, including its provenance links to sources, to the node that remains;
2. folds a relationship that would duplicate one the remaining node already has into it (weights combine, corroborations
   add);
3. drops relationships between the two nodes;
4. adds the merged node's names and aliases to the remaining node, which keeps its own type, name, and content and is
   marked curated;
5. deletes the merged node.

It is recorded as one `Merge` edit in the graph history, with both nodes and every relationship before and after, and as
a `Manual` entity resolution outcome.

**Undoing a merge.** Reverting the `Merge` edit re-creates the merged node (with a new id), moves its relationships back,
re-creates the links between the two, and restores the remaining node's names. If the merge folded duplicate
relationships together, their separate weights no longer exist, so the revert is refused (`409 NotRevertible`); split
the node by hand instead.

Merging changes only graph ids of entity nodes. Search hits in RecallDB point at `Cell` and `Source` nodes, which are
never merged, so search is unaffected.

## Settings

The `EntityResolution` section of `pneuma.json` (in Kubernetes, `server.config.entityResolution` in the chart's values).
A restart applies changes.

| Setting | Default | Meaning |
|---|---|---|
| `enabled` | `true` | Run the stage. When false, entities resolve by exact canonical name only. |
| `autoMergeThreshold` | `0.95` | At or above this score an entity resolves without asking. 0–1. |
| `reviewThreshold` | `0.85` | Below this score an entity is new. Between this and `autoMergeThreshold` the model is asked. 0–1; never above `autoMergeThreshold`. |
| `modelConfirmThreshold` | `0.7` | The model's pick of an option, or its answer *none*, counts only at or above this confidence. 0–1. |
| `useModel` | `true` | Ask the subject's model about the review band. When false those entities go straight to the queue. |
| `maxCandidates` | `5` | Existing nodes kept as candidates for one entity. 1–50. |
| `maxComparisonNodes` | `5000` | Existing nodes of one type loaded per job for comparison. 100–100000. A subject with more nodes of one type compares against the first ones loaded only. |
| `maxModelCallsPerJob` | `25` | Model calls one job may make. Each call carries up to `maxMentionsPerCall` entities; entities left once the calls are used up are queued. 0–1000. |
| `maxOptionsPerMention` | `3` | Existing nodes offered to the model as options for one entity, best score first. 1–5. |
| `maxMentionsPerCall` | `8` | Entities put to the model in one call. 1–25. |

### The model call

The model is the subject's completion (classification) model. Entity resolution first scores every extracted entity of
the document without the model, and collects those in the review band; a name the document's extraction produced more
than once is asked about once. It then asks about them in batches of up to `maxMentionsPerCall` per call, so a
document typically costs one model call for entity resolution rather than one per doubtful pair. Each call runs at
temperature 0 with an output budget of 128 tokens plus 96 per entity (at most 4096).

The prompt is the `entity.resolve` prompt (system), editable per tenant and per subject like any other prompt. The user
message lists the entities, numbered from 1, each with its lettered options, and ends by restating the answer format,
so an edited prompt that still describes an older format is answered in the current one. The answer is a JSON array
with one object per entity:

```json
[{"mention": 1, "choice": "B", "confidence": 0.9, "reason": "Same person, written with initials."},
 {"mention": 2, "choice": "none", "confidence": 0.8, "reason": "A different company."},
 {"mention": 3, "choice": "unsure", "confidence": 0.4, "reason": "Not enough context."}]
```

It is read leniently, one object at a time: code fences and `<think>` blocks are ignored, numbers may be quoted,
`"Option B"` and an option's position (`2`) are read as its label, percentages are accepted, and a missing confidence
counts as 0.5. An entity whose object is missing, unreadable, given twice, or names a label it was not offered is
*unsure*; the other entities of the batch keep their answers. A failed call makes every entity of its batch unsure.

On upgrade, a stored `entity.resolve` prompt that is still the earlier pairwise default (one yes/no pair per call) is
replaced with the batch prompt; a prompt someone edited is left as it is.

## Concurrency and replicas

Two jobs that mention the same new entity at the same time could both find no node and both create one. Pneuma prevents
this by serializing find-or-create per tenant, subject, node type, and normalized name, and by re-checking the canonical
name and aliases inside that lock. The lock lives in the server process: it holds for every job one server runs. Two
**replicas** ingesting the same subject at the same moment can still create a duplicate; it can be merged from the
review queue or by hand afterwards. Running ingestion on one replica, or a database lease per key, removes the gap.

## Retention

A retried job replaces the outcomes of its earlier attempt that no person has decided. Deleting a job deletes its
outcomes, except Distinct decisions a person made (those are about the names, not the job). Deleting a subject or
tenant deletes them all.

## Limits and what is not done

- Only names are compared, not embeddings of the name and context; the model call covers the doubtful band instead.
- There is no split operation; revert a merge, or create the node again and move relationships by hand.
- Suppressions keep their original canonical names; a merge does not re-point them.
- Resolution compares within one node type. "Apple" the Organization and "Apple" the Product stay separate.
