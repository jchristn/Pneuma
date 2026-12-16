import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import GraphPopover from './GraphPopover';
import GraphIcon from './GraphIcon';

const DEPTHS = [1, 2, 3, 4, 5, 6];

/**
 * The toolbar's shortest-path popover: the two ends (set from a node's details or the two-node selection bar),
 * the maximum depth, and Find / Clear. The button shows when a path is highlighted.
 */
function GraphPathMenu({ path, open, onOpenChange, onFocusNode, onClearPathEnd, onFindPath, onClearPath, pathDepth, onPathDepth, findingPath }) {
  const { t } = useTranslation();
  const { btn } = useGraphKit();
  const small = `${btn.small} `;
  const shown = path.nodeIds.size > 0;
  const hasEnds = !!(path.from || path.to);

  const end = (which) => {
    const n = path[which];
    return (
      <div className="gx-path-end">
        <span className="gx-path-end-label">{which === 'from' ? t('graph.pathFrom') : t('graph.pathTo')}</span>
        {n ? (
          <>
            <button type="button" className="gx-link-btn gx-path-end-name" onClick={() => onFocusNode(n.id)} title={n.name}>{n.name || n.id}</button>
            <button type="button" className="gx-icon-btn" onClick={() => onClearPathEnd(which)} aria-label={t('graph.clearPathEnd')} title={t('graph.clearPathEnd')}>
              <GraphIcon name="close" size={14} />
            </button>
          </>
        ) : (
          <span className="gx-hint">{t('graph.pathPickHint')}</span>
        )}
      </div>
    );
  };

  return (
    <GraphPopover
      label={t('graph.shortestPath')}
      open={open}
      onOpenChange={onOpenChange}
      panelClassName="gx-path-panel"
      renderTrigger={(props) => (
        <button {...props} className={`gx-tool-btn${shown || hasEnds ? ' gx-tool-btn-active' : ''}`} title={t('graph.shortestPath')} aria-label={t('graph.shortestPath')}>
          <GraphIcon name="path" />
          <span className="gx-tool-label">{t('graph.pathButton')}</span>
          {shown && <span className="gx-count-badge">{path.edgeIds.size}</span>}
        </button>
      )}
    >
      <h4 className="gx-popover-title">{t('graph.shortestPath')}</h4>
      {end('from')}
      {end('to')}
      <div className="gx-path-controls">
        <label className="gx-inline-field">
          <span>{t('graph.maxDepth')}</span>
          <select className="gx-control" value={pathDepth} onChange={(e) => onPathDepth(Number(e.target.value))}>
            {DEPTHS.map((d) => <option key={d} value={d}>{d}</option>)}
          </select>
        </label>
        <span className="gx-spacer" />
        {(shown || path.message) && (
          <button type="button" className={small + btn.secondary} onClick={onClearPath}>{t('graph.clear')}</button>
        )}
        <button type="button" className={small + btn.primary} onClick={onFindPath} disabled={!path.from || !path.to || findingPath}>
          {findingPath ? t('graph.loading') : t('graph.findPath')}
        </button>
      </div>
      {path.message && <div className={path.found ? 'gx-hint' : 'gx-warn'} role="status">{path.message}</div>}
    </GraphPopover>
  );
}

export default GraphPathMenu;
