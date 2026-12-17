// A SQL plan's graph mapping (columns to a node, its properties, and its relationships) as form state and back.

const EDGE_FIELDS = ['edgeType', 'targetNodeType', 'targetKeyColumn', 'targetNameColumn', 'targetKeySpace', 'validFromColumn', 'validToColumn'];

const text = (value) => String(value ?? '').trim();

export function usesMapping(type, values) {
  return type === 'Sql' && values?.mode === 'Mapping';
}

export function emptyEdge() {
  return { ...Object.fromEntries(EDGE_FIELDS.map((f) => [f, ''])), incoming: false };
}

export function mappingToForm(mapping) {
  return {
    nodeType: mapping?.nodeType || '',
    nameColumn: mapping?.nameColumn || '',
    keySpace: mapping?.keySpace || '',
    properties: (mapping?.properties || []).map((p) => ({ column: p.column || '', name: p.name || '' })),
    edges: (mapping?.edges || []).map((e) => ({ ...Object.fromEntries(EDGE_FIELDS.map((f) => [f, e[f] || ''])), incoming: !!e.incoming })),
    textColumns: (mapping?.textColumns || []).join('\n')
  };
}

// Rows left entirely blank are dropped; a partly filled row is sent so the server can say what it lacks.
export function formToMapping(form) {
  return {
    nodeType: text(form.nodeType),
    nameColumn: text(form.nameColumn),
    keySpace: text(form.keySpace) || null,
    properties: form.properties.filter((p) => text(p.column) || text(p.name)).map((p) => ({ column: text(p.column), name: text(p.name) || null })),
    edges: form.edges.filter((e) => EDGE_FIELDS.some((f) => text(e[f]))).map((e) => ({
      edgeType: text(e.edgeType),
      targetNodeType: text(e.targetNodeType),
      targetKeyColumn: text(e.targetKeyColumn) || null,
      targetNameColumn: text(e.targetNameColumn) || null,
      targetKeySpace: text(e.targetKeySpace) || null,
      incoming: !!e.incoming,
      validFromColumn: text(e.validFromColumn) || null,
      validToColumn: text(e.validToColumn) || null
    })),
    textColumns: String(form.textColumns || '').split('\n').map((s) => s.trim()).filter(Boolean)
  };
}
