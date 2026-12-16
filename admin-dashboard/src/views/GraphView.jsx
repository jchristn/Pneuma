import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useAuth } from '../context/AuthContext';
import { normalizeList } from '../utils/api';
import Modal from '../components/Modal';
import CopyableId from '../components/CopyableId';
import DataTable from '../components/DataTable';
import { JsonBlock } from '../components/JsonViewer';
import StatusPill from '../components/StatusPill';
import ErrorBanner from '../components/ErrorBanner';
import { GraphKitContext } from '../components/graph/GraphKitContext';
import { errorText } from '../components/graph/graphUtils';
import GraphWorkspace from '../components/graph/GraphWorkspace';

// Adapters from this dashboard's shared components to the surface components/graph expects (see GraphKitContext.js).
const MODAL_SIZES = { sm: 'sm', md: '', lg: 'lg', xl: 'xl', full: 'full' };

function KitModal({ title, ariaLabel, size = 'md', onClose, footer, children }) {
  return <Modal title={title} ariaLabel={ariaLabel} size={MODAL_SIZES[size] ?? ''} onClose={onClose} footer={footer}>{children}</Modal>;
}

function KitTable({ columns, data, loading = false, onRowClick = null, emptyMessage = '', tableId = null }) {
  const mapped = columns.map((c) => ({
    key: c.key,
    label: c.label,
    sortable: c.sortable !== false,
    defaultHidden: c.defaultHidden,
    render: c.render
  }));
  return <DataTable columns={mapped} data={data} loading={loading} onRowClick={onRowClick} emptyMessage={emptyMessage} tableId={tableId} />;
}

function KitJson({ value, label }) {
  return <JsonBlock value={value} copyLabel={label} />;
}

function KitPill({ label, tone = 'neutral' }) {
  return <StatusPill label={label} tone={tone} />;
}

const BUTTONS = { primary: 'button-primary', secondary: 'button-secondary', danger: 'button-danger', small: 'gx-btn-sm' };

// A subject's knowledge graph: explorer and editor, edit history, suppressions, and source verification. Canvas
// first: no page header; the subject picker leads the workspace's single toolbar (the title stays for screen
// readers).
function GraphView() {
  const { t } = useTranslation();
  const { apiClient } = useAuth();
  const [searchParams, setSearchParams] = useSearchParams();
  const [subjects, setSubjects] = useState([]);
  const [loaded, setLoaded] = useState(false);
  const [error, setError] = useState('');
  const subjectId = searchParams.get('subject') || '';

  useEffect(() => {
    let cancelled = false;
    apiClient.list('subjects', { maxResults: 1000 })
      .then((r) => { if (!cancelled) setSubjects(normalizeList(r).items); })
      .catch((err) => { if (!cancelled) setError(errorText(err, t('graph.loadFailed'))); })
      .finally(() => { if (!cancelled) setLoaded(true); });
    return () => { cancelled = true; };
  }, [apiClient, t]);

  // Default to the first subject so the explorer opens ready to search.
  useEffect(() => {
    if (!subjectId && subjects.length > 0) {
      setSearchParams((prev) => { const next = new URLSearchParams(prev); next.set('subject', subjects[0].id); return next; }, { replace: true });
    }
  }, [subjectId, subjects, setSearchParams]);

  const kit = useMemo(() => ({
    apiClient,
    Modal: KitModal,
    Table: KitTable,
    JsonBlock: KitJson,
    Pill: KitPill,
    CopyId: CopyableId,
    btn: BUTTONS
  }), [apiClient]);

  const chooseSubject = (id) => {
    setSearchParams((prev) => { const next = new URLSearchParams(prev); next.set('subject', id); return next; });
  };

  const picker = (
    <select
      id="graph-subject"
      className="gx-subject-select"
      aria-label={t('graph.subject')}
      title={t('graph.subject')}
      value={subjectId}
      onChange={(e) => chooseSubject(e.target.value)}
      disabled={subjects.length === 0}
    >
      {!subjectId && <option value="">{t('graph.selectSubject')}</option>}
      {subjects.map((s) => <option key={s.id} value={s.id}>{s.displayName || s.name || s.id}</option>)}
    </select>
  );

  return (
    <div className="gx-view">
      <h1 className="gx-sr-only">{t('graph.title')}</h1>
      <ErrorBanner message={error} onDismiss={() => setError('')} />
      {loaded && subjects.length === 0 && !error && <p className="field-hint">{t('graph.noSubjects')}</p>}
      {subjectId && (
        <GraphKitContext.Provider value={kit}>
          <GraphWorkspace key={subjectId} subjectId={subjectId} toolbarStart={picker} />
        </GraphKitContext.Provider>
      )}
    </div>
  );
}

export default GraphView;
