import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import GraphConfirm from './GraphConfirm';
import GraphPager from './GraphPager';
import { enumeration, errorText, formatUtc, mergeSummary, parseSnapshot, shortId } from './graphUtils';

const OP_TONES = { Create: 'success', Update: 'info', Delete: 'danger', Merge: 'warning' };

// The entity cell: a merge names both nodes ("Merged A into B"); other edits show the entity id.
function EntityCell({ edit }) {
  const { t } = useTranslation();
  const merge = mergeSummary(edit);
  if (merge) {
    return <span title={edit.entityId}>{t('graph.mergedEdit', { source: merge.source || '?', target: merge.target || '?' })}</span>;
  }
  return <code title={edit.entityId}>{shortId(edit.entityId, 18)}</code>;
}

// One edit: before and after snapshots, and Revert while it is the latest unreverted edit (D4; 409 otherwise).
function EditDetailModal({ edit, onClose, onReverted }) {
  const { t } = useTranslation();
  const { apiClient, Modal, JsonBlock, Pill, btn } = useGraphKit();
  const [confirming, setConfirming] = useState(false);
  const [reason, setReason] = useState('');
  const before = parseSnapshot(edit.beforeJson);
  const after = parseSnapshot(edit.afterJson);
  const reverted = !!edit.revertedByEditId;
  const merge = mergeSummary(edit);

  return (
    <>
      <Modal
        title={t('graph.editDetailTitle')}
        size="xl"
        onClose={onClose}
        footer={(
          <>
            <button type="button" className={btn.secondary} onClick={onClose}>{t('graph.close')}</button>
            <button type="button" className={btn.danger} onClick={() => setConfirming(true)} disabled={reverted} title={reverted ? t('graph.alreadyReverted') : t('graph.revertTip')}>
              {t('graph.revert')}
            </button>
          </>
        )}
      >
        <div className="gx-root">
          <dl className="gx-kv gx-kv-wide">
            <div className="gx-kv-row"><dt>{t('graph.id')}</dt><dd><code>{edit.id}</code></dd></div>
            <div className="gx-kv-row"><dt>{t('graph.operation')}</dt><dd><Pill label={edit.operation} tone={OP_TONES[edit.operation] || 'neutral'} /></dd></div>
            <div className="gx-kv-row"><dt>{t('graph.entity')}</dt><dd>{edit.entityKind} <code>{edit.entityId}</code></dd></div>
            {merge && (
              <div className="gx-kv-row">
                <dt>{t('graph.mergeSummary')}</dt>
                <dd>
                  {t('graph.mergedEdit', { source: merge.source || '?', target: merge.target || '?' })}
                  {' · '}
                  {t('graph.mergeCounts', { moved: merge.moved, consolidated: merge.consolidated, dropped: merge.dropped })}
                </dd>
              </div>
            )}
            <div className="gx-kv-row"><dt>{t('graph.user')}</dt><dd>{edit.userId || '—'}</dd></div>
            <div className="gx-kv-row"><dt>{t('graph.when')}</dt><dd>{formatUtc(edit.createdUtc)}</dd></div>
            <div className="gx-kv-row"><dt>{t('graph.reason')}</dt><dd>{edit.reason || '—'}</dd></div>
            {edit.revertsEditId && <div className="gx-kv-row"><dt>{t('graph.reverts')}</dt><dd><code>{edit.revertsEditId}</code></dd></div>}
            {edit.revertedByEditId && <div className="gx-kv-row"><dt>{t('graph.revertedBy')}</dt><dd><code>{edit.revertedByEditId}</code></dd></div>}
          </dl>
          <div className="gx-snapshots">
            <div className="gx-snapshot">
              <div className="gx-subtle-heading">{t('graph.before')}</div>
              {before === null ? <div className="gx-hint">{t('graph.noSnapshot')}</div> : <JsonBlock value={before} label={t('graph.before')} />}
            </div>
            <div className="gx-snapshot">
              <div className="gx-subtle-heading">{t('graph.after')}</div>
              {after === null ? <div className="gx-hint">{t('graph.noSnapshot')}</div> : <JsonBlock value={after} label={t('graph.after')} />}
            </div>
          </div>
        </div>
      </Modal>
      {confirming && (
        <GraphConfirm
          title={t('graph.revertTitle')}
          message={t(`graph.revertMessage${edit.operation}`, { defaultValue: t('graph.revertMessageUpdate') })}
          confirmLabel={t('graph.revert')}
          onConfirm={async () => {
            await apiClient.revertGraphEdit(edit.id, reason.trim() || null);
            onReverted();
          }}
          onClose={() => setConfirming(false)}
        >
          <div className="gx-field">
            <label htmlFor="gx-revert-reason">{t('graph.reason')}</label>
            <input id="gx-revert-reason" value={reason} onChange={(e) => setReason(e.target.value)} placeholder={t('graph.reasonPlaceholder')} />
          </div>
        </GraphConfirm>
      )}
    </>
  );
}

/**
 * The subject's graph edit history (GET /v1.0/subjects/{id}/graph/edits), newest first, paged by the server,
 * optionally filtered to one entity.
 */
function GraphHistory({ subjectId, entityId, onEntityIdChange, refreshSignal, onReverted }) {
  const { t } = useTranslation();
  const { apiClient, Table, Pill } = useGraphKit();
  const [skip, setSkip] = useState(0);
  const [pageSize, setPageSize] = useState(25);
  const [page, setPage] = useState({ items: [], total: 0, end: true });
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [detail, setDetail] = useState(null);
  const [filterText, setFilterText] = useState(entityId || '');

  useEffect(() => { setFilterText(entityId || ''); setSkip(0); }, [entityId]);

  const load = useCallback(async () => {
    if (!subjectId) return;
    setLoading(true);
    setError('');
    try {
      setPage(enumeration(await apiClient.listGraphEdits(subjectId, { skip, maxResults: pageSize, entityId: entityId || null })));
    } catch (err) {
      setError(errorText(err, t('graph.loadFailed')));
      setPage({ items: [], total: 0, end: true });
    } finally {
      setLoading(false);
    }
  }, [apiClient, subjectId, skip, pageSize, entityId, t]);

  useEffect(() => { load(); }, [load, refreshSignal]);

  const columns = [
    { key: 'createdUtc', label: t('graph.when'), render: (r) => formatUtc(r.createdUtc) },
    { key: 'operation', label: t('graph.operation'), render: (r) => <Pill label={r.operation} tone={OP_TONES[r.operation] || 'neutral'} /> },
    { key: 'entityKind', label: t('graph.kind') },
    { key: 'entityId', label: t('graph.entity'), render: (r) => <EntityCell edit={r} /> },
    { key: 'reason', label: t('graph.reason'), sortable: false, render: (r) => r.reason || '—' },
    { key: 'userId', label: t('graph.user'), render: (r) => r.userId || '—' },
    {
      key: 'state',
      label: t('graph.state'),
      sortable: false,
      render: (r) => {
        if (r.revertedByEditId) return <Pill label={t('graph.stateReverted')} tone="neutral" />;
        if (r.revertsEditId) return <Pill label={t('graph.stateRevert')} tone="warning" />;
        return '—';
      }
    }
  ];

  const applyFilter = (e) => {
    e.preventDefault();
    onEntityIdChange(filterText.trim());
  };

  return (
    <div className="gx-root gx-tab-body">
      <form className="gx-filter-row" onSubmit={applyFilter}>
        <div className="gx-field">
          <label htmlFor="gx-history-entity">{t('graph.entityFilter')}</label>
          <input id="gx-history-entity" value={filterText} onChange={(e) => setFilterText(e.target.value)} placeholder={t('graph.entityFilterPlaceholder')} />
        </div>
        <button type="submit" className="gx-link-btn">{t('graph.apply')}</button>
        {entityId && <button type="button" className="gx-link-btn" onClick={() => onEntityIdChange('')}>{t('graph.clear')}</button>}
      </form>
      {error && <div className="gx-error" role="alert">{error}</div>}
      <GraphPager skip={skip} pageSize={pageSize} total={page.total} end={page.end} count={page.items.length} loading={loading}
        onSkip={setSkip} onPageSize={(n) => { setPageSize(n); setSkip(0); }} onRefresh={load} />
      <Table columns={columns} data={page.items} loading={loading} onRowClick={(r) => setDetail(r)} emptyMessage={t('graph.noEdits')} tableId="graph-edits" />
      {detail && (
        <EditDetailModal
          edit={detail}
          onClose={() => setDetail(null)}
          onReverted={() => { setDetail(null); load(); onReverted?.(); }}
        />
      )}
    </div>
  );
}

export default GraphHistory;
