import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import GraphConfirm from './GraphConfirm';
import GraphPager from './GraphPager';
import { enumeration, errorText, formatUtc, shortId } from './graphUtils';

function describe(s, t) {
  if (s.entityKind === 'Edge') {
    return t('graph.suppressedEdge', { from: shortId(s.fromNodeId, 12), type: s.edgeType || '?', to: shortId(s.toNodeId, 12) });
  }
  return t('graph.suppressedNode', { type: s.nodeType || '?', name: s.canonicalName || '?' });
}

/**
 * The subject's suppressions (GET /v1.0/subjects/{id}/graph/suppressions): facts ingestion will not re-create
 * (D2). Lifting one (DELETE /v1.0/graph/suppressions/{id}) lets the next ingestion bring it back.
 */
function GraphSuppressions({ subjectId, refreshSignal, onLifted }) {
  const { t } = useTranslation();
  const { apiClient, Table, Pill, btn } = useGraphKit();
  const [skip, setSkip] = useState(0);
  const [pageSize, setPageSize] = useState(25);
  const [page, setPage] = useState({ items: [], total: 0, end: true });
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [lifting, setLifting] = useState(null);

  const load = useCallback(async () => {
    if (!subjectId) return;
    setLoading(true);
    setError('');
    try {
      setPage(enumeration(await apiClient.listGraphSuppressions(subjectId, { skip, maxResults: pageSize })));
    } catch (err) {
      setError(errorText(err, t('graph.loadFailed')));
      setPage({ items: [], total: 0, end: true });
    } finally {
      setLoading(false);
    }
  }, [apiClient, subjectId, skip, pageSize, t]);

  useEffect(() => { load(); }, [load, refreshSignal]);

  const columns = [
    { key: 'entityKind', label: t('graph.kind'), render: (r) => <Pill label={r.entityKind} tone={r.entityKind === 'Edge' ? 'info' : 'neutral'} /> },
    { key: 'what', label: t('graph.suppressedWhat'), sortable: false, render: (r) => describe(r, t) },
    { key: 'createdUtc', label: t('graph.when'), render: (r) => formatUtc(r.createdUtc) },
    { key: 'createdByUserId', label: t('graph.user'), render: (r) => r.createdByUserId || '—' },
    { key: 'editId', label: t('graph.edit'), render: (r) => (r.editId ? <code title={r.editId}>{shortId(r.editId, 16)}</code> : '—') },
    {
      key: '_actions',
      label: '',
      sortable: false,
      render: (r) => (
        <button type="button" className={`${btn.small} ${btn.secondary}`} onClick={(e) => { e.stopPropagation(); setLifting(r); }}>{t('graph.lift')}</button>
      )
    }
  ];

  return (
    <div className="gx-root gx-tab-body">
      <p className="gx-hint">{t('graph.suppressionsIntro')}</p>
      {error && <div className="gx-error" role="alert">{error}</div>}
      <GraphPager skip={skip} pageSize={pageSize} total={page.total} end={page.end} count={page.items.length} loading={loading}
        onSkip={setSkip} onPageSize={(n) => { setPageSize(n); setSkip(0); }} onRefresh={load} />
      <Table columns={columns} data={page.items} loading={loading} emptyMessage={t('graph.noSuppressions')} tableId="graph-suppressions" />
      {lifting && (
        <GraphConfirm
          title={t('graph.liftTitle')}
          message={t('graph.liftMessage', { what: describe(lifting, t) })}
          confirmLabel={t('graph.lift')}
          danger={false}
          onConfirm={async () => {
            await apiClient.liftGraphSuppression(lifting.id);
            await load();
            onLifted?.();
          }}
          onClose={() => setLifting(null)}
        />
      )}
    </div>
  );
}

export default GraphSuppressions;
