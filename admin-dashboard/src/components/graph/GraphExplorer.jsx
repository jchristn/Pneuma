import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import GraphCanvas from './GraphCanvas';
import GraphSearchBox from './GraphSearchBox';
import GraphFilterMenu from './GraphFilterMenu';
import GraphPathMenu from './GraphPathMenu';
import GraphPopover from './GraphPopover';
import GraphIcon from './GraphIcon';
import GraphDetailsModal from './GraphDetailsModal';
import GraphNodeForm from './GraphNodeForm';
import GraphEdgeForm from './GraphEdgeForm';
import GraphDeleteModal from './GraphDeleteModal';
import GraphMergeModal from './GraphMergeModal';
import { errorText, isSystemNode, isValidPartialDate } from './graphUtils';
import {
  addSeeds,
  collapseCount,
  emptyExpansion,
  forgetNodes,
  isExpanded,
  planCollapse,
  rebuildPlan,
  recordExpansion
} from './graphExpansion';

// The canvas holds at most this many nodes; past it, expansions add nothing more and say so.
const MAX_CANVAS_NODES = 600;
const EMPTY_PATH = { from: null, to: null, nodeIds: new Set(), edgeIds: new Set(), found: false, message: '' };
// Delay before a typed "As of" date is applied, so the canvas reloads once the user stops typing.
const AS_OF_DELAY_MS = 350;
// Informational notices (not errors, not the stale-canvas warning) dismiss themselves after this long.
const NOTICE_MS = 6000;
const SUBGRAPH = { depth: 1, maxNodes: 100, maxEdges: 300 };
const HELP_KEYS = ['helpClick', 'helpDoubleClick', 'helpShiftClick', 'helpDrag', 'helpRemove', 'helpZoom', 'helpKeys'];

/**
 * The interactive explorer and editor for one subject's knowledge graph. The canvas takes the whole stage; the
 * search, filters, shortest path, "As of" date, and New node controls are portaled into the workspace toolbar
 * (`toolbarSlot`, while `active`; null while the slot is not mounted yet; leave it out to render the controls
 * above the canvas). Clicking a node or a relationship opens its details in a modal, where it is
 * edited, expanded or collapsed, and deleted. Expansions are tracked (graphExpansion.js) so collapsing one takes
 * off the canvas exactly the nodes nothing else keeps there.
 *
 * `staleSignal` changes when something outside the canvas (a revert in the history tab) changed the graph;
 * `onShowHistory(entityId)` opens the history filtered to an entity. The "As of" field limits the subgraph and
 * path calls to relationships valid at that partial date (YYYY, YYYY-MM, or YYYY-MM-DD); changing it reloads
 * the canvas.
 */
function GraphExplorer({ subjectId, active = true, toolbarSlot, staleSignal, onShowHistory, onGraphChanged }) {
  const { t } = useTranslation();
  const { apiClient, btn } = useGraphKit();
  const [graph, setGraph] = useState({ nodes: {}, edges: {} });
  const [anchors, setAnchors] = useState({});
  const [selection, setSelection] = useState({ nodeIds: [], edgeId: null });
  const [hiddenTypes, setHiddenTypes] = useState(() => new Set());
  const [hiddenEdgeTypes, setHiddenEdgeTypes] = useState(() => new Set());
  const [includeSystem, setIncludeSystem] = useState(false);
  const [types, setTypes] = useState({ nodeTypes: [], truncated: false });
  const [path, setPath] = useState(EMPTY_PATH);
  const [pathDepth, setPathDepth] = useState(4);
  const [pathOpen, setPathOpen] = useState(false);
  const [findingPath, setFindingPath] = useState(false);
  const [expanding, setExpanding] = useState(null);
  const [expansion, setExpansionState] = useState(emptyExpansion);
  const [focus, setFocus] = useState(null);
  const [fitSignal, setFitSignal] = useState(0);
  const [details, setDetails] = useState([]); // the details modal's navigation stack: [{ kind, id }]
  const [modal, setModal] = useState(null); // a form or delete dialog, shown in place of the details
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');
  const [stale, setStale] = useState(false);
  const [asOfInput, setAsOfInput] = useState('');
  const [asOf, setAsOf] = useState(''); // the applied (valid) date; '' = no time filter
  const expansionRef = useRef(expansion);
  const graphRef = useRef(graph);
  useEffect(() => { graphRef.current = graph; }, [graph]);
  const pathRef = useRef(path);
  useEffect(() => { pathRef.current = path; }, [path]);
  const appliedAsOfRef = useRef('');
  const stageRef = useRef(null);
  const dialogOpenRef = useRef(false);

  // The expansion record is read by async handlers, so the ref is updated with the state, not after render.
  const setExpansion = useCallback((next) => {
    expansionRef.current = next;
    setExpansionState(next);
  }, []);

  const asOfText = asOfInput.trim();
  const asOfBad = asOfText !== '' && !isValidPartialDate(asOfText);
  const asOfParam = asOf || null;

  useEffect(() => {
    if (asOfBad) return undefined;
    const timer = setTimeout(() => setAsOf(asOfText), AS_OF_DELAY_MS);
    return () => clearTimeout(timer);
  }, [asOfText, asOfBad]);

  useEffect(() => {
    if (!notice) return undefined;
    const timer = setTimeout(() => setNotice(''), NOTICE_MS);
    return () => clearTimeout(timer);
  }, [notice]);

  const clearAsOf = () => {
    setAsOfInput('');
    setAsOf('');
  };

  const loadTypes = useCallback(async () => {
    if (!subjectId) return;
    try {
      const resp = await apiClient.getGraphTypes(subjectId);
      const list = Array.isArray(resp?.nodeTypes) ? resp.nodeTypes : [];
      list.sort((a, b) => (b.count || 0) - (a.count || 0) || String(a.type).localeCompare(String(b.type)));
      setTypes({ nodeTypes: list, truncated: !!resp?.truncated });
    } catch (err) {
      setTypes({ nodeTypes: [], truncated: false });
      setError(errorText(err, t('graph.loadFailed')));
    }
  }, [apiClient, subjectId, t]);

  // A new subject starts from an empty canvas.
  useEffect(() => {
    setGraph({ nodes: {}, edges: {} });
    setAnchors({});
    setSelection({ nodeIds: [], edgeId: null });
    setPath(EMPTY_PATH);
    setHiddenTypes(new Set());
    setHiddenEdgeTypes(new Set());
    setDetails([]);
    setNotice('');
    setError('');
    setStale(false);
    setExpansion(emptyExpansion());
    loadTypes();
  }, [subjectId, loadTypes, setExpansion]);

  useEffect(() => {
    if (staleSignal) setStale(true);
  }, [staleSignal]);

  // Merge nodes and edges into the canvas. Edges are kept only when both ends are loaded; nodes beyond the cap
  // are dropped with a notice. `anchorId` places new nodes near the node they came from.
  const merge = useCallback((nodes, edges, anchorId = null, onlyEdges = false) => {
    if (!onlyEdges) {
      const current = graphRef.current.nodes;
      const fresh = (nodes || []).filter((n) => n?.id && !current[n.id]).length;
      if (Object.keys(current).length + fresh > MAX_CANVAS_NODES) setNotice(t('graph.canvasCapped', { max: MAX_CANVAS_NODES }));
    }
    setGraph((prev) => {
      const nextNodes = { ...prev.nodes };
      let count = Object.keys(nextNodes).length;
      if (!onlyEdges) {
        for (const n of nodes || []) {
          if (!n?.id) continue;
          if (nextNodes[n.id]) { nextNodes[n.id] = n; continue; }
          if (count >= MAX_CANVAS_NODES) continue;
          nextNodes[n.id] = n;
          count += 1;
        }
      }
      const nextEdges = { ...prev.edges };
      for (const e of edges || []) {
        if (!e?.id) continue;
        if (nextNodes[e.fromNodeId] && nextNodes[e.toNodeId]) nextEdges[e.id] = e;
      }
      return { nodes: nextNodes, edges: nextEdges };
    });
    if (anchorId && !onlyEdges) {
      setAnchors((prev) => {
        const next = { ...prev };
        for (const n of nodes || []) if (n?.id && !next[n.id] && n.id !== anchorId) next[n.id] = anchorId;
        return next;
      });
    }
  }, [t]);

  // Take nodes off the canvas with their edges, and out of the selection and the expansion record.
  const removeNodes = useCallback((ids) => {
    const gone = new Set(ids);
    if (gone.size === 0) return;
    setGraph((prev) => {
      const nodes = {};
      for (const [id, n] of Object.entries(prev.nodes)) if (!gone.has(id)) nodes[id] = n;
      const edges = {};
      for (const [eid, e] of Object.entries(prev.edges)) if (!gone.has(e.fromNodeId) && !gone.has(e.toNodeId)) edges[eid] = e;
      return { nodes, edges };
    });
    setAnchors((prev) => {
      const next = {};
      for (const [id, a] of Object.entries(prev)) if (!gone.has(id) && !gone.has(a)) next[id] = a;
      return next;
    });
    setSelection((s) => ({ nodeIds: s.nodeIds.filter((x) => !gone.has(x)), edgeId: s.edgeId }));
    setExpansion(forgetNodes(expansionRef.current, [...gone]));
  }, [setExpansion]);

  // Take relationships off the canvas (their end nodes stay). Expanding a node brings them back.
  const removeEdges = useCallback((ids) => {
    const gone = new Set(ids);
    if (gone.size === 0) return;
    setGraph((prev) => {
      const edges = {};
      for (const [eid, e] of Object.entries(prev.edges)) if (!gone.has(eid)) edges[eid] = e;
      return { ...prev, edges };
    });
    setSelection((s) => ({ nodeIds: s.nodeIds, edgeId: gone.has(s.edgeId) ? null : s.edgeId }));
  }, []);

  // Remove the selection from the view only; nothing is deleted.
  const removeSelection = useCallback(() => {
    const { nodeIds, edgeId } = selection;
    if (nodeIds.length) {
      removeNodes(nodeIds);
      setNotice(t('graph.removedFromView', { count: nodeIds.length }));
    } else if (edgeId) {
      removeEdges([edgeId]);
      setNotice(t('graph.removedEdgeFromView'));
    }
  }, [removeEdges, removeNodes, selection, t]);

  // Connect a newly added node to what is already on the canvas (its depth-1 edges among loaded nodes).
  const connect = useCallback(async (ids) => {
    for (const id of ids) {
      try {
        const sub = await apiClient.getGraphSubgraph(id, { ...SUBGRAPH, asOf: asOfParam });
        merge([], sub?.edges || [], null, true);
      } catch {
        /* best effort */
      }
    }
  }, [apiClient, merge, asOfParam]);

  const addNodes = useCallback((nodes, { fit = true } = {}) => {
    const fresh = nodes.filter((n) => n?.id && !graphRef.current.nodes[n.id]);
    setExpansion(addSeeds(expansionRef.current, nodes.map((n) => n.id)));
    merge(nodes, []);
    if (fit) setFitSignal((s) => s + 1);
    connect(fresh.map((n) => n.id));
  }, [merge, connect, setExpansion]);

  const addNode = useCallback((node) => {
    setExpansion(addSeeds(expansionRef.current, [node.id]));
    merge([node], []);
    setSelection({ nodeIds: [node.id], edgeId: null });
    setFocus({ id: node.id, n: Date.now() });
    connect([node.id]);
  }, [merge, connect, setExpansion]);

  const expand = useCallback(async (id) => {
    setExpanding(id);
    setError('');
    try {
      const sub = await apiClient.getGraphSubgraph(id, { ...SUBGRAPH, asOf: asOfParam });
      const nodes = sub?.nodes || [];
      setExpansion(recordExpansion(expansionRef.current, id, nodes.map((n) => n.id)));
      merge(nodes, sub?.edges || [], id);
      const hiddenSystem = !includeSystem && nodes.some((n) => isSystemNode(n));
      if (hiddenSystem) setNotice(t('graph.systemHiddenNotice'));
    } catch (err) {
      setError(errorText(err, t('graph.loadFailed')));
    } finally {
      setExpanding(null);
    }
  }, [apiClient, merge, includeSystem, asOfParam, setExpansion, t]);

  // Path nodes and ends stay on the canvas when an expansion that also brought them in is collapsed.
  const pathAnchors = useCallback(() => {
    const p = pathRef.current;
    const anchored = new Set(p.nodeIds);
    if (p.from) anchored.add(p.from.id);
    if (p.to) anchored.add(p.to.id);
    return anchored;
  }, []);

  const collapse = useCallback((id) => {
    const plan = planCollapse(expansionRef.current, id, pathAnchors());
    setExpansion(plan.state);
    removeNodes(plan.removeIds);
    const name = graphRef.current.nodes[id]?.name || id;
    setNotice(plan.removeIds.length
      ? t('graph.collapsedNotice', { name, count: plan.removeIds.length })
      : t('graph.collapsedNothing', { name }));
  }, [pathAnchors, removeNodes, setExpansion, t]);

  const toggleExpand = useCallback((id) => {
    if (isExpanded(expansionRef.current, id)) collapse(id);
    else expand(id);
  }, [collapse, expand]);

  const runPath = useCallback(async (from, to, depth) => {
    setFindingPath(true);
    try {
      const resp = await apiClient.getGraphPath(from.id, to.id, depth, asOfParam);
      if (resp?.found) {
        const nodes = resp.nodes || [];
        const edges = resp.edges || [];
        merge(nodes, edges, from.id);
        setPath((p) => ({
          ...p,
          nodeIds: new Set(nodes.map((n) => n.id)),
          edgeIds: new Set(edges.map((e) => e.id)),
          found: true,
          message: t('graph.pathFound', { hops: edges.length, visited: resp.visited ?? 0 })
        }));
        setSelection({ nodeIds: [], edgeId: null });
        setFitSignal((s) => s + 1);
      } else {
        setPath((p) => ({ ...p, nodeIds: new Set(), edgeIds: new Set(), found: false, message: t('graph.pathNotFound', { depth, visited: resp?.visited ?? 0 }) }));
      }
    } catch (err) {
      setPath((p) => ({ ...p, found: false, message: errorText(err, t('graph.loadFailed')) }));
    } finally {
      setFindingPath(false);
    }
  }, [apiClient, merge, asOfParam, t]);

  // Rebuild the canvas from the nodes the user added or expanded (after a revert changed the graph elsewhere, or
  // the "As of" date changed). The path ends are kept, and a path that was searched for is searched for again.
  const reload = useCallback(async () => {
    const plan = rebuildPlan(expansionRef.current);
    const prevPath = pathRef.current;
    const searched = !!(prevPath.from && prevPath.to && (prevPath.found || prevPath.message));
    setGraph({ nodes: {}, edges: {} });
    setSelection({ nodeIds: [], edgeId: null });
    setPath({ ...EMPTY_PATH, from: prevPath.from, to: prevPath.to });
    setStale(false);
    setNotice('');
    setExpansion(emptyExpansion());
    loadTypes();
    let badRequest = null;
    for (const { id, seed, expand: wasExpanded } of plan) {
      try {
        const sub = await apiClient.getGraphSubgraph(id, { ...SUBGRAPH, asOf: asOfParam });
        const nodes = sub?.nodes || [];
        if (!nodes.some((n) => n.id === id)) continue;
        let next = expansionRef.current;
        if (seed) next = addSeeds(next, [id]);
        if (wasExpanded) {
          next = recordExpansion(next, id, nodes.map((n) => n.id));
          merge(nodes, sub?.edges || [], id);
        } else {
          merge(nodes.filter((n) => n.id === id), sub?.edges || []);
        }
        setExpansion(next);
      } catch (err) {
        // The node may have been deleted; a 400 (an "As of" date the server refuses) is worth showing.
        if (err?.status === 400 && !badRequest) badRequest = err;
      }
    }
    if (badRequest) setError(errorText(badRequest, t('graph.loadFailed')));
    if (searched) runPath(prevPath.from, prevPath.to, pathDepth);
  }, [apiClient, merge, loadTypes, asOfParam, runPath, pathDepth, setExpansion, t]);

  // A newly applied "As of" date reloads what is on the canvas under the new date.
  useEffect(() => {
    if (appliedAsOfRef.current === asOf) return;
    appliedAsOfRef.current = asOf;
    reload();
  }, [asOf, reload]);

  const clearCanvas = () => {
    setGraph({ nodes: {}, edges: {} });
    setAnchors({});
    setSelection({ nodeIds: [], edgeId: null });
    setPath(EMPTY_PATH);
    setDetails([]);
    setNotice('');
    setExpansion(emptyExpansion());
  };

  // ---------------------------------------------------------------- derived
  const allNodes = useMemo(() => Object.values(graph.nodes), [graph.nodes]);
  const allEdges = useMemo(() => Object.values(graph.edges), [graph.edges]);
  const loadedIds = useMemo(() => new Set(Object.keys(graph.nodes)), [graph.nodes]);

  const visibleNodes = useMemo(() => allNodes.filter((n) =>
    !hiddenTypes.has(n.nodeType) && (includeSystem || !isSystemNode(n) || path.nodeIds.has(n.id))), [allNodes, hiddenTypes, includeSystem, path.nodeIds]);
  const visibleIds = useMemo(() => new Set(visibleNodes.map((n) => n.id)), [visibleNodes]);
  const visibleEdges = useMemo(() => allEdges.filter((e) =>
    visibleIds.has(e.fromNodeId) && visibleIds.has(e.toNodeId) && !hiddenEdgeTypes.has(e.edgeType)), [allEdges, visibleIds, hiddenEdgeTypes]);
  const expandedIds = useMemo(() => new Set(expansion.expanded.keys()), [expansion]);

  const edgeTypes = useMemo(() => {
    const counts = new Map();
    for (const e of allEdges) counts.set(e.edgeType, (counts.get(e.edgeType) || 0) + 1);
    return [...counts.entries()].map(([type, count]) => ({ type, count })).sort((a, b) => b.count - a.count || a.type.localeCompare(b.type));
  }, [allEdges]);

  // Node types for filters: the subject's types, plus any loaded type the bounded type list did not include.
  const nodeTypes = useMemo(() => {
    const list = [...types.nodeTypes];
    const known = new Set(list.map((x) => x.type));
    for (const n of allNodes) {
      if (!known.has(n.nodeType)) { known.add(n.nodeType); list.push({ type: n.nodeType, count: 0 }); }
    }
    return includeSystem ? list : list.filter((x) => !isSystemNode({ nodeType: x.type }));
  }, [types.nodeTypes, allNodes, includeSystem]);

  const selectedNodes = selection.nodeIds.map((id) => graph.nodes[id]).filter(Boolean);
  const nodeOf = useCallback((id) => graph.nodes[id] || null, [graph.nodes]);
  const nodeName = useCallback((id) => graph.nodes[id]?.name || graph.nodes[id]?.canonicalName || id, [graph.nodes]);
  const edgeOf = useCallback((id) => graph.edges[id] || null, [graph.edges]);
  const edgesOf = useCallback((id) => allEdges.filter((e) => e.fromNodeId === id || e.toNodeId === id), [allEdges]);

  // The details stack, less entries whose node or edge has left the canvas (deleted, hidden, collapsed).
  const liveDetails = details.filter((d) => (d.kind === 'node' ? !!graph.nodes[d.id] : !!graph.edges[d.id]));
  const current = liveDetails.length ? liveDetails[liveDetails.length - 1] : null;

  // When the last dialog (details, a form, a delete) closes, focus returns to the canvas.
  const dialogOpen = !!modal || !!current;
  useEffect(() => {
    if (dialogOpenRef.current && !dialogOpen) stageRef.current?.querySelector('.gx-canvas')?.focus({ preventScroll: true });
    dialogOpenRef.current = dialogOpen;
  }, [dialogOpen]);

  // ---------------------------------------------------------------- selection and details
  const selectNode = useCallback((id, additive = false) => {
    setSelection((s) => {
      if (additive && s.nodeIds.length > 0) {
        if (s.nodeIds.includes(id)) return { nodeIds: s.nodeIds.filter((x) => x !== id), edgeId: null };
        return { nodeIds: [s.nodeIds[s.nodeIds.length - 1], id], edgeId: null };
      }
      return { nodeIds: [id], edgeId: null };
    });
  }, []);
  const selectEdge = useCallback((id) => setSelection({ nodeIds: [], edgeId: id }), []);
  const clearSelection = useCallback(() => setSelection({ nodeIds: [], edgeId: null }), []);
  const focusNode = useCallback((id) => {
    setSelection({ nodeIds: [id], edgeId: null });
    setFocus({ id, n: Date.now() });
  }, []);

  const openDetails = useCallback((entry) => setDetails([entry]), []);
  const openNode = useCallback((id) => openDetails({ kind: 'node', id }), [openDetails]);
  const openEdge = useCallback((id) => openDetails({ kind: 'edge', id }), [openDetails]);

  // Opening a neighbor or a relationship from inside the details pushes it, and selects it on the canvas.
  const navigateDetails = (entry) => {
    setDetails([...liveDetails, entry]);
    if (entry.kind === 'node') focusNode(entry.id);
    else selectEdge(entry.id);
  };
  const backDetails = () => setDetails(liveDetails.slice(0, -1));
  const closeDetails = () => setDetails([]);

  const centerOnCanvas = (entry) => {
    closeDetails();
    if (entry.kind === 'node') { focusNode(entry.id); return; }
    const e = graph.edges[entry.id];
    selectEdge(entry.id);
    if (e) setFocus({ id: e.fromNodeId, n: Date.now() });
  };

  // ---------------------------------------------------------------- path
  const setPathEnd = (which, node) => {
    if (!graph.nodes[node.id]) {
      setExpansion(addSeeds(expansionRef.current, [node.id]));
      merge([node], []);
    }
    setPath((p) => ({ ...p, [which]: node, nodeIds: new Set(), edgeIds: new Set(), message: '', found: false }));
    closeDetails();
    setPathOpen(true);
  };

  const findPath = () => {
    if (!path.from || !path.to) return;
    runPath(path.from, path.to, pathDepth);
  };

  // ---------------------------------------------------------------- edits
  const afterChange = () => { onGraphChanged?.(); };

  const onNodeSaved = (saved, created) => {
    if (!saved?.id) return;
    if (created) setExpansion(addSeeds(expansionRef.current, [saved.id]));
    setGraph((prev) => ({ ...prev, nodes: { ...prev.nodes, [saved.id]: saved } }));
    setSelection({ nodeIds: [saved.id], edgeId: null });
    if (created) {
      setFocus({ id: saved.id, n: Date.now() });
      setDetails([{ kind: 'node', id: saved.id }]);
      loadTypes();
    }
    afterChange();
  };

  // A new relationship may end at a node picked from the subject that is not on the canvas yet: add it first.
  const onEdgeSaved = (saved, ends) => {
    if (!saved?.id) return;
    const missing = [ends?.from, ends?.to].filter((n) => n?.id && !graphRef.current.nodes[n.id]);
    if (missing.length) addNodes(missing, { fit: false });
    setGraph((prev) => ({ ...prev, edges: { ...prev.edges, [saved.id]: saved } }));
    setSelection({ nodeIds: [], edgeId: saved.id });
    setDetails((d) => (d.length && d[d.length - 1].kind === 'edge' && d[d.length - 1].id === saved.id ? d : [...d, { kind: 'edge', id: saved.id }]));
    afterChange();
  };

  const deleteNode = async (node, opts) => {
    await apiClient.deleteGraphNode(node.id, opts);
    removeNodes([node.id]);
    setPath((p) => (p.from?.id === node.id || p.to?.id === node.id || p.nodeIds.has(node.id) ? EMPTY_PATH : p));
    setNotice(opts.suppress ? t('graph.deletedSuppressed', { name: node.name }) : t('graph.deleted', { name: node.name }));
    loadTypes();
    afterChange();
  };

  // Merge a node into another (M1). The source leaves the canvas; the target is added if missing and refreshed
  // with its relationships among the loaded nodes (and, when it is expanded, its new neighbors). A failure to
  // refresh is not a failed merge, so it is ignored: the target is shown as picked.
  const mergeNode = async (source, target, reason) => {
    await apiClient.mergeGraphNode(source.id, target.id, reason);
    const sourceName = source.name || source.canonicalName || source.id;
    const targetName = target.name || target.canonicalName || target.id;
    removeNodes([source.id]);
    setPath((p) => (p.from?.id === source.id || p.to?.id === source.id || p.nodeIds.has(source.id) ? EMPTY_PATH : p));
    if (!graphRef.current.nodes[target.id]) setExpansion(addSeeds(expansionRef.current, [target.id]));
    try {
      const sub = await apiClient.getGraphSubgraph(target.id, { ...SUBGRAPH, asOf: asOfParam });
      const nodes = (sub?.nodes || []).filter((n) => n?.id !== source.id);
      const fresh = nodes.find((n) => n.id === target.id) || target;
      if (isExpanded(expansionRef.current, target.id)) {
        setExpansion(recordExpansion(expansionRef.current, target.id, nodes.map((n) => n.id)));
        merge(nodes, sub?.edges || [], target.id);
      } else {
        merge([fresh], sub?.edges || []);
      }
    } catch {
      merge([target], []);
    }
    setSelection({ nodeIds: [target.id], edgeId: null });
    setFocus({ id: target.id, n: Date.now() });
    setNotice(t('graph.merged', { source: sourceName, target: targetName }));
    loadTypes();
    afterChange();
  };

  const deleteEdge = async (edge, opts) => {
    await apiClient.deleteGraphEdge(edge.id, opts);
    setGraph((prev) => {
      const edges = { ...prev.edges };
      delete edges[edge.id];
      return { ...prev, edges };
    });
    setSelection({ nodeIds: [], edgeId: null });
    setNotice(opts.suppress ? t('graph.edgeDeletedSuppressed') : t('graph.edgeDeleted'));
    afterChange();
  };

  const toggleSet = (setter) => (value) => setter((prev) => {
    const next = new Set(prev);
    if (next.has(value)) next.delete(value); else next.add(value);
    return next;
  });

  const small = `${btn.small} `;
  const typeNames = types.nodeTypes.map((x) => x.type);
  const pair = selectedNodes.length === 2 ? selectedNodes : null;
  const systemPair = pair ? pair.some((n) => isSystemNode(n)) : false;

  const tools = (
    <div className="gx-tools">
      <GraphSearchBox
        subjectId={subjectId}
        nodeTypes={nodeTypes}
        includeSystem={includeSystem}
        loadedIds={loadedIds}
        onAddNode={addNode}
        onAddNodes={(nodes) => addNodes(nodes)}
        onFocusNode={focusNode}
      />
      <GraphFilterMenu
        nodeTypes={nodeTypes}
        typesTruncated={types.truncated}
        hiddenTypes={hiddenTypes}
        onToggleType={toggleSet(setHiddenTypes)}
        onSetHiddenTypes={setHiddenTypes}
        edgeTypes={edgeTypes}
        hiddenEdgeTypes={hiddenEdgeTypes}
        onToggleEdgeType={toggleSet(setHiddenEdgeTypes)}
        onSetHiddenEdgeTypes={setHiddenEdgeTypes}
        includeSystem={includeSystem}
        onIncludeSystem={setIncludeSystem}
      />
      <GraphPathMenu
        path={path}
        open={pathOpen}
        onOpenChange={setPathOpen}
        onFocusNode={focusNode}
        onClearPathEnd={(which) => setPath((p) => ({ ...p, [which]: null, nodeIds: new Set(), edgeIds: new Set(), message: '' }))}
        onFindPath={findPath}
        onClearPath={() => setPath((p) => ({ ...p, nodeIds: new Set(), edgeIds: new Set(), message: '', found: false }))}
        pathDepth={pathDepth}
        onPathDepth={setPathDepth}
        findingPath={findingPath}
      />
      <div className={`gx-asof${asOf ? ' gx-asof-on' : ''}${asOfBad ? ' gx-asof-bad' : ''}`}>
        <label htmlFor="gx-asof-input" title={t('graph.asOfTip')}>{t('graph.asOf')}</label>
        <input
          id="gx-asof-input"
          className="gx-asof-input"
          value={asOfInput}
          onChange={(e) => setAsOfInput(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Escape') clearAsOf(); }}
          placeholder={t('graph.asOfPlaceholder')}
          title={t('graph.asOfTip')}
          aria-invalid={asOfBad}
          aria-describedby={asOfBad ? 'gx-asof-error' : undefined}
          inputMode="numeric"
          autoComplete="off"
        />
        {asOfInput !== '' && (
          <button type="button" className="gx-icon-btn" onClick={clearAsOf} title={t('graph.asOfClear')} aria-label={t('graph.asOfClear')}>
            <GraphIcon name="close" size={13} />
          </button>
        )}
        {asOfBad && <span id="gx-asof-error" className="gx-asof-error" role="alert">{t('graph.asOfError')}</span>}
      </div>
      <button type="button" className={`${small}${btn.primary} gx-new-node`} onClick={() => setModal({ type: 'newNode' })} title={t('graph.newNode')} aria-label={t('graph.newNode')}>
        <GraphIcon name="plus" size={15} />
        <span className="gx-tool-label">{t('graph.newNode')}</span>
      </button>
    </div>
  );

  const canvasControls = (
    <div className="gx-control-stack">
      <GraphPopover
        label={t('graph.help')}
        align="end"
        placement="left"
        panelClassName="gx-help-panel"
        renderTrigger={(props) => (
          <button {...props} title={t('graph.help')} aria-label={t('graph.help')}><GraphIcon name="help" /></button>
        )}
      >
        <h4 className="gx-popover-title">{t('graph.help')}</h4>
        <ul className="gx-help-list">
          {HELP_KEYS.map((k) => <li key={k}>{t(`graph.${k}`)}</li>)}
        </ul>
        <div className="gx-legend">
          <span><svg width="26" height="8" aria-hidden="true"><line x1="1" y1="4" x2="25" y2="4" className="gx-edge" /></svg>{t('graph.legendCurrent')}</span>
          <span><svg width="26" height="8" aria-hidden="true"><line x1="1" y1="4" x2="25" y2="4" className="gx-edge gx-edge-closed" /></svg>{t('graph.legendClosed')}</span>
          <span><svg width="18" height="18" aria-hidden="true"><circle cx="9" cy="9" r="4" fill="var(--gx-c0)" /><circle cx="9" cy="9" r="7.5" className="gx-node-ring" /></svg>{t('graph.legendExpanded')}</span>
        </div>
      </GraphPopover>
      <button type="button" onClick={clearCanvas} disabled={allNodes.length === 0} title={t('graph.clearCanvas')} aria-label={t('graph.clearCanvas')}>
        <GraphIcon name="trash" />
      </button>
    </div>
  );

  const portalTools = active && toolbarSlot ? createPortal(tools, toolbarSlot) : null;

  return (
    <div className="gx-explorer">
      {portalTools}
      {toolbarSlot === undefined && tools}
      <div ref={stageRef} className="gx-stage">
        <GraphCanvas
          nodes={visibleNodes}
          edges={visibleEdges}
          anchors={anchors}
          selectedNodeIds={selection.nodeIds}
          selectedEdgeId={selection.edgeId}
          pathNodeIds={path.nodeIds}
          pathEdgeIds={path.edgeIds}
          expandedIds={expandedIds}
          onSelectNode={selectNode}
          onSelectEdge={selectEdge}
          onOpenNode={openNode}
          onOpenEdge={openEdge}
          onToggleExpand={toggleExpand}
          onClearSelection={clearSelection}
          onRemoveSelection={removeSelection}
          focus={focus}
          fitSignal={fitSignal}
          emptyMessage={allNodes.length > 0 ? t('graph.canvasAllFiltered') : t('graph.canvasEmpty')}
          controls={canvasControls}
        />

        <div className="gx-overlay-top" aria-live="polite">
          {stale && (
            <div className="gx-notice gx-notice-warn" role="status">
              <span>{t('graph.staleNotice')}</span>
              <button type="button" className={small + btn.secondary} onClick={reload}>
                <GraphIcon name="reload" size={14} /> {t('graph.reloadCanvas')}
              </button>
            </div>
          )}
          {error && (
            <div className="gx-error" role="alert">
              <span>{error}</span>
              <button type="button" className="gx-icon-btn" onClick={() => setError('')} aria-label={t('graph.dismiss')}><GraphIcon name="close" size={14} /></button>
            </div>
          )}
          {notice && (
            <div className="gx-notice" role="status">
              <span>{notice}</span>
              <button type="button" className="gx-icon-btn" onClick={() => setNotice('')} aria-label={t('graph.dismiss')}><GraphIcon name="close" size={14} /></button>
            </div>
          )}
          {expanding && <div className="gx-notice gx-notice-quiet" role="status">{t('graph.expanding', { name: nodeName(expanding) })}</div>}
        </div>

        {pair && (
          <div className="gx-selection-bar" role="toolbar" aria-label={t('graph.twoSelected')}>
            <span className="gx-selection-names">
              <span className="gx-selection-name" title={pair[0].name}>{pair[0].name || pair[0].id}</span>
              <span aria-hidden="true">·</span>
              <span className="gx-selection-name" title={pair[1].name}>{pair[1].name || pair[1].id}</span>
            </span>
            {!systemPair && (
              <button type="button" className={small + btn.primary} onClick={() => setModal({ type: 'newEdge', from: pair[0], to: pair[1] })}>
                <GraphIcon name="link" size={14} /> {t('graph.addRelationship')}
              </button>
            )}
            <button type="button" className={small + btn.secondary} onClick={() => { setPathEnd('from', pair[0]); setPathEnd('to', pair[1]); }}>
              <GraphIcon name="path" size={14} /> {t('graph.findPathBetween')}
            </button>
            <button type="button" className={small + btn.secondary} onClick={removeSelection} title={t('graph.removeFromCanvasTip')}>
              <GraphIcon name="eyeOff" size={14} /> {t('graph.removeFromCanvas')}
            </button>
            <button type="button" className="gx-icon-btn" onClick={clearSelection} title={t('graph.clearSelection')} aria-label={t('graph.clearSelection')}>
              <GraphIcon name="close" size={14} />
            </button>
          </div>
        )}

        <div className="gx-stats" aria-live="polite">
          {t('graph.canvasStats', { nodes: visibleNodes.length, edges: visibleEdges.length })}
          {allNodes.length !== visibleNodes.length && <span className="gx-muted"> · {t('graph.canvasHiddenCount', { count: allNodes.length - visibleNodes.length })}</span>}
          {asOf && <span className="gx-stats-asof"> · {t('graph.asOfActive', { date: asOf })}</span>}
        </div>
      </div>

      {!modal && current && (
        <GraphDetailsModal
          entry={current}
          canGoBack={liveDetails.length > 1}
          node={current.kind === 'node' ? graph.nodes[current.id] : null}
          edge={current.kind === 'edge' ? graph.edges[current.id] : null}
          edgesOf={edgesOf}
          edgeOf={edgeOf}
          nodeOf={nodeOf}
          nodeName={nodeName}
          expanded={current.kind === 'node' && expandedIds.has(current.id)}
          collapseCount={current.kind === 'node' ? collapseCount(expansion, current.id, pathAnchors()) : 0}
          expanding={expanding === current.id}
          onOpen={navigateDetails}
          onBack={backDetails}
          onClose={closeDetails}
          onExpand={expand}
          onCollapse={collapse}
          onEditNode={(n) => setModal({ type: 'editNode', node: n })}
          onDeleteNode={(n) => setModal({ type: 'deleteNode', node: n })}
          onMergeNode={(n) => setModal({ type: 'mergeNode', node: n })}
          onNewEdge={(n) => setModal({ type: 'newEdge', from: n, to: null })}
          onEditEdge={(e) => setModal({ type: 'editEdge', edge: e })}
          onDeleteEdge={(e) => setModal({ type: 'deleteEdge', edge: e })}
          onPathFrom={(n) => setPathEnd('from', n)}
          onPathTo={(n) => setPathEnd('to', n)}
          onHistory={(id) => { closeDetails(); onShowHistory?.(id); }}
          onCenter={centerOnCanvas}
          onRemoveFromCanvas={(id) => { closeDetails(); removeNodes([id]); setNotice(t('graph.removedFromView', { count: 1 })); }}
          onRemoveEdgeFromCanvas={(id) => { closeDetails(); removeEdges([id]); setNotice(t('graph.removedEdgeFromView')); }}
        />
      )}

      {modal?.type === 'newNode' && (
        <GraphNodeForm subjectId={subjectId} node={null} nodeTypes={typeNames} onSaved={(n) => onNodeSaved(n, true)} onClose={() => setModal(null)} />
      )}
      {modal?.type === 'editNode' && (
        <GraphNodeForm subjectId={subjectId} node={modal.node} nodeTypes={typeNames} onSaved={(n) => onNodeSaved(n, false)} onClose={() => setModal(null)} />
      )}
      {modal?.type === 'deleteNode' && (
        <GraphDeleteModal kind="node" name={modal.node.name || modal.node.id} onDelete={(opts) => deleteNode(modal.node, opts)} onClose={() => setModal(null)} />
      )}
      {modal?.type === 'mergeNode' && (
        <GraphMergeModal
          subjectId={subjectId}
          node={modal.node}
          canvasNodes={visibleNodes}
          onMerge={(target, reason) => mergeNode(modal.node, target, reason)}
          onClose={() => setModal(null)}
        />
      )}
      {modal?.type === 'newEdge' && (
        <GraphEdgeForm
          subjectId={subjectId}
          edge={null}
          from={modal.from}
          to={modal.to}
          edgeTypes={edgeTypes.map((x) => x.type)}
          canvasNodes={visibleNodes}
          nodeName={nodeName}
          onSaved={onEdgeSaved}
          onClose={() => setModal(null)}
        />
      )}
      {modal?.type === 'editEdge' && (
        <GraphEdgeForm subjectId={subjectId} edge={modal.edge} edgeTypes={edgeTypes.map((x) => x.type)} nodeName={nodeName} onSaved={onEdgeSaved} onClose={() => setModal(null)} />
      )}
      {modal?.type === 'deleteEdge' && (
        <GraphDeleteModal
          kind="edge"
          name={`${nodeName(modal.edge.fromNodeId)} —${modal.edge.edgeType}→ ${nodeName(modal.edge.toNodeId)}`}
          onDelete={(opts) => deleteEdge(modal.edge, opts)}
          onClose={() => setModal(null)}
        />
      )}
    </div>
  );
}

export default GraphExplorer;
