import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import { errorText, shortId } from './graphUtils';

const STATUS_TONES = {
  Match: 'success',
  Mismatch: 'danger',
  MissingBlob: 'warning',
  MissingNode: 'warning',
  NotRecorded: 'neutral'
};

function Hash({ value, compareTo }) {
  if (!value) return <span className="gx-muted">—</span>;
  const differs = compareTo && value !== compareTo;
  return <code className={differs ? 'gx-hash-diff' : ''} title={value}>{value.slice(0, 12)}…</code>;
}

/**
 * Verify the subject's stored sources against their recorded SHA-256 (POST /v1.0/subjects/{id}/provenance/verify,
 * E13 / D11). Runs over a window of completed jobs, newest first; Next verifies the following window.
 */
function ProvenanceVerify({ subjectId }) {
  const { t } = useTranslation();
  const { apiClient, Table, Pill, btn } = useGraphKit();
  const [skip, setSkip] = useState(0);
  const [pageSize, setPageSize] = useState(50);
  const [result, setResult] = useState(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');

  const run = async (nextSkip) => {
    setLoading(true);
    setError('');
    try {
      const resp = await apiClient.verifySubjectProvenance(subjectId, { skip: nextSkip, maxResults: pageSize });
      setResult(resp || null);
      setSkip(nextSkip);
    } catch (err) {
      setError(errorText(err, t('graph.verifyFailed')));
    } finally {
      setLoading(false);
    }
  };

  const columns = [
    { key: 'status', label: t('graph.verifyStatus'), render: (r) => <Pill label={t(`graph.verifyStatusLabel.${r.status}`, { defaultValue: r.status })} tone={STATUS_TONES[r.status] || 'neutral'} /> },
    {
      key: 'sourceUrl',
      label: t('graph.source'),
      sortable: false,
      render: (r) => (r.sourceUrl
        ? <a href={r.sourceUrl} target="_blank" rel="noopener noreferrer" onClick={(e) => e.stopPropagation()}>{r.sourceUrl}</a>
        : <span className="gx-muted">—</span>)
    },
    { key: 'jobId', label: t('graph.job'), render: (r) => <code title={r.jobId}>{shortId(r.jobId, 16)}</code> },
    { key: 'recordedSha256', label: t('graph.recordedHash'), sortable: false, render: (r) => <Hash value={r.recordedSha256} /> },
    { key: 'graphSha256', label: t('graph.graphHash'), sortable: false, render: (r) => <Hash value={r.graphSha256} compareTo={r.recordedSha256} /> },
    { key: 'actualSha256', label: t('graph.actualHash'), sortable: false, render: (r) => <Hash value={r.actualSha256} compareTo={r.recordedSha256} /> },
    { key: 'linkId', label: t('graph.link'), defaultHidden: true, render: (r) => (r.linkId ? <code title={r.linkId}>{shortId(r.linkId, 16)}</code> : '—') },
    { key: 'sourceNodeId', label: t('graph.sourceNode'), defaultHidden: true, render: (r) => (r.sourceNodeId ? <code title={r.sourceNodeId}>{shortId(r.sourceNodeId, 16)}</code> : '—') }
  ];

  const rows = Array.isArray(result?.results) ? result.results : [];
  const tiles = result ? [
    { key: 'checked', label: t('graph.verifyChecked'), value: result.checked, tone: 'neutral' },
    { key: 'matched', label: t('graph.verifyMatched'), value: result.matched, tone: 'success' },
    { key: 'mismatched', label: t('graph.verifyMismatched'), value: result.mismatched, tone: result.mismatched ? 'danger' : 'neutral' },
    { key: 'missing', label: t('graph.verifyMissing'), value: result.missing, tone: result.missing ? 'warning' : 'neutral' },
    { key: 'notRecorded', label: t('graph.verifyNotRecorded'), value: result.notRecorded, tone: 'neutral' }
  ] : [];
  const small = `${btn.small} ${btn.secondary}`;

  return (
    <div className="gx-root gx-tab-body">
      <p className="gx-hint">{t('graph.verifyIntro')}</p>
      <div className="gx-filter-row">
        <label className="gx-inline-field">
          <span>{t('graph.verifyWindow')}</span>
          <select value={pageSize} onChange={(e) => setPageSize(Number(e.target.value))} disabled={loading}>
            {[25, 50, 100, 200].map((n) => <option key={n} value={n}>{n}</option>)}
          </select>
        </label>
        <button type="button" className={btn.primary} onClick={() => run(0)} disabled={loading || !subjectId}>
          {loading ? t('graph.verifying') : t('graph.verifySources')}
        </button>
        {result && (
          <>
            <button type="button" className={small} onClick={() => run(Math.max(0, skip - pageSize))} disabled={loading || skip === 0}>{t('graph.previous')}</button>
            <button type="button" className={small} onClick={() => run(skip + pageSize)} disabled={loading || result.endOfResults !== false}>{t('graph.next')}</button>
            <span className="gx-hint">{t('graph.verifyRange', { from: rows.length ? skip + 1 : 0, to: skip + rows.length })}</span>
          </>
        )}
      </div>
      {error && <div className="gx-error" role="alert">{error}</div>}
      {result && (
        <div className="gx-tiles">
          {tiles.map((tile) => (
            <div key={tile.key} className={`gx-tile gx-tile-${tile.tone}`}>
              <div className="gx-tile-value">{Number(tile.value || 0).toLocaleString()}</div>
              <div className="gx-tile-label">{tile.label}</div>
            </div>
          ))}
        </div>
      )}
      {result && <Table columns={columns} data={rows} loading={loading} emptyMessage={t('graph.verifyNoJobs')} tableId="provenance-verify" />}
    </div>
  );
}

export default ProvenanceVerify;
