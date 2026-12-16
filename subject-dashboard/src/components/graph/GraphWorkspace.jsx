import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import GraphExplorer from './GraphExplorer';
import GraphHistory from './GraphHistory';
import GraphResolutions from './GraphResolutions';
import GraphSuppressions from './GraphSuppressions';
import ProvenanceVerify from './ProvenanceVerify';
import './Graph.css';

const TABS = ['explorer', 'history', 'suppressions', 'resolution', 'verify'];

/**
 * A subject's graph workspace: one compact toolbar (the host's `toolbarStart`, typically the subject picker;
 * the view tabs; and, on the explorer tab, the explorer's search, filter, path, date, and New node controls,
 * which it portals into the toolbar's slot), then the active tab filling the rest of the height. The explorer
 * stays mounted while another tab is shown so the canvas is kept.
 */
function GraphWorkspace({ subjectId, toolbarStart = null }) {
  const { t } = useTranslation();
  const [tab, setTab] = useState('explorer');
  const [historyEntity, setHistoryEntity] = useState('');
  const [changeSignal, setChangeSignal] = useState(0);
  const [staleSignal, setStaleSignal] = useState(0);
  const [slot, setSlot] = useState(null);

  const showHistory = (entityId) => {
    setHistoryEntity(entityId || '');
    setTab('history');
  };

  const onTabKeyDown = (e) => {
    if (e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') return;
    const at = TABS.indexOf(tab);
    const next = TABS[(at + (e.key === 'ArrowRight' ? 1 : TABS.length - 1)) % TABS.length];
    setTab(next);
    e.currentTarget.querySelector(`[data-tab="${next}"]`)?.focus();
    e.preventDefault();
  };

  return (
    <div className="gx-root gx-workspace">
      <div className="gx-toolbar">
        {toolbarStart && <div className="gx-toolbar-start">{toolbarStart}</div>}
        <div className="gx-segmented" role="tablist" aria-label={t('graph.title')} onKeyDown={onTabKeyDown}>
          {TABS.map((key) => (
            <button
              key={key}
              type="button"
              role="tab"
              data-tab={key}
              id={`gx-tab-${key}`}
              aria-selected={tab === key}
              aria-controls={`gx-panel-${key}`}
              tabIndex={tab === key ? 0 : -1}
              className={tab === key ? 'gx-segment-active' : ''}
              onClick={() => setTab(key)}
            >
              {t(`graph.tab.${key}`)}
            </button>
          ))}
        </div>
        <div ref={setSlot} className="gx-toolbar-slot" hidden={tab !== 'explorer'} />
      </div>
      <div className="gx-tab-panel gx-tab-panel-explorer" id="gx-panel-explorer" role="tabpanel" aria-labelledby="gx-tab-explorer" hidden={tab !== 'explorer'}>
        <GraphExplorer
          subjectId={subjectId}
          active={tab === 'explorer'}
          toolbarSlot={slot}
          staleSignal={staleSignal}
          onShowHistory={showHistory}
          onGraphChanged={() => setChangeSignal((n) => n + 1)}
        />
      </div>
      {tab !== 'explorer' && (
        <div className="gx-tab-panel gx-tab-panel-scroll" id={`gx-panel-${tab}`} role="tabpanel" aria-labelledby={`gx-tab-${tab}`}>
          {tab === 'history' && (
            <GraphHistory
              subjectId={subjectId}
              entityId={historyEntity}
              onEntityIdChange={setHistoryEntity}
              refreshSignal={changeSignal}
              onReverted={() => { setStaleSignal((n) => n + 1); setChangeSignal((n) => n + 1); }}
            />
          )}
          {tab === 'suppressions' && (
            <GraphSuppressions subjectId={subjectId} refreshSignal={changeSignal} onLifted={() => setChangeSignal((n) => n + 1)} />
          )}
          {tab === 'resolution' && (
            <GraphResolutions
              subjectId={subjectId}
              refreshSignal={changeSignal}
              onChanged={(action) => { if (action === 'merge') setStaleSignal((n) => n + 1); setChangeSignal((n) => n + 1); }}
            />
          )}
          {tab === 'verify' && <ProvenanceVerify subjectId={subjectId} />}
        </div>
      )}
    </div>
  );
}

export default GraphWorkspace;
