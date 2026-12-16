import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import GraphTagRows from './GraphTagRows';
import GraphNodePicker from './GraphNodePicker';
import GraphIcon from './GraphIcon';
import {
  STRUCTURAL_EDGE_TYPES,
  edgeConfidence,
  errorText,
  isReservedTag,
  isValidPartialDate,
  isValidRange,
  rowsToTags,
  splitTags,
  tagValue
} from './graphUtils';

// Valid-time tags shown as their own fields here, so not repeated in the read-only reserved tag list.
const PERIOD_KEYS = ['validfrom', 'validto'];

/**
 * Create an edge between two nodes (`edge` null; `from` and/or `to` given, a missing end picked here from the
 * subject's nodes) or edit one. `onSaved(edge, ends)` receives the saved edge and, on create, both end nodes. Confidence is its own field
 * (0 to 1); reserved tags are read-only (D6); structural edge types are refused (D5). Valid from and valid to
 * are partial dates (YYYY, YYYY-MM, YYYY-MM-DD); on edit an unchanged bound is omitted and a cleared one is sent
 * as "" so the server removes it.
 */
function GraphEdgeForm({ subjectId, edge, from, to, edgeTypes = [], canvasNodes = [], nodeName, onSaved, onClose }) {
  const { t } = useTranslation();
  const { apiClient, Modal, btn } = useGraphKit();
  const editing = !!edge;
  const split = splitTags(edge?.tags);
  const initialConfidence = edgeConfidence(edge);
  const initialFrom = tagValue(edge?.tags, 'validFrom');
  const initialTo = tagValue(edge?.tags, 'validTo');
  const [ends, setEnds] = useState({ from: from || null, to: to || null });
  const [edgeType, setEdgeType] = useState(edge?.edgeType || '');
  const [confidence, setConfidence] = useState(initialConfidence === null ? '' : String(initialConfidence));
  const [validFrom, setValidFrom] = useState(initialFrom);
  const [validTo, setValidTo] = useState(initialTo);
  const [tagRows, setTagRows] = useState(split.editable);
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  const typeValue = edgeType.trim();
  const structural = STRUCTURAL_EDGE_TYPES.includes(typeValue);
  const confNumber = confidence === '' ? null : Number(confidence);
  const confBad = confNumber !== null && (!Number.isFinite(confNumber) || confNumber < 0 || confNumber > 1);
  const fromValue = validFrom.trim();
  const toValue = validTo.trim();
  const fromBad = fromValue !== '' && !isValidPartialDate(fromValue);
  const toBad = toValue !== '' && !isValidPartialDate(toValue);
  const rangeBad = !fromBad && !toBad && !isValidRange(fromValue, toValue);
  const reservedInRows = tagRows.some((r) => r.key && isReservedTag(r.key));
  const canSave = !busy && typeValue && !structural && !confBad && !fromBad && !toBad && !rangeBad && !reservedInRows
    && (editing || (ends.from && ends.to));

  // On create, a bound is sent when given. On edit, an unchanged bound is omitted (kept) and a cleared one is ""
  // (removed).
  const boundForSave = (value, initial) => {
    if (!editing) return value || undefined;
    return value === initial ? undefined : value;
  };

  const save = async () => {
    setBusy(true);
    setError('');
    const body = {
      edgeType: typeValue,
      confidence: confNumber,
      tags: rowsToTags(tagRows),
      reason: reason.trim() || null
    };
    const fromForSave = boundForSave(fromValue, initialFrom);
    const toForSave = boundForSave(toValue, initialTo);
    if (fromForSave !== undefined) body.validFrom = fromForSave;
    if (toForSave !== undefined) body.validTo = toForSave;
    try {
      const saved = editing
        ? await apiClient.updateGraphEdge(edge.id, body)
        : await apiClient.createGraphEdge({ fromNodeId: ends.from.id, toNodeId: ends.to.id, ...body });
      onSaved(saved, editing ? null : ends);
      onClose();
    } catch (err) {
      setError(errorText(err, t('graph.saveFailed')));
      setBusy(false);
    }
  };

  const listId = 'gx-edge-types';
  const fromLabel = editing ? nodeName(edge.fromNodeId) : (ends.from?.name || ends.from?.id || '—');
  const toLabel = editing ? nodeName(edge.toNodeId) : (ends.to?.name || ends.to?.id || '—');

  return (
    <Modal
      title={editing ? t('graph.editEdgeTitle') : t('graph.newEdgeTitle')}
      size="md"
      onClose={busy ? () => {} : onClose}
      footer={(
        <>
          <button type="button" className={btn.secondary} onClick={onClose} disabled={busy}>{t('graph.cancel')}</button>
          <button type="button" className={btn.primary} onClick={save} disabled={!canSave}>{busy ? t('graph.working') : t('graph.save')}</button>
        </>
      )}
    >
      <div className="gx-root gx-form">
        {editing ? (
          <div className="gx-edge-ends">
            <span className="gx-edge-end">{fromLabel}</span>
            <span className="gx-edge-arrow" aria-hidden="true">→</span>
            <span className="gx-edge-end">{toLabel}</span>
          </div>
        ) : (
          <div className="gx-form-ends">
            {['from', 'to'].map((which) => (
              <div className="gx-field" key={which}>
                <label htmlFor={`gx-edge-${which}`}>{which === 'from' ? t('graph.pathFrom') : t('graph.pathTo')} *</label>
                {ends[which] ? (
                  <div className="gx-end-chip">
                    <span className="gx-edge-end">{which === 'from' ? fromLabel : toLabel}</span>
                    <button type="button" className="gx-link-btn" onClick={() => setEnds({ ...ends, [which]: null })}>{t('graph.change')}</button>
                  </div>
                ) : (
                  <GraphNodePicker
                    id={`gx-edge-${which}`}
                    subjectId={subjectId}
                    canvasNodes={canvasNodes}
                    excludeId={ends[which === 'from' ? 'to' : 'from']?.id}
                    onPick={(n) => setEnds({ ...ends, [which]: n })}
                  />
                )}
              </div>
            ))}
            <button
              type="button"
              className="gx-icon-btn gx-swap-btn"
              onClick={() => setEnds({ from: ends.to, to: ends.from })}
              title={t('graph.swapDirection')}
              aria-label={t('graph.swapDirection')}
            >
              <GraphIcon name="swap" />
            </button>
          </div>
        )}
        <div className="gx-form-grid">
          <div className="gx-field">
            <label htmlFor="gx-edge-type">{t('graph.edgeType')} *</label>
            <input id="gx-edge-type" list={listId} value={edgeType} onChange={(e) => setEdgeType(e.target.value)} placeholder={t('graph.edgeTypePlaceholder')} />
            <datalist id={listId}>
              {edgeTypes.filter((et) => !STRUCTURAL_EDGE_TYPES.includes(et)).map((et) => <option key={et} value={et} />)}
            </datalist>
            {structural && <div className="gx-field-error">{t('graph.structuralEdgeError')}</div>}
          </div>
          <div className="gx-field">
            <label htmlFor="gx-edge-confidence" title={t('graph.confidenceTip')}>{t('graph.confidence')}</label>
            <input id="gx-edge-confidence" type="number" min="0" max="1" step="0.05" value={confidence} onChange={(e) => setConfidence(e.target.value)} />
            {confBad && <div className="gx-field-error">{t('graph.confidenceError')}</div>}
          </div>
          <div className="gx-field">
            <label htmlFor="gx-edge-valid-from" title={t('graph.validFromTip')}>{t('graph.validFrom')}</label>
            <input
              id="gx-edge-valid-from"
              value={validFrom}
              onChange={(e) => setValidFrom(e.target.value)}
              placeholder={t('graph.datePlaceholder')}
              className={fromBad || rangeBad ? 'gx-input-invalid' : ''}
              aria-invalid={fromBad || rangeBad}
              autoComplete="off"
            />
            {fromBad && <div className="gx-field-error">{t('graph.dateError')}</div>}
          </div>
          <div className="gx-field">
            <label htmlFor="gx-edge-valid-to" title={t('graph.validToTip')}>{t('graph.validTo')}</label>
            <input
              id="gx-edge-valid-to"
              value={validTo}
              onChange={(e) => setValidTo(e.target.value)}
              placeholder={t('graph.datePlaceholder')}
              className={toBad || rangeBad ? 'gx-input-invalid' : ''}
              aria-invalid={toBad || rangeBad}
              autoComplete="off"
            />
            {toBad && <div className="gx-field-error">{t('graph.dateError')}</div>}
          </div>
        </div>
        {rangeBad && <div className="gx-field-error">{t('graph.dateRangeError')}</div>}
        <p className="gx-hint">{t('graph.validPeriodHint')}</p>
        <div className="gx-field">
          <span className="gx-label">{t('graph.tags')}</span>
          <GraphTagRows rows={tagRows} onChange={setTagRows} reserved={split.reserved.filter((r) => !PERIOD_KEYS.includes(r.key.toLowerCase()))} idPrefix="gx-edge-tag" />
        </div>
        <div className="gx-field">
          <label htmlFor="gx-edge-reason">{t('graph.reason')}</label>
          <input id="gx-edge-reason" value={reason} onChange={(e) => setReason(e.target.value)} placeholder={t('graph.reasonPlaceholder')} />
        </div>
        {error && <div className="gx-error" role="alert">{error}</div>}
      </div>
    </Modal>
  );
}

export default GraphEdgeForm;
