import { useEffect, useLayoutEffect, useMemo, useRef, useState, useCallback, useId } from 'react';
import { useTranslation } from 'react-i18next';
import { ForceSimulation } from './forceSimulation';
import GraphIcon from './GraphIcon';
import { edgeLabel, isClosed, isSystemNode, typeColor } from './graphUtils';

const MIN_ZOOM = 0.08;
const MAX_ZOOM = 4;
const LABEL_ZOOM = 1.25;
const ALL_LABELS_UNDER = 120;
const CLICK_SLOP = 4;
// A click opens the details only after this long without a second click, so a double-click (expand or collapse)
// does not first open them.
const DOUBLE_CLICK_MS = 280;

function nodeRadius(node, degree) {
  if (isSystemNode(node)) return 5;
  return 7 + Math.min(7, Math.sqrt(degree || 0) * 1.6);
}

function truncate(s, n = 28) {
  const v = String(s || '');
  return v.length > n ? `${v.slice(0, n - 1)}…` : v;
}

/**
 * Hand-rolled SVG force-directed graph. React renders the element set; positions are written straight to the DOM
 * from a requestAnimationFrame loop so a few hundred nodes animate without re-rendering React each frame.
 * Wheel zooms around the cursor, dragging the background pans, dragging a node moves only that node and pins it
 * where it is dropped (the rest of the layout stays put); "Re-run layout" releases the pins. Click selects a node
 * or an edge and opens its details (`onOpenNode` / `onOpenEdge`); Shift/Ctrl/Cmd-click adds a second node
 * without opening anything; double-click, or the +/− badge on a selected, hovered, or expanded node, expands or
 * collapses it (`onToggleExpand`). Expanded nodes carry a ring and a − badge. Keyboard: + and - zoom, 0 fits,
 * Enter opens the selection, Delete or Backspace removes it from the view (`onRemoveSelection`), Escape clears it. `controls` adds buttons under the zoom controls.
 */
function GraphCanvas({
  nodes,
  edges,
  anchors,
  selectedNodeIds,
  selectedEdgeId,
  pathNodeIds,
  pathEdgeIds,
  expandedIds,
  onSelectNode,
  onSelectEdge,
  onOpenNode,
  onOpenEdge,
  onToggleExpand,
  onClearSelection,
  onRemoveSelection,
  focus,
  fitSignal,
  emptyMessage,
  controls = null
}) {
  const { t } = useTranslation();
  const rawId = useId();
  const uid = rawId.replace(/[^a-zA-Z0-9_-]/g, '');
  const svgRef = useRef(null);
  const viewportRef = useRef(null);
  const simRef = useRef(null);
  if (simRef.current === null) simRef.current = new ForceSimulation();
  const viewRef = useRef({ x: 0, y: 0, k: 1 });
  const frameRef = useRef(0);
  const gestureRef = useRef(null);
  const lastClickRef = useRef(null);
  const openTimerRef = useRef(0);
  const elsRef = useRef({ nodes: new Map(), edges: new Map(), labels: new Map() });
  const geomRef = useRef({ radius: new Map(), edges: new Map() });
  const [zoomedIn, setZoomedIn] = useState(false);
  const [hover, setHover] = useState(null); // { kind: 'node' | 'edge', id }

  const degree = useMemo(() => {
    const d = new Map();
    for (const e of edges) {
      d.set(e.fromNodeId, (d.get(e.fromNodeId) || 0) + 1);
      d.set(e.toNodeId, (d.get(e.toNodeId) || 0) + 1);
    }
    return d;
  }, [edges]);

  const selectedSet = useMemo(() => new Set(selectedNodeIds || []), [selectedNodeIds]);

  // Nodes adjacent to the selection or the hovered node: their labels and joining edge types are shown.
  const focusSet = useMemo(() => {
    const f = new Set(selectedSet);
    if (hover?.kind === 'node') f.add(hover.id);
    return f;
  }, [selectedSet, hover]);

  const neighborSet = useMemo(() => {
    const n = new Set();
    for (const e of edges) {
      if (focusSet.has(e.fromNodeId)) n.add(e.toNodeId);
      if (focusSet.has(e.toNodeId)) n.add(e.fromNodeId);
    }
    return n;
  }, [edges, focusSet]);

  const labeledEdges = useMemo(() => edges.filter((e) =>
    e.id === selectedEdgeId
    || (hover?.kind === 'edge' && hover.id === e.id)
    || focusSet.has(e.fromNodeId) || focusSet.has(e.toNodeId)
    || (pathEdgeIds && pathEdgeIds.has(e.id))), [edges, selectedEdgeId, hover, focusSet, pathEdgeIds]);

  const applyView = useCallback(() => {
    const v = viewRef.current;
    if (viewportRef.current) viewportRef.current.setAttribute('transform', `translate(${v.x},${v.y}) scale(${v.k})`);
    // Labels keep a readable on-screen size as the view zooms in (CSS scales their font by this factor).
    if (svgRef.current) svgRef.current.style.setProperty('--gx-inv', String(1 / Math.max(v.k, 0.6)));
    setZoomedIn(v.k >= LABEL_ZOOM);
  }, []);

  const applyPositions = useCallback(() => {
    const sim = simRef.current;
    const { nodes: nodeEls, edges: edgeEls, labels: labelEls } = elsRef.current;
    const { radius, edges: edgeGeom } = geomRef.current;
    for (const [id, el] of nodeEls) {
      const p = sim.position(id);
      if (p) el.setAttribute('transform', `translate(${p.x.toFixed(1)},${p.y.toFixed(1)})`);
    }
    for (const [id, el] of edgeEls) {
      const g = edgeGeom.get(id);
      if (!g) continue;
      const a = sim.position(g.from);
      const b = sim.position(g.to);
      if (!a || !b) continue;
      const dx = b.x - a.x;
      const dy = b.y - a.y;
      const d = Math.sqrt(dx * dx + dy * dy) || 1;
      const ra = radius.get(g.from) || 8;
      const rb = (radius.get(g.to) || 8) + 3;
      const x1 = a.x + (dx / d) * ra;
      const y1 = a.y + (dy / d) * ra;
      const x2 = b.x - (dx / d) * rb;
      const y2 = b.y - (dy / d) * rb;
      for (const line of el) {
        line.setAttribute('x1', x1.toFixed(1));
        line.setAttribute('y1', y1.toFixed(1));
        line.setAttribute('x2', x2.toFixed(1));
        line.setAttribute('y2', y2.toFixed(1));
      }
      const label = labelEls.get(id);
      if (label) {
        label.setAttribute('x', ((a.x + b.x) / 2).toFixed(1));
        label.setAttribute('y', ((a.y + b.y) / 2 - 3).toFixed(1));
      }
    }
  }, []);

  const loop = useCallback(() => {
    const sim = simRef.current;
    sim.tick();
    applyPositions();
    if (sim.running || gestureRef.current?.kind === 'node') {
      frameRef.current = requestAnimationFrame(loop);
    } else {
      frameRef.current = 0;
    }
  }, [applyPositions]);

  const kick = useCallback(() => {
    if (!frameRef.current) frameRef.current = requestAnimationFrame(loop);
  }, [loop]);

  useEffect(() => () => {
    if (frameRef.current) cancelAnimationFrame(frameRef.current);
    frameRef.current = 0;
    clearTimeout(openTimerRef.current);
  }, []);

  // Keep the simulation's node and link sets in step with the graph.
  useEffect(() => {
    simRef.current.sync(
      nodes.map((n) => n.id),
      edges.map((e) => ({ source: e.fromNodeId, target: e.toNodeId })),
      anchors || {}
    );
    kick();
  }, [nodes, edges, anchors, kick]);

  // After every render: index the rendered elements and write current positions (React does not own them).
  useLayoutEffect(() => {
    const svg = svgRef.current;
    if (!svg) return;
    const nodeEls = new Map();
    const edgeEls = new Map();
    const labelEls = new Map();
    svg.querySelectorAll('[data-node-id]').forEach((el) => nodeEls.set(el.getAttribute('data-node-id'), el));
    svg.querySelectorAll('[data-edge-line]').forEach((el) => {
      const id = el.getAttribute('data-edge-line');
      if (!edgeEls.has(id)) edgeEls.set(id, []);
      edgeEls.get(id).push(el);
    });
    svg.querySelectorAll('[data-edge-label]').forEach((el) => labelEls.set(el.getAttribute('data-edge-label'), el));
    elsRef.current = { nodes: nodeEls, edges: edgeEls, labels: labelEls };
    const radius = new Map();
    for (const n of nodes) radius.set(n.id, nodeRadius(n, degree.get(n.id)) + (selectedSet.has(n.id) ? 3 : 0));
    const edgeGeom = new Map();
    for (const e of edges) edgeGeom.set(e.id, { from: e.fromNodeId, to: e.toNodeId });
    geomRef.current = { radius, edges: edgeGeom };
    applyPositions();
  });

  const fit = useCallback(() => {
    const svg = svgRef.current;
    const b = simRef.current.bounds();
    if (!svg || !b) return;
    const w = svg.clientWidth || 800;
    const h = svg.clientHeight || 600;
    const pad = 60;
    const gw = Math.max(1, b.maxX - b.minX);
    const gh = Math.max(1, b.maxY - b.minY);
    const k = Math.max(MIN_ZOOM, Math.min(1.6, Math.min((w - pad * 2) / gw, (h - pad * 2) / gh)));
    viewRef.current = {
      k,
      x: w / 2 - ((b.minX + b.maxX) / 2) * k,
      y: h / 2 - ((b.minY + b.maxY) / 2) * k
    };
    applyView();
  }, [applyView]);

  // Center the view on load, and whenever the host asks to fit.
  useEffect(() => {
    const svg = svgRef.current;
    if (!svg) return;
    viewRef.current = { x: (svg.clientWidth || 800) / 2, y: (svg.clientHeight || 600) / 2, k: 1 };
    applyView();
  }, [applyView]);

  useEffect(() => {
    if (!fitSignal) return undefined;
    // Let the layout spread a little before fitting.
    const timer = setTimeout(fit, 450);
    return () => clearTimeout(timer);
  }, [fitSignal, fit]);

  // Pan to a node the host wants in view.
  useEffect(() => {
    if (!focus?.id) return undefined;
    const timer = setTimeout(() => {
      const svg = svgRef.current;
      const p = simRef.current.position(focus.id);
      if (!svg || !p) return;
      const v = viewRef.current;
      viewRef.current = { k: v.k, x: (svg.clientWidth || 800) / 2 - p.x * v.k, y: (svg.clientHeight || 600) / 2 - p.y * v.k };
      applyView();
    }, 60);
    return () => clearTimeout(timer);
  }, [focus, applyView]);

  const zoomAt = useCallback((factor, cx, cy) => {
    const v = viewRef.current;
    const k = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, v.k * factor));
    const f = k / v.k;
    viewRef.current = { k, x: cx - (cx - v.x) * f, y: cy - (cy - v.y) * f };
    applyView();
  }, [applyView]);

  // Wheel zoom needs a non-passive listener so the page does not scroll.
  useEffect(() => {
    const svg = svgRef.current;
    if (!svg) return undefined;
    const onWheel = (e) => {
      e.preventDefault();
      const rect = svg.getBoundingClientRect();
      const factor = Math.exp(-e.deltaY * (e.deltaMode === 1 ? 0.05 : 0.0016));
      zoomAt(factor, e.clientX - rect.left, e.clientY - rect.top);
    };
    svg.addEventListener('wheel', onWheel, { passive: false });
    return () => svg.removeEventListener('wheel', onWheel);
  }, [zoomAt]);

  const relayout = () => {
    simRef.current.unpinAll();
    simRef.current.reheat(0.8);
    kick();
  };

  const toWorld = (clientX, clientY) => {
    const rect = svgRef.current.getBoundingClientRect();
    const v = viewRef.current;
    return { x: (clientX - rect.left - v.x) / v.k, y: (clientY - rect.top - v.y) / v.k };
  };

  const onPointerDown = (e) => {
    if (e.button !== undefined && e.button !== 0) return;
    const nodeEl = e.target.closest?.('[data-node-id]');
    const edgeEl = e.target.closest?.('[data-edge-hit]');
    svgRef.current?.setPointerCapture?.(e.pointerId);
    if (nodeEl) {
      const id = nodeEl.getAttribute('data-node-id');
      const toggle = !!e.target.closest?.('[data-node-toggle]');
      gestureRef.current = { kind: 'node', id, toggle, sx: e.clientX, sy: e.clientY, moved: false, additive: e.shiftKey || e.metaKey || e.ctrlKey };
      return;
    }
    gestureRef.current = {
      kind: 'pan',
      edgeId: edgeEl ? edgeEl.getAttribute('data-edge-hit') : null,
      sx: e.clientX,
      sy: e.clientY,
      vx: viewRef.current.x,
      vy: viewRef.current.y,
      moved: false
    };
  };

  const onPointerMove = (e) => {
    const g = gestureRef.current;
    if (!g) return;
    const dx = e.clientX - g.sx;
    const dy = e.clientY - g.sy;
    if (!g.moved && Math.abs(dx) + Math.abs(dy) < CLICK_SLOP) return;
    g.moved = true;
    if (g.kind === 'node') {
      const p = toWorld(e.clientX, e.clientY);
      // Move only this node: no reheat, so its neighbors are not dragged along.
      simRef.current.pin(g.id, p.x, p.y);
      kick();
    } else {
      viewRef.current = { ...viewRef.current, x: g.vx + dx, y: g.vy + dy };
      applyView();
    }
  };

  const onPointerUp = (e) => {
    const g = gestureRef.current;
    gestureRef.current = null;
    svgRef.current?.releasePointerCapture?.(e.pointerId);
    if (!g) return;
    if (g.kind === 'node') {
      // A dragged node stays pinned where it was dropped.
      if (g.moved) return;
      clearTimeout(openTimerRef.current);
      if (g.toggle) {
        lastClickRef.current = null;
        onToggleExpand?.(g.id);
        return;
      }
      // Pointer capture retargets the browser's dblclick, so double-clicks are detected here.
      const now = Date.now();
      const last = lastClickRef.current;
      if (last && last.id === g.id && now - last.time < DOUBLE_CLICK_MS) {
        lastClickRef.current = null;
        onToggleExpand?.(g.id);
        return;
      }
      lastClickRef.current = { id: g.id, time: now };
      onSelectNode?.(g.id, g.additive);
      if (!g.additive) openTimerRef.current = setTimeout(() => onOpenNode?.(g.id), DOUBLE_CLICK_MS);
      return;
    }
    if (!g.moved) {
      clearTimeout(openTimerRef.current);
      if (g.edgeId) {
        onSelectEdge?.(g.edgeId);
        onOpenEdge?.(g.edgeId);
      } else {
        onClearSelection?.();
      }
    }
  };

  const onPointerOver = (e) => {
    if (gestureRef.current) return;
    const nodeEl = e.target.closest?.('[data-node-id]');
    const edgeEl = nodeEl ? null : e.target.closest?.('[data-edge-hit]');
    let next = null;
    if (nodeEl) next = { kind: 'node', id: nodeEl.getAttribute('data-node-id') };
    else if (edgeEl) next = { kind: 'edge', id: edgeEl.getAttribute('data-edge-hit') };
    setHover((prev) => {
      if (!prev && !next) return prev;
      if (prev && next && prev.kind === next.kind && prev.id === next.id) return prev;
      return next;
    });
  };

  const onPointerLeave = () => setHover(null);

  const onKeyDown = (e) => {
    const svg = svgRef.current;
    if (!svg) return;
    const cx = svg.clientWidth / 2;
    const cy = svg.clientHeight / 2;
    if (e.key === '+' || e.key === '=') { zoomAt(1.2, cx, cy); e.preventDefault(); }
    else if (e.key === '-') { zoomAt(1 / 1.2, cx, cy); e.preventDefault(); }
    else if (e.key === '0') { fit(); e.preventDefault(); }
    else if (e.key === 'Enter') {
      if (selectedEdgeId) onOpenEdge?.(selectedEdgeId);
      else if (selectedNodeIds?.length) onOpenNode?.(selectedNodeIds[selectedNodeIds.length - 1]);
      e.preventDefault();
    } else if (e.key === 'Delete' || e.key === 'Backspace') {
      // Removes the selection from the view only; deleting from the graph is done in the details modal.
      if (selectedEdgeId || selectedNodeIds?.length) { onRemoveSelection?.(); e.preventDefault(); }
    } else if (e.key === 'Escape') onClearSelection?.();
  };

  const showAllLabels = nodes.length <= ALL_LABELS_UNDER || zoomedIn;
  const labeledEdgeIds = new Set(labeledEdges.map((e) => e.id));
  const anySelection = selectedSet.size > 0 || !!selectedEdgeId || (pathNodeIds && pathNodeIds.size > 0);

  const zoomButton = (factor) => {
    const svg = svgRef.current;
    if (svg) zoomAt(factor, svg.clientWidth / 2, svg.clientHeight / 2);
  };

  return (
    <div className="gx-canvas-wrap">
      <svg
        ref={svgRef}
        className={`gx-canvas${anySelection ? ' gx-has-focus' : ''}`}
        role="application"
        aria-label={t('graph.canvasLabel')}
        tabIndex={0}
        onPointerDown={onPointerDown}
        onPointerMove={onPointerMove}
        onPointerUp={onPointerUp}
        onPointerCancel={onPointerUp}
        onPointerOver={onPointerOver}
        onPointerLeave={onPointerLeave}
        onKeyDown={onKeyDown}
      >
        <defs>
          <marker id={`gx-arrow-${uid}`} viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
            <path d="M0,0 L10,5 L0,10 z" className="gx-arrow" />
          </marker>
          <marker id={`gx-arrow-hl-${uid}`} viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
            <path d="M0,0 L10,5 L0,10 z" className="gx-arrow gx-arrow-hl" />
          </marker>
        </defs>
        <g ref={viewportRef}>
          <g className="gx-edges">
            {edges.map((e) => {
              const onPath = pathEdgeIds && pathEdgeIds.has(e.id);
              const hl = e.id === selectedEdgeId || onPath || labeledEdgeIds.has(e.id);
              const cls = [
                'gx-edge',
                isClosed(e.tags) ? 'gx-edge-closed' : '',
                hl ? 'gx-edge-hl' : '',
                onPath ? 'gx-edge-path' : '',
                e.id === selectedEdgeId ? 'gx-edge-selected' : ''
              ].filter(Boolean).join(' ');
              return (
                <g key={e.id}>
                  <line data-edge-line={e.id} className={cls} markerEnd={`url(#${hl ? `gx-arrow-hl-${uid}` : `gx-arrow-${uid}`})`} />
                  <line data-edge-line={e.id} data-edge-hit={e.id} className="gx-edge-hit">
                    <title>{edgeLabel(e, t)}</title>
                  </line>
                </g>
              );
            })}
          </g>
          <g className="gx-edge-labels">
            {labeledEdges.map((e) => (
              <text key={e.id} data-edge-label={e.id} className="gx-edge-label" textAnchor="middle">{edgeLabel(e, t)}</text>
            ))}
          </g>
          <g className="gx-nodes">
            {nodes.map((n) => {
              const selected = selectedSet.has(n.id);
              const onPath = pathNodeIds && pathNodeIds.has(n.id);
              const near = focusSet.has(n.id) || neighborSet.has(n.id);
              const r = nodeRadius(n, degree.get(n.id));
              const cls = [
                'gx-node',
                selected ? 'gx-node-selected' : '',
                onPath ? 'gx-node-path' : '',
                near || onPath ? 'gx-node-near' : '',
                isSystemNode(n) ? 'gx-node-system' : ''
              ].filter(Boolean).join(' ');
              const showLabel = showAllLabels || selected || near || onPath;
              const expanded = !!expandedIds?.has(n.id);
              const hovered = hover?.kind === 'node' && hover.id === n.id;
              const rr = selected ? r + 3 : r;
              const badge = expanded || selected || hovered;
              const bx = rr * 0.78 + 3;
              return (
                <g key={n.id} data-node-id={n.id} className={cls}>
                  {expanded && <circle className="gx-node-ring" r={rr + 4} />}
                  <circle r={rr} style={{ fill: typeColor(n.nodeType) }} />
                  {showLabel && <text className="gx-node-label" y={r + 12 + (expanded ? 3 : 0)} textAnchor="middle">{truncate(n.name || n.canonicalName || n.id)}</text>}
                  {badge && (
                    <g data-node-toggle="true" className={`gx-node-toggle${expanded ? ' gx-node-toggle-on' : ''}`} transform={`translate(${bx.toFixed(1)},${(-bx).toFixed(1)})`}>
                      <circle r="6.5" />
                      <path d={expanded ? 'M-3,0 H3' : 'M-3,0 H3 M0,-3 V3'} />
                      <title>{expanded ? t('graph.collapse') : t('graph.expand')}</title>
                    </g>
                  )}
                  <title>{`${n.name || n.id} (${n.nodeType})${expanded ? ` · ${t('graph.expanded')}` : ''}`}</title>
                </g>
              );
            })}
          </g>
        </g>
      </svg>
      <div className="gx-canvas-controls">
        <div className="gx-control-stack">
          <button type="button" onClick={() => zoomButton(1.25)} title={t('graph.zoomIn')} aria-label={t('graph.zoomIn')}><GraphIcon name="plus" /></button>
          <button type="button" onClick={() => zoomButton(0.8)} title={t('graph.zoomOut')} aria-label={t('graph.zoomOut')}><GraphIcon name="minus" /></button>
          <button type="button" onClick={fit} title={t('graph.fit')} aria-label={t('graph.fit')} disabled={nodes.length === 0}><GraphIcon name="fit" /></button>
          <button type="button" onClick={relayout} title={t('graph.relayout')} aria-label={t('graph.relayout')} disabled={nodes.length === 0}><GraphIcon name="reload" /></button>
        </div>
        {controls}
      </div>
      {nodes.length === 0 && <div className="gx-canvas-empty">{emptyMessage || t('graph.canvasEmpty')}</div>}
    </div>
  );
}

export default GraphCanvas;
