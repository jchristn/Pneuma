import { useTranslation } from 'react-i18next';
import GraphPopover from './GraphPopover';
import GraphIcon from './GraphIcon';
import { typeColor } from './graphUtils';

/**
 * The toolbar's Filters popover: which node and edge types the canvas shows, and whether system nodes (Source,
 * Cell, Chunk, CommunitySummary) are included. The button counts the active filters.
 */
function GraphFilterMenu({
  nodeTypes,
  typesTruncated,
  hiddenTypes,
  onToggleType,
  onSetHiddenTypes,
  edgeTypes,
  hiddenEdgeTypes,
  onToggleEdgeType,
  onSetHiddenEdgeTypes,
  includeSystem,
  onIncludeSystem
}) {
  const { t } = useTranslation();
  const active = hiddenTypes.size + hiddenEdgeTypes.size + (includeSystem ? 1 : 0);
  const typeNames = nodeTypes.map((nt) => nt.type);

  return (
    <GraphPopover
      label={t('graph.filters')}
      panelClassName="gx-filter-panel"
      renderTrigger={(props) => (
        <button {...props} className={`gx-tool-btn${active ? ' gx-tool-btn-active' : ''}`} title={t('graph.filtersTip')} aria-label={t('graph.filters')}>
          <GraphIcon name="filter" />
          <span className="gx-tool-label">{t('graph.filters')}</span>
          {active > 0 && <span className="gx-count-badge" aria-label={t('graph.activeFilters', { count: active })}>{active}</span>}
        </button>
      )}
    >
      <label className="gx-check gx-filter-system">
        <input type="checkbox" checked={includeSystem} onChange={(e) => onIncludeSystem(e.target.checked)} />
        <span>{t('graph.showSystem')}</span>
      </label>
      <p className="gx-hint">{t('graph.showSystemTip')}</p>
      <div className="gx-filter-columns">
        <section className="gx-filter-group">
          <div className="gx-section-head">
            <h4>{t('graph.nodeTypes')}</h4>
            {nodeTypes.length > 0 && (
              <span className="gx-section-tools">
                <button type="button" className="gx-link-btn" onClick={() => onSetHiddenTypes(new Set())}>{t('graph.all')}</button>
                <button type="button" className="gx-link-btn" onClick={() => onSetHiddenTypes(new Set(typeNames))}>{t('graph.none')}</button>
              </span>
            )}
          </div>
          {nodeTypes.length === 0 && <div className="gx-hint">{t('graph.noTypes')}</div>}
          <ul className="gx-filter-list">
            {nodeTypes.map((nt) => (
              <li key={nt.type}>
                <label className="gx-check">
                  <input type="checkbox" checked={!hiddenTypes.has(nt.type)} onChange={() => onToggleType(nt.type)} />
                  <span className="gx-dot" style={{ background: typeColor(nt.type) }} />
                  <span className="gx-filter-name">{nt.type}</span>
                  <span className="gx-count">{nt.count}</span>
                </label>
              </li>
            ))}
          </ul>
          {typesTruncated && <div className="gx-hint">{t('graph.typesTruncated')}</div>}
        </section>
        <section className="gx-filter-group">
          <div className="gx-section-head">
            <h4>{t('graph.edgeTypes')}</h4>
            {edgeTypes.length > 0 && (
              <span className="gx-section-tools">
                <button type="button" className="gx-link-btn" onClick={() => onSetHiddenEdgeTypes(new Set())}>{t('graph.all')}</button>
                <button type="button" className="gx-link-btn" onClick={() => onSetHiddenEdgeTypes(new Set(edgeTypes.map((et) => et.type)))}>{t('graph.none')}</button>
              </span>
            )}
          </div>
          {edgeTypes.length === 0 && <div className="gx-hint">{t('graph.noEdgeTypes')}</div>}
          <ul className="gx-filter-list">
            {edgeTypes.map((et) => (
              <li key={et.type}>
                <label className="gx-check">
                  <input type="checkbox" checked={!hiddenEdgeTypes.has(et.type)} onChange={() => onToggleEdgeType(et.type)} />
                  <span className="gx-filter-name">{et.type}</span>
                  <span className="gx-count">{et.count}</span>
                </label>
              </li>
            ))}
          </ul>
        </section>
      </div>
    </GraphPopover>
  );
}

export default GraphFilterMenu;
