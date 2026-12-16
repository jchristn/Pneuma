import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import GraphConfirm from './GraphConfirm';
import GraphPager from './GraphPager';
import { enumeration, errorText, formatUtc, typeColor } from './graphUtils';

// The decision filter: '' lists every decision.
const DECISIONS = ['Review', 'Merged', 'Distinct', ''];
const DECISION_TONES = { Review: 'warning', Merged: 'success', Distinct: 'neutral' };
const METHOD_TONES = { Alias: 'info', Similarity: 'info', Model: 'info', Manual: 'neutral' };

function formatScore(score) {
  const n = Number(score);
  return Number.isFinite(n) ? n.toFixed(2) : '—';
}

/**
 * The subject's entity-resolution records (GET /v1.0/subjects/{id}/entity-resolutions, Q1), newest first,
 * filtered by decision (the review queue by default). A pair waiting for review is merged (the node created for
 * the extracted name is merged into the matched node) or marked as not the same (it is not suggested again).
 * `onChanged` is called after a decision so the explorer can be told the graph changed.
 */
function GraphResolutions({ subjectId, refreshSignal, onChanged }) {
  const { t } = useTranslation();
  const { apiClient, Table, Pill, btn } = useGraphKit();
  const [decision, setDecision] = useState('Review');
  const [skip, setSkip] = useState(0);
  const [pageSize, setPageSize] = useState(25);
  const [page, setPage] = useState({ items: [], total: 0, end: true });
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [deciding, setDeciding] = useState(null); // { row, action: 'merge' | 'distinct' }
  const [reason, setReason] = useState('');

  const load = useCallback(async () => {
    if (!subjectId) return;
    setLoading(true);
    setError('');
    try {
      setPage(enumeration(await apiClient.listEntityResolutions(subjectId, { decision: decision || null, skip, maxResults: pageSize })));
    } catch (err) {
      setError(errorText(err, t('graph.loadFailed')));
      setPage({ items: [], total: 0, end: true });
    } finally {
      setLoading(false);
    }
  }, [apiClient, subjectId, decision, skip, pageSize, t]);

  useEffect(() => { load(); }, [load, refreshSignal]);

  const open = (row, action) => {
    setReason('');
    setDeciding({ row, action });
  };

  const small = `${btn.small} `;
  const columns = [
    {
      key: 'candidateName',
      label: t('graph.resolutionCandidate'),
      render: (r) => (
        <span className="gx-type-chip" title={r.nodeType}>
          <span className="gx-dot" style={{ background: typeColor(r.nodeType) }} />
          {r.candidateName || '—'}
        </span>
      )
    },
    { key: 'matchedNodeName', label: t('graph.resolutionMatched'), render: (r) => r.matchedNodeName || '—' },
    { key: 'score', label: t('graph.resolutionScore'), render: (r) => formatScore(r.score) },
    { key: 'method', label: t('graph.resolutionMethod'), render: (r) => <Pill label={t(`graph.resolutionMethodLabel.${r.method}`, { defaultValue: r.method || '—' })} tone={METHOD_TONES[r.method] || 'neutral'} /> },
    { key: 'decision', label: t('graph.resolutionDecision'), render: (r) => <Pill label={t(`graph.resolutionDecisionLabel.${r.decision}`, { defaultValue: r.decision || '—' })} tone={DECISION_TONES[r.decision] || 'neutral'} /> },
    {
      key: 'reason',
      label: t('graph.reason'),
      sortable: false,
      render: (r) => (r.reason ? <span className="gx-truncate" title={r.reason}>{r.reason}</span> : '—')
    },
    { key: 'createdUtc', label: t('graph.when'), render: (r) => formatUtc(r.createdUtc) },
    {
      key: '_actions',
      label: '',
      sortable: false,
      render: (r) => (r.decision === 'Review' ? (
        <span className="gx-row-actions">
          <button type="button" className={small + btn.primary} onClick={(e) => { e.stopPropagation(); open(r, 'merge'); }}>{t('graph.merge')}</button>
          <button type="button" className={small + btn.secondary} onClick={(e) => { e.stopPropagation(); open(r, 'distinct'); }}>{t('graph.notTheSame')}</button>
        </span>
      ) : null)
    }
  ];

  const row = deciding?.row;
  const merging = deciding?.action === 'merge';
  const names = row ? { candidate: row.candidateName || '?', matched: row.matchedNodeName || '?' } : null;

  return (
    <div className="gx-root gx-tab-body">
      <p className="gx-hint">{t('graph.resolutionsIntro')}</p>
      <div className="gx-filter-row">
        <label className="gx-inline-field">
          <span>{t('graph.resolutionDecision')}</span>
          <select value={decision} onChange={(e) => { setDecision(e.target.value); setSkip(0); }}>
            {DECISIONS.map((d) => (
              <option key={d || 'all'} value={d}>{d ? t(`graph.resolutionDecisionLabel.${d}`) : t('graph.all')}</option>
            ))}
          </select>
        </label>
      </div>
      {error && <div className="gx-error" role="alert">{error}</div>}
      <GraphPager skip={skip} pageSize={pageSize} total={page.total} end={page.end} count={page.items.length} loading={loading}
        onSkip={setSkip} onPageSize={(n) => { setPageSize(n); setSkip(0); }} onRefresh={load} />
      <Table
        columns={columns}
        data={page.items}
        loading={loading}
        emptyMessage={decision === 'Review' ? t('graph.noResolutionsReview') : t('graph.noResolutions')}
        tableId="graph-resolutions"
      />
      {deciding && (
        <GraphConfirm
          title={merging ? t('graph.resolutionMergeTitle') : t('graph.resolutionDistinctTitle')}
          message={merging ? t('graph.resolutionMergeMessage', names) : t('graph.resolutionDistinctMessage', names)}
          confirmLabel={merging ? t('graph.merge') : t('graph.notTheSame')}
          danger={merging}
          onConfirm={async () => {
            const why = reason.trim() || null;
            if (merging) await apiClient.mergeEntityResolution(row.id, why);
            else await apiClient.markEntityResolutionDistinct(row.id, why);
            await load();
            onChanged?.(deciding.action);
          }}
          onClose={() => setDeciding(null)}
        >
          <div className="gx-field">
            <label htmlFor="gx-resolution-reason">{t('graph.reason')}</label>
            <input id="gx-resolution-reason" value={reason} onChange={(e) => setReason(e.target.value)} placeholder={t('graph.reasonPlaceholder')} />
          </div>
        </GraphConfirm>
      )}
    </div>
  );
}

export default GraphResolutions;
