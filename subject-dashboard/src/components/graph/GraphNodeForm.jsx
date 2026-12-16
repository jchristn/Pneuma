import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import GraphTagRows from './GraphTagRows';
import { SYSTEM_NODE_TYPES, errorText, isReservedTag, parseLabels, rowsToTags, splitTags } from './graphUtils';

/**
 * Create a node (`node` null) or edit one. Saves through POST /v1.0/graph/nodes or PUT /v1.0/graph/nodes/{id};
 * the server tags the result as curated (D1). Reserved tags are shown but never sent (D6).
 */
function GraphNodeForm({ subjectId, node, nodeTypes = [], onSaved, onClose }) {
  const { t } = useTranslation();
  const { apiClient, Modal, btn } = useGraphKit();
  const editing = !!node;
  const split = splitTags(node?.tags);
  const [nodeType, setNodeType] = useState(node?.nodeType || '');
  const [name, setName] = useState(node?.name || '');
  const [canonicalName, setCanonicalName] = useState(node?.canonicalName || '');
  const [content, setContent] = useState(node?.content || '');
  const [labels, setLabels] = useState((node?.labels || []).join(', '));
  const [tagRows, setTagRows] = useState(split.editable);
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  const typeOptions = nodeTypes.filter((tp) => !SYSTEM_NODE_TYPES.includes(tp));
  const systemType = SYSTEM_NODE_TYPES.includes(nodeType.trim());
  const reservedInRows = tagRows.some((r) => r.key && isReservedTag(r.key));
  const canSave = !busy && nodeType.trim() && name.trim() && !systemType && !reservedInRows;

  const save = async () => {
    setBusy(true);
    setError('');
    const body = {
      nodeType: nodeType.trim(),
      name: name.trim(),
      canonicalName: canonicalName.trim() || null,
      // Null keeps the current content (an unchanged edit) or leaves it unset (create); an emptied field clears it.
      content: editing ? (content === (node.content || '') ? null : content) : (content.trim() ? content : null),
      labels: parseLabels(labels),
      tags: rowsToTags(tagRows),
      reason: reason.trim() || null
    };
    try {
      const saved = editing
        ? await apiClient.updateGraphNode(node.id, body)
        : await apiClient.createGraphNode({ subjectId, ...body });
      onSaved(saved);
      onClose();
    } catch (err) {
      setError(errorText(err, t('graph.saveFailed')));
      setBusy(false);
    }
  };

  const listId = 'gx-node-types';

  return (
    <Modal
      title={editing ? t('graph.editNodeTitle') : t('graph.newNodeTitle')}
      size="lg"
      onClose={busy ? () => {} : onClose}
      footer={(
        <>
          <button type="button" className={btn.secondary} onClick={onClose} disabled={busy}>{t('graph.cancel')}</button>
          <button type="button" className={btn.primary} onClick={save} disabled={!canSave}>{busy ? t('graph.working') : t('graph.save')}</button>
        </>
      )}
    >
      <div className="gx-root gx-form">
        <div className="gx-form-grid">
          <div className="gx-field">
            <label htmlFor="gx-node-type">{t('graph.nodeType')} *</label>
            <input id="gx-node-type" list={listId} value={nodeType} onChange={(e) => setNodeType(e.target.value)} />
            <datalist id={listId}>
              {typeOptions.map((tp) => <option key={tp} value={tp} />)}
            </datalist>
            {systemType && <div className="gx-field-error">{t('graph.systemTypeError')}</div>}
          </div>
          <div className="gx-field">
            <label htmlFor="gx-node-name">{t('graph.name')} *</label>
            <input id="gx-node-name" value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <div className="gx-field">
            <label htmlFor="gx-node-canonical" title={t('graph.canonicalNameTip')}>{t('graph.canonicalName')}</label>
            <input id="gx-node-canonical" value={canonicalName} onChange={(e) => setCanonicalName(e.target.value)} placeholder={t('graph.canonicalNamePlaceholder')} />
          </div>
          <div className="gx-field">
            <label htmlFor="gx-node-labels">{t('graph.labels')}</label>
            <input id="gx-node-labels" value={labels} onChange={(e) => setLabels(e.target.value)} placeholder={t('graph.labelsPlaceholder')} />
          </div>
        </div>
        <div className="gx-field">
          <label htmlFor="gx-node-content">{t('graph.content')}</label>
          <textarea id="gx-node-content" rows={4} value={content} onChange={(e) => setContent(e.target.value)} />
        </div>
        <div className="gx-field">
          <span className="gx-label">{t('graph.tags')}</span>
          <GraphTagRows rows={tagRows} onChange={setTagRows} reserved={split.reserved} idPrefix="gx-node-tag" />
        </div>
        <div className="gx-field">
          <label htmlFor="gx-node-reason">{t('graph.reason')}</label>
          <input id="gx-node-reason" value={reason} onChange={(e) => setReason(e.target.value)} placeholder={t('graph.reasonPlaceholder')} />
        </div>
        {error && <div className="gx-error" role="alert">{error}</div>}
      </div>
    </Modal>
  );
}

export default GraphNodeForm;
