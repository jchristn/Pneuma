# Graph explorer components

The graph explorer and editor (E16) and source verification (E13). This folder exists in two places and the
two copies must stay identical:

- `subject-dashboard/src/components/graph/`
- `admin-dashboard/src/components/graph/`

Make a change in one, then copy the folder to the other (each dashboard's Docker build context is its own folder,
so the components cannot be shared as a package without a build change; see D10 in
`archive/GRAPH_CURATION_PROVENANCE_KUBERNETES.md`).

Nothing in this folder imports dashboard-specific code. The hosting view supplies the dashboard's API client,
modal, table, JSON viewer, status pill, and button classes through `GraphKitContext` (see the comment in
`GraphKitContext.js`), and each dashboard's `utils/api.js` carries the same graph methods. Strings come from the
`graph` namespace of each dashboard's i18n resources (`src/i18n/graph.js`, plus `graph.es.js` in the subject
dashboard).

## Layout

- `GraphWorkspace` renders one compact toolbar: the host's `toolbarStart` (the subject picker), the view tabs as a
  segmented control, and a slot the explorer portals its controls into (search, Filters, Path, As of, New node).
  The active tab fills the rest of the height. The host view's root carries `gx-view`; each dashboard's
  `index.css` makes the content area a full-height column when it contains one (as it does for chat).
- `GraphExplorer` owns the canvas state. The canvas (`GraphCanvas`, hand-rolled SVG + `forceSimulation.js`) takes
  the whole stage; notices float over its top-left, the zoom / fit / help / clear controls sit top-right, the
  node and edge counts bottom-left, and a selection bar appears when two nodes are Shift-selected.
- Clicking a node or an edge opens `GraphDetailsModal` (after a short delay, so a double-click is not also a
  click). Opening a relationship or a neighbor from inside it pushes onto a small stack with a Back button. The
  edit forms and the delete dialog replace the details modal while open and return to it when cancelled, so
  modals never stack (Escape closes one thing at a time).

## Expand and collapse

`graphExpansion.js` (pure, unit-tested) records why each node is on the canvas: seeds (added directly) and, for
each expanded node, every neighbor its expansion returned. Collapsing an expansion removes the nodes it returned
that nothing else keeps: not seeds, not themselves expanded, not on the current path or a path end, and not
returned by another still-expanded node. Double-click a node, click its +/− badge, or use Expand / Collapse in
its details. Expanded nodes have a dashed ring and a − badge.

## Editing rules

System nodes (Source, Cell, Chunk, CommunitySummary) and structural edges are read-only: their details omit
Edit, Delete, and Add relationship. There is no other client-side permission gate; the server enforces RBAC on
the graph write endpoints and a refused write is shown as the form's error.

## Entity resolution

- The **Resolution** tab (`GraphResolutions`) lists the subject's entity-resolution records, the review queue
  by default (filter by decision). A pair waiting for review is merged (**Merge**) or marked **Not the same**,
  each behind a `GraphConfirm` with an optional reason; a merge marks the explorer's canvas stale.
- **Merge into…** in a non-system node's More menu opens `GraphMergeModal`: pick the target with
  `GraphNodePicker`, confirm, and the source leaves the canvas while the target is added or refreshed.
- Alias tags (`aliases`, `alias.*`) are reserved. The node details show the display names from `aliases` as an
  Aliases fact and leave the `alias.*` keys out of the managed-tags list (`nodeAliases`, `isAliasKey` in
  `graphUtils.js`). The history describes a Merge edit by name (`mergeSummary`).

