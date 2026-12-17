import { describe, it, expect } from 'vitest';
import { emptyEdge, formToMapping, mappingToForm, usesMapping } from './sqlMapping';

describe('SQL graph mapping form', () => {
  it('round-trips a mapping', () => {
    const mapping = {
      nodeType: 'Person', nameColumn: 'name', keySpace: null,
      properties: [{ column: 'title', name: 'jobTitle' }, { column: 'email', name: null }],
      edges: [{ edgeType: 'WORKS_FOR', targetNodeType: 'Organization', targetKeyColumn: 'dept', targetNameColumn: null, targetKeySpace: null, incoming: true, validFromColumn: 'started', validToColumn: null }],
      textColumns: ['bio', 'notes']
    };
    expect(formToMapping(mappingToForm(mapping))).toEqual(mapping);
  });

  it('drops blank rows and keeps partly filled ones for the server to judge', () => {
    const form = mappingToForm(null);
    form.properties = [{ column: ' ', name: '' }, { column: '', name: 'x' }];
    form.edges = [emptyEdge(), { ...emptyEdge(), edgeType: 'ABOUT' }];
    form.textColumns = '\n bio \n\n';
    const mapping = formToMapping(form);
    expect(mapping.properties).toEqual([{ column: '', name: 'x' }]);
    expect(mapping.edges).toHaveLength(1);
    expect(mapping.textColumns).toEqual(['bio']);
  });

  it('applies only to SQL plans in Mapping mode', () => {
    expect(usesMapping('Sql', { mode: 'Mapping' })).toBe(true);
    expect(usesMapping('Sql', { mode: 'Document' })).toBe(false);
    expect(usesMapping('Web', { mode: 'Mapping' })).toBe(false);
  });
});
