// A small force-directed layout: pairwise repulsion, springs along edges, and a weak pull to the origin, cooled
// by an "alpha" that decays each tick so the layout settles and the animation loop can stop. Pairwise repulsion
// is O(n^2) per tick, which stays well under a frame for a few hundred nodes; beyond NEAR_LIMIT nodes, pairs
// farther apart than the cutoff are skipped to keep the cost bounded.

const REPULSION = 2600;
const SPRING_LENGTH = 90;
const SPRING_STRENGTH = 0.06;
const GRAVITY = 0.012;
const VELOCITY_DECAY = 0.55;
const ALPHA_DECAY = 0.0228;
const ALPHA_MIN = 0.004;
const MAX_STEP = 40;
const NEAR_LIMIT = 250;
const CUTOFF2 = 600 * 600;

export class ForceSimulation {
  constructor() {
    this.nodes = new Map(); // id -> { id, x, y, vx, vy, fx, fy }
    this.links = []; // [{ source, target }] (ids)
    this.alpha = 0;
  }

  get running() {
    return this.alpha > ALPHA_MIN;
  }

  // Bring the node and link sets in line with the graph, keeping existing positions. New nodes start near an
  // anchor (the node they were expanded from) when given, otherwise near a connected node or the origin.
  sync(nodeIds, links, anchors = {}) {
    const wanted = new Set(nodeIds);
    let added = 0;
    for (const id of [...this.nodes.keys()]) {
      if (!wanted.has(id)) this.nodes.delete(id);
    }
    const neighbor = new Map();
    for (const l of links) {
      if (!neighbor.has(l.source)) neighbor.set(l.source, l.target);
      if (!neighbor.has(l.target)) neighbor.set(l.target, l.source);
    }
    for (const id of nodeIds) {
      if (this.nodes.has(id)) continue;
      let base = anchors[id] ? this.nodes.get(anchors[id]) : null;
      if (!base && neighbor.has(id)) base = this.nodes.get(neighbor.get(id)) || null;
      const spread = base ? 60 : 220;
      const angle = Math.random() * Math.PI * 2;
      const r = spread * (0.3 + Math.random() * 0.7);
      this.nodes.set(id, {
        id,
        x: (base ? base.x : 0) + Math.cos(angle) * r,
        y: (base ? base.y : 0) + Math.sin(angle) * r,
        vx: 0,
        vy: 0,
        fx: null,
        fy: null
      });
      added += 1;
    }
    this.links = links.filter((l) => this.nodes.has(l.source) && this.nodes.has(l.target));
    if (added > 0 || this.nodes.size !== nodeIds.length) this.reheat(added > 0 ? 0.8 : 0.3);
    else this.reheat(0.15);
  }

  reheat(alpha = 0.5) {
    this.alpha = Math.max(this.alpha, alpha);
  }

  position(id) {
    return this.nodes.get(id) || null;
  }

  pin(id, x, y) {
    const n = this.nodes.get(id);
    if (!n) return;
    n.fx = x;
    n.fy = y;
    n.x = x;
    n.y = y;
    n.vx = 0;
    n.vy = 0;
  }

  // Release every pinned node so the layout can arrange them again.
  unpinAll() {
    for (const n of this.nodes.values()) {
      n.fx = null;
      n.fy = null;
    }
  }

  unpin(id) {
    const n = this.nodes.get(id);
    if (!n) return;
    n.fx = null;
    n.fy = null;
  }

  tick() {
    if (!this.running) return false;
    const list = [...this.nodes.values()];
    const count = list.length;
    const alpha = this.alpha;
    const far = count > NEAR_LIMIT;

    for (let i = 0; i < count; i += 1) {
      const a = list[i];
      for (let j = i + 1; j < count; j += 1) {
        const b = list[j];
        let dx = b.x - a.x;
        let dy = b.y - a.y;
        let d2 = dx * dx + dy * dy;
        if (far && d2 > CUTOFF2) continue;
        if (d2 < 0.01) {
          dx = (Math.random() - 0.5) * 0.5;
          dy = (Math.random() - 0.5) * 0.5;
          d2 = dx * dx + dy * dy + 0.01;
        }
        const d = Math.sqrt(d2);
        const f = (REPULSION * alpha) / Math.max(d2, 25);
        const fx = (dx / d) * f;
        const fy = (dy / d) * f;
        a.vx -= fx;
        a.vy -= fy;
        b.vx += fx;
        b.vy += fy;
      }
    }

    for (const l of this.links) {
      const a = this.nodes.get(l.source);
      const b = this.nodes.get(l.target);
      if (!a || !b || a === b) continue;
      const dx = b.x - a.x;
      const dy = b.y - a.y;
      const d = Math.sqrt(dx * dx + dy * dy) || 0.01;
      const f = (d - SPRING_LENGTH) * SPRING_STRENGTH * alpha;
      const fx = (dx / d) * f;
      const fy = (dy / d) * f;
      a.vx += fx;
      a.vy += fy;
      b.vx -= fx;
      b.vy -= fy;
    }

    for (const n of list) {
      if (n.fx !== null) {
        n.x = n.fx;
        n.y = n.fy;
        n.vx = 0;
        n.vy = 0;
        continue;
      }
      n.vx = (n.vx - n.x * GRAVITY * alpha) * VELOCITY_DECAY;
      n.vy = (n.vy - n.y * GRAVITY * alpha) * VELOCITY_DECAY;
      n.x += Math.max(-MAX_STEP, Math.min(MAX_STEP, n.vx));
      n.y += Math.max(-MAX_STEP, Math.min(MAX_STEP, n.vy));
    }

    this.alpha += (0 - this.alpha) * ALPHA_DECAY;
    return true;
  }

  bounds() {
    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;
    for (const n of this.nodes.values()) {
      if (n.x < minX) minX = n.x;
      if (n.y < minY) minY = n.y;
      if (n.x > maxX) maxX = n.x;
      if (n.y > maxY) maxY = n.y;
    }
    if (!Number.isFinite(minX)) return null;
    return { minX, minY, maxX, maxY };
  }
}
