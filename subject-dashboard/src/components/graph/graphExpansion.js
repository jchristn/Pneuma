// Bookkeeping for why each node is on the canvas, so an expansion can be undone. Pure functions over an
// immutable state; the explorer keeps the state and applies the node removals a collapse returns.
//
//   seeds     ids the user put on the canvas directly (search results, a new node, a path end, a picked
//             relationship end)
//   expanded  expander id -> Set of the neighbor ids that expansion returned (all of them, not only the ones it
//             newly added, so a node another expansion also brought in stays when one of the two collapses)

export function emptyExpansion() {
  return { seeds: new Set(), expanded: new Map() };
}

export function isExpanded(state, id) {
  return !!state && state.expanded.has(id);
}

export function isSeed(state, id) {
  return !!state && state.seeds.has(id);
}

export function addSeeds(state, ids) {
  const seeds = new Set(state.seeds);
  let changed = false;
  for (const id of ids || []) {
    if (id && !seeds.has(id)) {
      seeds.add(id);
      changed = true;
    }
  }
  return changed ? { ...state, seeds } : state;
}

// Record that `id` was expanded and returned `neighborIds` (the expander itself is ignored). Expanding again
// replaces the earlier record.
export function recordExpansion(state, id, neighborIds) {
  const expanded = new Map(state.expanded);
  expanded.set(id, new Set((neighborIds || []).filter((n) => n && n !== id)));
  return { ...state, expanded };
}

// True when something other than the expansion of `exceptId` keeps `id` on the canvas: it is a seed, it is
// itself expanded, it is in `anchored` (path nodes, path ends), or another expansion returned it.
export function isKept(state, id, anchored = null, exceptId = null) {
  if (state.seeds.has(id) || state.expanded.has(id)) return true;
  if (anchored && anchored.has(id)) return true;
  for (const [expander, members] of state.expanded) {
    if (expander !== exceptId && members.has(id)) return true;
  }
  return false;
}

// Collapse the expansion of `id`: returns the next state and the ids to take off the canvas (the nodes that
// expansion returned and nothing else keeps). Collapsing a node that is not expanded changes nothing.
export function planCollapse(state, id, anchored = null) {
  const members = state.expanded.get(id);
  if (!members) return { state, removeIds: [] };
  const expanded = new Map(state.expanded);
  expanded.delete(id);
  const next = { ...state, expanded };
  const removeIds = [];
  for (const m of members) {
    if (m === id) continue;
    if (!isKept(next, m, anchored)) removeIds.push(m);
  }
  return { state: next, removeIds };
}

// How many nodes collapsing `id` would take off the canvas.
export function collapseCount(state, id, anchored = null) {
  return planCollapse(state, id, anchored).removeIds.length;
}

// Forget nodes that left the canvas (hidden, deleted, or removed by a collapse): they stop being seeds, their
// own expansion records go, and they leave every other expansion's member set.
export function forgetNodes(state, ids) {
  const gone = new Set(ids || []);
  if (gone.size === 0) return state;
  const seeds = new Set([...state.seeds].filter((id) => !gone.has(id)));
  const expanded = new Map();
  for (const [expander, members] of state.expanded) {
    if (gone.has(expander)) continue;
    expanded.set(expander, new Set([...members].filter((id) => !gone.has(id))));
  }
  return { seeds, expanded };
}

// What to fetch to rebuild the canvas: every seed and every expander once, flagged with which it was, so the
// seeds are put back and the expanders' neighbors loaded again.
export function rebuildPlan(state) {
  const plan = [];
  for (const id of state.seeds) plan.push({ id, seed: true, expand: state.expanded.has(id) });
  for (const id of state.expanded.keys()) {
    if (!state.seeds.has(id)) plan.push({ id, seed: false, expand: true });
  }
  return plan;
}
