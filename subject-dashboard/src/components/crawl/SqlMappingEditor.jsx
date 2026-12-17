import { useTranslation } from 'react-i18next';
import { emptyEdge } from './sqlMapping';

function MappingInput({ id, name, value, onChange, required = false }) {
  const { t } = useTranslation();
  return (
    <div className="form-group">
      <label htmlFor={id} className="has-tip" title={t(`crawl.mapping.${name}Tip`)}>{t(`crawl.mapping.${name}`)}{required ? ' *' : ''}</label>
      <input id={id} type="text" value={value} spellCheck={false} onChange={(e) => onChange(e.target.value)} />
    </div>
  );
}

// Edits how a SQL row becomes a node, its properties, and its relationships. The server checks the names against
// the subject's ontology when the plan is tested or saved.
function SqlMappingEditor({ value, onChange }) {
  const { t } = useTranslation();
  const set = (patch) => onChange({ ...value, ...patch });
  const setRow = (list, index, patch) => set({ [list]: value[list].map((row, i) => (i === index ? { ...row, ...patch } : row)) });
  const removeRow = (list, index) => set({ [list]: value[list].filter((_, i) => i !== index) });

  return (
    <div className="field-full sql-mapping">
      <div className="form-section-heading">{t('crawl.mapping.title')}</div>
      <small className="field-hint">{t('crawl.mapping.hint')}</small>
      <div className="sql-mapping-grid">
        <MappingInput id="crawl-map-node" name="nodeType" value={value.nodeType} onChange={(v) => set({ nodeType: v })} required />
        <MappingInput id="crawl-map-name" name="nameColumn" value={value.nameColumn} onChange={(v) => set({ nameColumn: v })} required />
        <MappingInput id="crawl-map-space" name="keySpace" value={value.keySpace} onChange={(v) => set({ keySpace: v })} />
      </div>

      <div className="sql-mapping-title">{t('crawl.mapping.properties')}</div>
      {value.properties.map((property, i) => (
        <div key={i} className="sql-mapping-row" role="group" aria-label={`${t('crawl.mapping.property')} ${i + 1}`}>
          <div className="sql-mapping-grid">
            <MappingInput id={`crawl-map-p${i}-column`} name="column" value={property.column} onChange={(v) => setRow('properties', i, { column: v })} required />
            <MappingInput id={`crawl-map-p${i}-name`} name="propertyName" value={property.name} onChange={(v) => setRow('properties', i, { name: v })} />
          </div>
          <button type="button" className="btn btn-secondary" onClick={() => removeRow('properties', i)}>{t('crawl.mapping.remove')}</button>
        </div>
      ))}
      <button type="button" className="btn btn-secondary" onClick={() => set({ properties: [...value.properties, { column: '', name: '' }] })}>{t('crawl.mapping.addProperty')}</button>

      <div className="sql-mapping-title">{t('crawl.mapping.edges')}</div>
      {value.edges.map((edge, i) => (
        <div key={i} className="sql-mapping-row" role="group" aria-label={`${t('crawl.mapping.edge')} ${i + 1}`}>
          <div className="sql-mapping-grid">
            {['edgeType', 'targetNodeType', 'targetKeyColumn', 'targetNameColumn', 'validFromColumn', 'validToColumn', 'targetKeySpace'].map((name) => (
              <MappingInput key={name} id={`crawl-map-e${i}-${name}`} name={name} value={edge[name]} onChange={(v) => setRow('edges', i, { [name]: v })}
                required={name === 'edgeType' || name === 'targetNodeType'} />
            ))}
            <label className="checkbox-field" title={t('crawl.mapping.incomingTip')}>
              <input type="checkbox" checked={edge.incoming} onChange={(e) => setRow('edges', i, { incoming: e.target.checked })} />
              <span>{t('crawl.mapping.incoming')}</span>
            </label>
          </div>
          <button type="button" className="btn btn-secondary" onClick={() => removeRow('edges', i)}>{t('crawl.mapping.remove')}</button>
        </div>
      ))}
      <button type="button" className="btn btn-secondary" onClick={() => set({ edges: [...value.edges, emptyEdge()] })}>{t('crawl.mapping.addEdge')}</button>

      <div className="form-group">
        <label htmlFor="crawl-map-text" className="has-tip" title={t('crawl.mapping.textColumnsTip')}>{t('crawl.mapping.textColumns')}</label>
        <textarea id="crawl-map-text" rows={2} value={value.textColumns} spellCheck={false} onChange={(e) => set({ textColumns: e.target.value })} placeholder={t('crawl.onePerLine')} />
      </div>
    </div>
  );
}

export default SqlMappingEditor;
