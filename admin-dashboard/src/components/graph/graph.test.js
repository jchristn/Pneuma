import { describe, expect, it } from 'vitest';
import { ForceSimulation } from './forceSimulation';
import { looksLikeId } from './graphUtils';
import {
  addSeeds,
  collapseCount,
  emptyExpansion,
  forgetNodes,
  isExpanded,
  isKept,
  planCollapse,
  rebuildPlan,
  recordExpansion
} from './graphExpansion';
import {
  edgeConfidence,
  edgeLabel,
  enumeration,
  errorText,
  formatPeriod,
  isAliasKey,
  isClosed,
  isCurated,
  isReservedTag,
  mergeSummary,
  nodeAliases,
  isValidPartialDate,
  isValidRange,
  parseLabels,
  parseSnapshot,
  periodEnd,
  periodStart,
  rowsToTags,
  splitTags,
  typeColor
} from './graphUtils';

describe('graphUtils', () => {
  it('treats reserved tag keys case-insensitively', () => {
    expect(isReservedTag('curated')).toBe(true);
    expect(isReservedTag('SubjectId')).toBe(true);
    expect(isReservedTag('sha256')).toBe(true);
    expect(isReservedTag('topic')).toBe(false);
  });

  it('splits tags and drops reserved and blank keys when saving', () => {
    const { reserved, editable } = splitTags({ curated: 'true', topic: 'a', confidence: '0.5' });
    expect(reserved.map((r) => r.key)).toEqual(['confidence', 'curated']);
    expect(editable).toEqual([{ key: 'topic', value: 'a' }]);
    expect(rowsToTags([{ key: ' topic ', value: 'x' }, { key: '', value: 'y' }, { key: 'weight', value: '2' }])).toEqual({ topic: 'x' });
  });

  it('reads curated and confidence from tags', () => {
    expect(isCurated({ tags: { curated: 'True' } })).toBe(true);
    expect(isCurated({ tags: {} })).toBe(false);
    expect(edgeConfidence({ tags: { confidence: '0.75' } })).toBe(0.75);
    expect(edgeConfidence({ tags: {} })).toBeNull();
  });

  it('normalizes enumeration results', () => {
    expect(enumeration({ objects: [1, 2], totalRecords: 9, endOfResults: false })).toEqual({ items: [1, 2], total: 9, end: false });
    expect(enumeration([1])).toEqual({ items: [1], total: 1, end: true });
    expect(enumeration(null)).toEqual({ items: [], total: 0, end: true });
  });

  it('extracts server error messages', () => {
    expect(errorText({ body: { error: 'Conflict', message: 'Already reverted.' } })).toBe('Already reverted.');
    expect(errorText({ message: '{"error":"BadRequest","message":"Reserved tag."}' })).toBe('Reserved tag.');
    expect(errorText(null, 'x')).toBe('x');
  });

  it('parses labels and snapshots', () => {
    expect(parseLabels(' a, b ,,c')).toEqual(['a', 'b', 'c']);
    expect(parseSnapshot('{"a":1}')).toEqual({ a: 1 });
    expect(parseSnapshot('')).toBeNull();
    expect(parseSnapshot('plain')).toBe('plain');
  });

  it('gives a type a stable palette color and system types a muted one', () => {
    expect(typeColor('Person')).toBe(typeColor('Person'));
    expect(typeColor('Person')).toMatch(/^var\(--gx-c\d\)$/);
    expect(typeColor('Chunk')).toBe('var(--gx-system)');
  });
});

describe('valid time', () => {
  it('treats the temporal tag keys as reserved', () => {
    for (const key of ['validFrom', 'validTo', 'observedUtc', 'supersededBy', 'VALIDFROM']) expect(isReservedTag(key)).toBe(true);
    expect(rowsToTags([{ key: 'validFrom', value: '1914' }, { key: 'supersededBy', value: 'e1' }, { key: 'x', value: '1' }])).toEqual({ x: '1' });
  });

  it('validates partial dates', () => {
    for (const ok of ['1939', '1939-06', '1939-06-30', '2024-02-29', ' 1939 ']) expect(isValidPartialDate(ok)).toBe(true);
    for (const bad of ['', '39', '1939-6', '1939-13', '1939-00', '1939-06-31', '2023-02-29', '1939/06', 'abc', null]) expect(isValidPartialDate(bad)).toBe(false);
  });

  it('computes the first and last day a partial date covers', () => {
    expect(periodStart('1939')).toBe('1939-01-01');
    expect(periodStart('1939-06')).toBe('1939-06-01');
    expect(periodStart('1939-06-15')).toBe('1939-06-15');
    expect(periodEnd('1939')).toBe('1939-12-31');
    expect(periodEnd('1940-02')).toBe('1940-02-29');
    expect(periodEnd('1939-06-15')).toBe('1939-06-15');
    expect(periodStart('nope')).toBeNull();
    expect(periodEnd('')).toBeNull();
  });

  it('checks that valid from is not after valid to', () => {
    expect(isValidRange('1914', '1939')).toBe(true);
    expect(isValidRange('1939', '1939')).toBe(true);
    expect(isValidRange('1939-06', '1939')).toBe(true);
    expect(isValidRange('1939', '1939-01-01')).toBe(true);
    expect(isValidRange('1939-02', '1939-01')).toBe(false);
    expect(isValidRange('1940', '1939')).toBe(false);
    expect(isValidRange('', '1939')).toBe(true);
    expect(isValidRange('1940', '')).toBe(true);
  });

  it('formats a period and labels closed edges', () => {
    expect(formatPeriod({ validFrom: '1914', validTo: '1939' })).toBe('1914–1939');
    expect(formatPeriod({ validFrom: '1920' })).toBe('from 1920');
    expect(formatPeriod({ validTo: '1939' })).toBe('until 1939');
    expect(formatPeriod({ validFrom: '1939', validTo: '1939' })).toBe('1939');
    expect(formatPeriod({})).toBe('');
    expect(formatPeriod(null)).toBe('');
    const t = (key, { date }) => `${key}:${date}`;
    expect(formatPeriod({ validFrom: '1920' }, t)).toBe('graph.periodFrom:1920');
    expect(formatPeriod({ validTo: '1939' }, t)).toBe('graph.periodUntil:1939');
    expect(edgeLabel({ edgeType: 'HEADED_BY', tags: { validFrom: '1914', validTo: '1939' } })).toBe('HEADED_BY (1914–1939)');
    expect(edgeLabel({ edgeType: 'HEADED_BY', tags: {} })).toBe('HEADED_BY');
    expect(isClosed({ validTo: '1939' })).toBe(true);
    expect(isClosed({ validFrom: '1914' })).toBe(false);
    expect(isClosed({ validTo: '' })).toBe(false);
    expect(isClosed(undefined)).toBe(false);
  });
});

describe('ForceSimulation', () => {
  it('settles and keeps connected nodes closer than unconnected ones', () => {
    const sim = new ForceSimulation();
    const ids = Array.from({ length: 30 }, (_, i) => `n${i}`);
    const links = ids.slice(1, 10).map((id) => ({ source: 'n0', target: id }));
    sim.sync(ids, links);
    let ticks = 0;
    while (sim.running && ticks < 2000) { sim.tick(); ticks += 1; }
    expect(sim.running).toBe(false);
    const a = sim.position('n0');
    const dist = (id) => { const p = sim.position(id); return Math.hypot(p.x - a.x, p.y - a.y); };
    const linked = ids.slice(1, 10).reduce((s, id) => s + dist(id), 0) / 9;
    const unlinked = ids.slice(10).reduce((s, id) => s + dist(id), 0) / 20;
    expect(linked).toBeLessThan(unlinked);
    for (const id of ids) expect(Number.isFinite(sim.position(id).x)).toBe(true);
  });

  it('drops removed nodes and links to them', () => {
    const sim = new ForceSimulation();
    sim.sync(['a', 'b'], [{ source: 'a', target: 'b' }]);
    sim.sync(['a'], [{ source: 'a', target: 'b' }]);
    expect(sim.position('b')).toBeNull();
    expect(sim.links).toEqual([]);
  });

  it('ticks 300 nodes quickly', () => {
    const sim = new ForceSimulation();
    const ids = Array.from({ length: 300 }, (_, i) => `n${i}`);
    const links = ids.slice(1).map((id, i) => ({ source: ids[Math.floor(i / 3)], target: id }));
    sim.sync(ids, links);
    const start = performance.now();
    for (let i = 0; i < 20; i += 1) sim.tick();
    expect((performance.now() - start) / 20).toBeLessThan(16);
  });
});

describe('graphExpansion', () => {
  const seeded = () => addSeeds(emptyExpansion(), ['a']);

  it('records seeds and expansions without mutating the earlier state', () => {
    const s0 = emptyExpansion();
    const s1 = addSeeds(s0, ['a', 'a', null]);
    expect(s0.seeds.size).toBe(0);
    expect([...s1.seeds]).toEqual(['a']);
    expect(addSeeds(s1, ['a'])).toBe(s1);
    const s2 = recordExpansion(s1, 'a', ['a', 'b', 'c']);
    expect(isExpanded(s1, 'a')).toBe(false);
    expect(isExpanded(s2, 'a')).toBe(true);
    expect([...s2.expanded.get('a')]).toEqual(['b', 'c']);
  });

  it('collapses the nodes only that expansion brought in', () => {
    const s = recordExpansion(seeded(), 'a', ['b', 'c']);
    const plan = planCollapse(s, 'a');
    expect(plan.removeIds.sort()).toEqual(['b', 'c']);
    expect(isExpanded(plan.state, 'a')).toBe(false);
    expect(plan.state.seeds.has('a')).toBe(true);
    expect(collapseCount(s, 'a')).toBe(2);
  });

  it('keeps seeds, expanded nodes, anchored nodes, and nodes another expansion returned', () => {
    let s = addSeeds(emptyExpansion(), ['a', 'x']);
    s = recordExpansion(s, 'a', ['b', 'c', 'd', 'x', 'p']);
    s = recordExpansion(s, 'b', ['a', 'c', 'e']);
    s = recordExpansion(s, 'd', ['f']);
    const plan = planCollapse(s, 'a', new Set(['p']));
    // b and d are expanded, c came from b too, x is a seed, p is on the path.
    expect(plan.removeIds).toEqual([]);
    expect(isKept(plan.state, 'c')).toBe(true);
    // Collapsing b now removes c and e (a is a seed), but not d's neighbor f.
    const plan2 = planCollapse(plan.state, 'b');
    expect(plan2.removeIds.sort()).toEqual(['c', 'e']);
  });

  it('keeps a node while any of several expansions that returned it is still expanded', () => {
    let s = addSeeds(emptyExpansion(), ['a', 'b']);
    s = recordExpansion(s, 'a', ['shared', 'onlyA']);
    s = recordExpansion(s, 'b', ['shared']);
    const first = planCollapse(s, 'a');
    expect(first.removeIds).toEqual(['onlyA']);
    const second = planCollapse(first.state, 'b');
    expect(second.removeIds).toEqual(['shared']);
  });

  it('changes nothing when collapsing a node that is not expanded', () => {
    const s = seeded();
    const plan = planCollapse(s, 'a');
    expect(plan.state).toBe(s);
    expect(plan.removeIds).toEqual([]);
  });

  it('forgets nodes that leave the canvas everywhere they are recorded', () => {
    let s = addSeeds(emptyExpansion(), ['a', 'b']);
    s = recordExpansion(s, 'a', ['b', 'c']);
    s = recordExpansion(s, 'c', ['d']);
    const next = forgetNodes(s, ['b', 'c']);
    expect([...next.seeds]).toEqual(['a']);
    expect(next.expanded.has('c')).toBe(false);
    expect([...next.expanded.get('a')]).toEqual([]);
    expect(forgetNodes(s, [])).toBe(s);
  });

  it('plans a rebuild of every seed and expander once', () => {
    let s = addSeeds(emptyExpansion(), ['a', 'b']);
    s = recordExpansion(s, 'a', ['c']);
    s = recordExpansion(s, 'c', ['d']);
    expect(rebuildPlan(s)).toEqual([
      { id: 'a', seed: true, expand: true },
      { id: 'b', seed: true, expand: false },
      { id: 'c', seed: false, expand: true }
    ]);
  });
});

describe('ForceSimulation pinning', () => {
  it('keeps a dragged node where it was dropped until the layout is re-run', () => {
    const sim = new ForceSimulation();
    sim.sync(['a', 'b', 'c'], [{ source: 'a', target: 'b' }, { source: 'b', target: 'c' }]);
    for (let i = 0; i < 50; i += 1) sim.tick();
    sim.pin('a', 500, -300);
    sim.reheat(0.8);
    for (let i = 0; i < 50; i += 1) sim.tick();
    expect(sim.position('a')).toMatchObject({ x: 500, y: -300 });
    sim.unpinAll();
    sim.reheat(0.8);
    for (let i = 0; i < 50; i += 1) sim.tick();
    expect(sim.position('a').x).not.toBe(500);
  });
});

describe('looksLikeId', () => {
  it('recognizes GUIDs and prefixed ids but not ordinary values', () => {
    expect(looksLikeId('8c4c3aab-ff4c-447f-b4ca-c50b74baf36a')).toBe(true);
    expect(looksLikeId('job_mxqas6kj_l8vAL4InT5Gvtu3Ambw')).toBe(true);
    expect(looksLikeId('usr_mxpqlc11_8OZPIPIfID7Gqq5biFE')).toBe(true);
    expect(looksLikeId('0.950')).toBe(false);
    expect(looksLikeId('2026-12-16T17:00:39.348Z')).toBe(false);
    expect(looksLikeId('true')).toBe(false);
  });
});

describe('entity-resolution aliases', () => {
  it('treats aliases and alias.* keys as reserved', () => {
    expect(isReservedTag('aliases')).toBe(true);
    expect(isReservedTag('Aliases')).toBe(true);
    expect(isReservedTag('alias.ibm')).toBe(true);
    expect(isReservedTag('ALIAS.International Business Machines')).toBe(true);
    expect(isReservedTag('aliasNote')).toBe(false);
    expect(isReservedTag('alias')).toBe(false);
    expect(isAliasKey('alias.ibm')).toBe(true);
    expect(isAliasKey('aliases')).toBe(false);
  });

  it('keeps alias tags out of the editable set and out of saved tags', () => {
    const { reserved, editable } = splitTags({ topic: 'x', aliases: '["IBM"]', 'alias.ibm': 'true' });
    expect(editable.map((r) => r.key)).toEqual(['topic']);
    expect(reserved.map((r) => r.key)).toEqual(['alias.ibm', 'aliases']);
    expect(rowsToTags([{ key: 'alias.x', value: 'true' }, { key: 'aliases', value: '[]' }, { key: 'k', value: 'v' }])).toEqual({ k: 'v' });
  });

  it('reads display names from the aliases tag', () => {
    const node = { name: 'IBM', tags: { aliases: '["IBM", "International Business Machines", " I.B.M. ", "", "international business machines", 7]' } };
    expect(nodeAliases(node)).toEqual(['International Business Machines', 'I.B.M.']);
    expect(nodeAliases({ name: 'A', tags: { Aliases: '["B"]' } })).toEqual(['B']);
    expect(nodeAliases({ name: 'A', tags: { aliases: ['B', 'A'] } })).toEqual(['B']);
  });

  it('ignores missing or garbage aliases', () => {
    expect(nodeAliases(null)).toEqual([]);
    expect(nodeAliases({ name: 'A' })).toEqual([]);
    expect(nodeAliases({ name: 'A', tags: {} })).toEqual([]);
    expect(nodeAliases({ name: 'A', tags: { aliases: '' } })).toEqual([]);
    expect(nodeAliases({ name: 'A', tags: { aliases: 'not json' } })).toEqual([]);
    expect(nodeAliases({ name: 'A', tags: { aliases: '{"name":"B"}' } })).toEqual([]);
    expect(nodeAliases({ name: 'A', tags: { aliases: '"B"' } })).toEqual([]);
    expect(nodeAliases({ name: 'A', tags: { aliases: '[null, {}, ["B"]]' } })).toEqual([]);
  });
});

describe('mergeSummary', () => {
  it('names both nodes and counts the relationships of a merge', () => {
    const edit = {
      operation: 'Merge',
      entityId: 'target-id',
      beforeJson: JSON.stringify({ source: { id: 's', name: 'I.B.M.' }, sourceEdges: [], target: { id: 'target-id', name: 'IBM (old)' } }),
      afterJson: JSON.stringify({ target: { id: 'target-id', name: 'IBM' }, movedEdgeIds: ['a', 'b'], consolidatedEdgeIds: ['c'], droppedEdgeIds: [] })
    };
    expect(mergeSummary(edit)).toEqual({ source: 'I.B.M.', target: 'IBM', moved: 2, consolidated: 1, dropped: 0 });
  });

  it('is null for other operations and tolerates bad snapshots', () => {
    expect(mergeSummary({ operation: 'Delete' })).toBeNull();
    expect(mergeSummary(null)).toBeNull();
    expect(mergeSummary({ operation: 'Merge', entityId: 'n1', beforeJson: 'garbage', afterJson: null }))
      .toEqual({ source: '', target: 'n1', moved: 0, consolidated: 0, dropped: 0 });
    expect(mergeSummary({ operation: 'Merge', entityId: 'n1', beforeJson: { source: { canonicalName: 'ibm' }, target: { name: 'IBM' } } }).source).toBe('ibm');
  });
});
