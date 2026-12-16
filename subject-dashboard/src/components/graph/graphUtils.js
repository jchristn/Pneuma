// Shared helpers for the graph explorer and editor. This folder is kept identical in the subject and admin
// dashboards (see README.md): everything dashboard-specific comes in through the GraphKit context.

// Node types Pneuma creates for structure; the editor shows them read-only (D5).
export const SYSTEM_NODE_TYPES = ['Source', 'Cell', 'Chunk', 'CommunitySummary'];

// Structural edge types joining system nodes; they cannot be created, edited, or deleted (D5).
export const STRUCTURAL_EDGE_TYPES = ['DERIVED_FROM_SOURCE', 'HAS_CELL', 'HAS_CHUNK'];

// Tag keys Pneuma manages (D6). Shown read-only; the editor never sends them.
export const RESERVED_TAG_KEYS = [
  'tenantId', 'subjectId', 'nodeType', 'canonicalName', 'assertedByJob', 'assertedBy', 'sourceId',
  'confidence', 'weight', 'corroborations', 'rights', 'authority',
  'curated', 'curatedBy', 'curatedUtc', 'lastEditId', 'sha256',
  // Valid time (temporal facts): set through the edge form's own fields, never as free-form tags.
  'validFrom', 'validTo', 'observedUtc', 'supersededBy'
];

// Entity-resolution aliases (R3): `aliases` holds a JSON array of the node's display names, and one
// `alias.<normalized name>` tag per name. Both are managed by ingestion and merges.
export const ALIASES_TAG_KEY = 'aliases';
export const ALIAS_TAG_PREFIX = 'alias.';

const RESERVED_LOWER = new Set([...RESERVED_TAG_KEYS, ALIASES_TAG_KEY].map((k) => k.toLowerCase()));

// True for an `alias.<normalized name>` key (noise in the tag lists; the node's Aliases show the names).
export function isAliasKey(key) {
  return String(key || '').toLowerCase().startsWith(ALIAS_TAG_PREFIX);
}

export function isReservedTag(key) {
  const lower = String(key || '').toLowerCase();
  return RESERVED_LOWER.has(lower) || isAliasKey(lower);
}

// The display names in a node's `aliases` tag (a JSON array string): trimmed, non-empty, de-duplicated, and
// without the node's own name. Anything that does not parse as an array gives [].
export function nodeAliases(node) {
  const direct = node?.tags?.[ALIASES_TAG_KEY];
  let parsed = Array.isArray(direct) ? direct : null;
  if (!parsed) {
    const raw = tagValue(node?.tags, ALIASES_TAG_KEY);
    if (!raw) return [];
    try {
      parsed = JSON.parse(raw);
    } catch {
      return [];
    }
  }
  if (!Array.isArray(parsed)) return [];
  const own = String(node?.name || '').trim().toLowerCase();
  const seen = new Set();
  const out = [];
  for (const item of parsed) {
    if (typeof item !== 'string') continue;
    const name = item.trim();
    const lower = name.toLowerCase();
    if (!name || lower === own || seen.has(lower)) continue;
    seen.add(lower);
    out.push(name);
  }
  return out;
}

export function isSystemNode(node) {
  return !!node && SYSTEM_NODE_TYPES.includes(node.nodeType);
}

export function isStructuralEdge(edge) {
  return !!edge && STRUCTURAL_EDGE_TYPES.includes(edge.edgeType);
}

export function isCurated(entity) {
  const v = entity?.tags?.curated;
  return v === true || String(v).toLowerCase() === 'true';
}

// Split an entity's tags into the reserved (read-only) and editable sets.
export function splitTags(tags) {
  const reserved = [];
  const editable = [];
  for (const [key, value] of Object.entries(tags || {})) {
    (isReservedTag(key) ? reserved : editable).push({ key, value: value == null ? '' : String(value) });
  }
  reserved.sort((a, b) => a.key.localeCompare(b.key));
  editable.sort((a, b) => a.key.localeCompare(b.key));
  return { reserved, editable };
}

// Tag rows from the editor back into the object the API takes (blank keys and reserved keys are dropped).
export function rowsToTags(rows) {
  const out = {};
  for (const r of rows || []) {
    const key = (r.key || '').trim();
    if (!key || isReservedTag(key)) continue;
    out[key] = r.value ?? '';
  }
  return out;
}

export function edgeConfidence(edge) {
  const raw = edge?.tags?.confidence;
  if (raw === undefined || raw === null || raw === '') return null;
  const n = Number(raw);
  return Number.isFinite(n) ? n : null;
}

export function parseLabels(text) {
  return String(text || '')
    .split(',')
    .map((s) => s.trim())
    .filter(Boolean);
}

// The message to show for a failed API call: the server's { message } or { error } when present.
export function errorText(err, fallback = '') {
  if (!err) return fallback;
  const body = err.body;
  if (body && typeof body === 'object') {
    if (body.message) return String(body.message);
    if (body.error) return String(body.error);
  }
  if (typeof err.message === 'string' && err.message) {
    const m = err.message.trim();
    if (m.startsWith('{')) {
      try {
        const parsed = JSON.parse(m);
        if (parsed?.message || parsed?.error) return String(parsed.message || parsed.error);
      } catch {
        /* not JSON */
      }
    }
    return m;
  }
  return fallback;
}

// Number of colors in the node palette (CSS custom properties --gx-c0 .. --gx-c9 in Graph.css, theme-aware).
export const PALETTE_SIZE = 10;

function hashString(s) {
  let h = 2166136261;
  for (let i = 0; i < s.length; i += 1) {
    h ^= s.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return h >>> 0;
}

// A stable CSS color for a node type: system types are muted, others hash into the palette so a type keeps its
// color across sessions and between the two dashboards.
export function typeColor(type) {
  if (SYSTEM_NODE_TYPES.includes(type)) return 'var(--gx-system)';
  return `var(--gx-c${hashString(String(type || '')) % PALETTE_SIZE})`;
}

// EnumerationResult (objects, totalRecords, endOfResults, ...) or a bare array into { items, total, end }.
export function enumeration(resp) {
  if (Array.isArray(resp)) return { items: resp, total: resp.length, end: true };
  if (!resp || typeof resp !== 'object') return { items: [], total: 0, end: true };
  const items = Array.isArray(resp.objects) ? resp.objects : (Array.isArray(resp.items) ? resp.items : []);
  const total = Number(resp.totalRecords ?? items.length) || 0;
  const end = resp.endOfResults !== undefined ? !!resp.endOfResults : true;
  return { items, total, end };
}

// Parse a snapshot column (BeforeJson / AfterJson) for display; strings that are not JSON are shown as-is.
export function parseSnapshot(value) {
  if (value === null || value === undefined || value === '') return null;
  if (typeof value !== 'string') return value;
  try {
    return JSON.parse(value);
  } catch {
    return value;
  }
}

// The names and counts of a Merge edit (M3): beforeJson { source, sourceEdges, target }, afterJson { target,
// movedEdgeIds, consolidatedEdgeIds, droppedEdgeIds }. Null for any other operation. Names fall back to the
// canonical name, then the id; snapshots that do not parse leave them ''.
export function mergeSummary(edit) {
  if (!edit || edit.operation !== 'Merge') return null;
  const before = parseSnapshot(edit.beforeJson);
  const after = parseSnapshot(edit.afterJson);
  const b = before && typeof before === 'object' ? before : {};
  const a = after && typeof after === 'object' ? after : {};
  const nameOf = (n) => (n && typeof n === 'object' ? String(n.name || n.canonicalName || n.id || '') : '');
  const count = (v) => (Array.isArray(v) ? v.length : 0);
  return {
    source: nameOf(b.source),
    target: nameOf(a.target) || nameOf(b.target) || String(edit.entityId || ''),
    moved: count(a.movedEdgeIds),
    consolidated: count(a.consolidatedEdgeIds),
    dropped: count(a.droppedEdgeIds)
  };
}

export function formatUtc(value) {
  if (!value) return '—';
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return String(value);
  return d.toLocaleString();
}

// True for a LiteGraph GUID or a Pneuma prefixed id (job_…, usr_…, gedit_…), the values shown with a copy control.
const GUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const PRETTY_ID_PATTERN = /^[a-z]{2,10}_[a-z0-9]{6,}_[A-Za-z0-9]{8,}$/;
export function looksLikeId(value) {
  if (typeof value !== 'string') return false;
  const v = value.trim();
  return GUID_PATTERN.test(v) || PRETTY_ID_PATTERN.test(v);
}

export function shortId(id, len = 14) {
  const s = String(id || '');
  return s.length > len ? `${s.slice(0, len)}…` : s;
}

// ---------------------------------------------------------------- valid time (temporal facts)

// A partial date: YYYY, YYYY-MM, or YYYY-MM-DD.
export const PARTIAL_DATE_PATTERN = /^\d{4}(-\d{2}(-\d{2})?)?$/;

function daysInMonth(year, month) {
  return new Date(Date.UTC(year, month, 0)).getUTCDate();
}

// True when the text is a partial date with a real month and day (2024-02-30 is not).
export function isValidPartialDate(value) {
  const s = String(value ?? '').trim();
  if (!PARTIAL_DATE_PATTERN.test(s)) return false;
  const [y, m, d] = s.split('-').map(Number);
  if (m === undefined) return true;
  if (m < 1 || m > 12) return false;
  if (d === undefined) return true;
  return d >= 1 && d <= daysInMonth(y, m);
}

function pad2(n) {
  return String(n).padStart(2, '0');
}

// The first day a partial date covers, as YYYY-MM-DD (1939 -> 1939-01-01); null when not a valid partial date.
export function periodStart(value) {
  if (!isValidPartialDate(value)) return null;
  const [y, m = 1, d = 1] = String(value).trim().split('-').map(Number);
  return `${String(y).padStart(4, '0')}-${pad2(m)}-${pad2(d)}`;
}

// The last day a partial date covers, as YYYY-MM-DD (1939 -> 1939-12-31, 1940-02 -> 1940-02-29).
export function periodEnd(value) {
  if (!isValidPartialDate(value)) return null;
  const parts = String(value).trim().split('-').map(Number);
  const y = parts[0];
  const m = parts[1] ?? 12;
  const d = parts[2] ?? daysInMonth(y, m);
  return `${String(y).padStart(4, '0')}-${pad2(m)}-${pad2(d)}`;
}

// True unless both bounds are valid partial dates and the valid-from period starts after the valid-to period
// ends (from 1939 to 1939 is fine; from 1940 to 1939 is not).
export function isValidRange(validFrom, validTo) {
  const start = periodStart(validFrom);
  const end = periodEnd(validTo);
  if (!start || !end) return true;
  return start <= end;
}

// A tag's value by key, matched case-insensitively; '' when absent.
export function tagValue(tags, key) {
  if (!tags) return '';
  if (tags[key] !== undefined && tags[key] !== null) return String(tags[key]).trim();
  const lower = key.toLowerCase();
  for (const [k, v] of Object.entries(tags)) {
    if (k.toLowerCase() === lower && v !== undefined && v !== null) return String(v).trim();
  }
  return '';
}

// A relationship with a valid-to date has ended (closed, historical).
export function isClosed(tags) {
  return tagValue(tags, 'validTo') !== '';
}

// The valid period of a relationship for display: "1914–1939", "from 1920", "until 1939", or '' when undated.
// `t` (i18next) words the open-ended forms; without it they are English.
export function formatPeriod(tags, t = null) {
  const from = tagValue(tags, 'validFrom');
  const to = tagValue(tags, 'validTo');
  if (from && to) return from === to ? from : `${from}–${to}`;
  if (from) return t ? t('graph.periodFrom', { date: from }) : `from ${from}`;
  if (to) return t ? t('graph.periodUntil', { date: to }) : `until ${to}`;
  return '';
}

// An edge's canvas label: its type, with its valid period when it has one ("HEADED_BY (1914–1939)").
export function edgeLabel(edge, t = null) {
  const period = formatPeriod(edge?.tags, t);
  const type = edge?.edgeType || '';
  return period ? `${type} (${period})` : type;
}
