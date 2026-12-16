import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import GraphConfirm from './GraphConfirm';
import GraphNodePicker from './GraphNodePicker';
import { typeColor } from './graphUtils';

function nameOf(node) {
  return node?.name || node?.canonicalName || node?.id || '';
}

/**
 * Merge a node into another of the same subject (POST /v1.0/graph/nodes/{id}/merge, M1): the target is picked
 * with the node picker, and the merge is confirmed. The source's relationships move to the target, its names
 * become aliases of the target, and the source is deleted. `onMerge(target, reason)` does the call; a failure
 * (a cross-subject target, a system node) is shown inline and the dialog stays open.
 */
function GraphMergeModal({ subjectId, node, canvasNodes = [], onMerge, onClose }) {
  const { t } = useTranslation();
  const [target, setTarget] = useState(null);
  const [reason, setReason] = useState('');
  const source = nameOf(node);

  return (
    <GraphConfirm
      title={t('graph.mergeTitle', { name: source })}
      message={target
        ? t('graph.mergeMessage', { source, target: nameOf(target) })
        : t('graph.mergePickHint', { name: source })}
      confirmLabel={t('graph.merge')}
      disabled={!target}
      onConfirm={() => onMerge(target, reason.trim() || null)}
      onClose={onClose}
    >
      <div className="gx-field">
        <label htmlFor="gx-merge-target">{t('graph.mergeTarget')} *</label>
        {target ? (
          <div className="gx-end-chip">
            <span className="gx-type-chip">
              <span className="gx-dot" style={{ background: typeColor(target.nodeType) }} />
              <span>{nameOf(target)}</span>
              <span className="gx-result-type">{target.nodeType}</span>
            </span>
            <button type="button" className="gx-link-btn" onClick={() => setTarget(null)}>{t('graph.change')}</button>
          </div>
        ) : (
          <GraphNodePicker
            id="gx-merge-target"
            subjectId={subjectId}
            canvasNodes={canvasNodes}
            excludeId={node?.id}
            onPick={setTarget}
          />
        )}
      </div>
      {target && target.nodeType !== node?.nodeType && (
        <p className="gx-hint">{t('graph.mergeTypeDiffers', { source: node?.nodeType || '?', target: target.nodeType || '?' })}</p>
      )}
      <div className="gx-field">
        <label htmlFor="gx-merge-reason">{t('graph.reason')}</label>
        <input id="gx-merge-reason" value={reason} onChange={(e) => setReason(e.target.value)} placeholder={t('graph.reasonPlaceholder')} />
      </div>
    </GraphConfirm>
  );
}

export default GraphMergeModal;
