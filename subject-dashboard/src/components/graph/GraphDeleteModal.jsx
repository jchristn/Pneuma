import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import GraphConfirm from './GraphConfirm';

/**
 * Delete a node or an edge. Suppression is on by default (D2) so the next ingestion does not re-create the fact;
 * the reason is recorded on the edit.
 */
function GraphDeleteModal({ kind, name, onDelete, onClose }) {
  const { t } = useTranslation();
  const [suppress, setSuppress] = useState(true);
  const [reason, setReason] = useState('');
  const isNode = kind === 'node';

  return (
    <GraphConfirm
      title={isNode ? t('graph.deleteNodeTitle') : t('graph.deleteEdgeTitle')}
      message={isNode ? t('graph.deleteNodeMessage', { name }) : t('graph.deleteEdgeMessage', { name })}
      confirmLabel={t('graph.delete')}
      onConfirm={() => onDelete({ suppress, reason: reason.trim() || null })}
      onClose={onClose}
    >
      <label className="gx-check">
        <input type="checkbox" checked={suppress} onChange={(e) => setSuppress(e.target.checked)} />
        <span>{t('graph.suppressLabel')}</span>
      </label>
      <p className="gx-hint">{isNode ? t('graph.suppressNodeHint') : t('graph.suppressEdgeHint')}</p>
      <div className="gx-field">
        <label htmlFor="gx-delete-reason">{t('graph.reason')}</label>
        <input id="gx-delete-reason" value={reason} onChange={(e) => setReason(e.target.value)} placeholder={t('graph.reasonPlaceholder')} />
      </div>
    </GraphConfirm>
  );
}

export default GraphDeleteModal;
