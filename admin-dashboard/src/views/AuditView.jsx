import { Fragment, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useAuth } from '../context/AuthContext';
import ResourceView from '../components/ResourceView';
import Modal from '../components/Modal';
import CopyableId from '../components/CopyableId';
import CopyButton from '../components/CopyButton';
import StatusPill, { toneForStatus } from '../components/StatusPill';
import { formatDateTime } from '../i18n/formatters';
import { errorText } from '../components/graph/graphUtils';

// Walk the sealed audit hash chain (GET /v1.0/audit/verify, E13 / D13) and show the outcome.
function AuditChainModal({ onClose }) {
  const { t } = useTranslation();
  const { apiClient } = useAuth();
  const [fromSequence, setFromSequence] = useState('');
  const [maxRecords, setMaxRecords] = useState(10000);
  const [result, setResult] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  const run = async () => {
    setBusy(true);
    setError('');
    try {
      const from = fromSequence.trim() === '' ? null : Number(fromSequence);
      setResult(await apiClient.verifyAuditChain({ fromSequence: Number.isFinite(from) ? from : null, maxRecords }));
    } catch (err) {
      setError(errorText(err, t('audit.verifyFailed')));
      setResult(null);
    } finally {
      setBusy(false);
    }
  };

  const show = (v) => (v === null || v === undefined || v === '' ? '—' : String(v));
  const rows = result ? [
    { key: 'checked', label: t('audit.checked'), value: show(result.checked) },
    { key: 'first', label: t('audit.firstSequence'), value: show(result.firstSequence) },
    { key: 'last', label: t('audit.lastSequence'), value: show(result.lastSequence) },
    { key: 'broken', label: t('audit.brokenAtSequence'), value: show(result.brokenAtSequence) },
    { key: 'reason', label: t('audit.reason'), value: show(result.reason) },
    { key: 'unsealed', label: t('audit.unsealedCount'), value: show(result.unsealedCount), tip: t('audit.unsealedTip') }
  ] : [];

  return (
    <Modal
      title={t('audit.verifyTitle')}
      subtitle={t('audit.verifySubtitle')}
      size="lg"
      onClose={busy ? () => {} : onClose}
      footer={(
        <>
          <button type="button" className="button-secondary" onClick={onClose} disabled={busy}>{t('common.close')}</button>
          <button type="button" className="button-primary" onClick={run} disabled={busy}>{busy ? t('audit.verifying') : t('audit.verifyRun')}</button>
        </>
      )}
    >
      <div className="form-grid form-grid-2col">
        <div className="field">
          <label htmlFor="audit-from" className="has-tip" title={t('audit.fromSequenceTip')}>{t('audit.fromSequence')}</label>
          <input id="audit-from" type="number" min="0" value={fromSequence} onChange={(e) => setFromSequence(e.target.value)} placeholder={t('audit.fromSequencePlaceholder')} />
        </div>
        <div className="field">
          <label htmlFor="audit-max">{t('audit.maxRecords')}</label>
          <input id="audit-max" type="number" min="1" max="1000000" value={maxRecords} onChange={(e) => setMaxRecords(Math.max(1, Number(e.target.value) || 1))} />
        </div>
      </div>
      {error && <div className="error-message" role="alert" style={{ marginTop: '0.75rem' }}>{error}</div>}
      {result && (
        <div style={{ marginTop: '1rem', display: 'flex', flexDirection: 'column', gap: '0.75rem' }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: '0.75rem' }}>
            <StatusPill label={result.valid ? t('audit.chainValid') : t('audit.chainBroken')} tone={result.valid ? 'success' : 'danger'} />
            <span className="field-hint">{result.valid ? t('audit.chainValidHint') : t('audit.chainBrokenHint')}</span>
          </div>
          <dl className="kv-grid">
            {rows.map((r) => (
              <Fragment key={r.key}>
                <dt className={r.tip ? 'has-tip' : undefined} title={r.tip}>{r.label}</dt>
                <dd>{r.value}</dd>
              </Fragment>
            ))}
            <dt className="has-tip" title={t('audit.anchorHashTip')}>{t('audit.anchorHash')}</dt>
            <dd style={{ display: 'flex', alignItems: 'center', gap: '0.4rem', wordBreak: 'break-all' }}>
              <code>{show(result.anchorHash)}</code>
              {result.anchorHash && <CopyButton value={result.anchorHash} title={t('common.copy')} />}
            </dd>
          </dl>
        </div>
      )}
    </Modal>
  );
}

function AuditView() {
  const { t } = useTranslation();
  const [verifying, setVerifying] = useState(false);
  const columns = [
    { key: 'timestampUtc', label: 'Time', render: (r) => formatDateTime(r.timestampUtc || r.createdUtc || r.time || r.CreatedUtc) },
    { key: 'eventType', label: 'Event', render: (r) => <StatusPill label={r.eventType || r.type || r.action || 'event'} tone={toneForStatus(r.eventType || r.type)} /> },
    { key: 'message', label: 'Message', cellClass: 'wrap', sortable: false, render: (r) => r.message || r.description || '—' },
    { key: 'principal', label: 'Principal', render: (r) => r.principalName || r.principal || r.userId || '—' },
    { key: 'id', label: 'ID', render: (r) => <CopyableId value={r.id ?? r.guid} truncateLen={12} /> },
    { key: 'sequence', label: t('audit.sequence'), defaultHidden: true, render: (r) => (r.sequence === null || r.sequence === undefined ? t('audit.unsealed') : r.sequence) },
    { key: 'hash', label: t('audit.hash'), defaultHidden: true, sortable: false, render: (r) => (r.hash ? <CopyableId value={r.hash} truncateLen={12} /> : '—') }
  ];
  return (
    <>
      <ResourceView
        resourceKey="audit"
        singular="audit event"
        title={t('nav.audit')}
        subtitle="Recent security and RBAC events"
        columns={columns}
        formFields={[]}
        capabilities={{ create: false, edit: false, delete: false, viewJson: true }}
        fetcher={(apiClient) => apiClient.listAudit({ maxResults: 200, order: 'desc' })}
        idField="id"
        headerActions={(
          <button type="button" className="button-secondary" onClick={() => setVerifying(true)} title={t('audit.verifyChainTip')}>
            {t('audit.verifyChain')}
          </button>
        )}
      />
      {verifying && <AuditChainModal onClose={() => setVerifying(false)} />}
    </>
  );
}

export default AuditView;
