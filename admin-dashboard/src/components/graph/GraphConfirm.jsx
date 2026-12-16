import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import { errorText } from './graphUtils';

/**
 * Confirmation dialog for graph actions (never the browser's confirm). `onConfirm` may be async; while it runs
 * the buttons are disabled, and a failure is shown inline so the dialog stays open. Extra inputs (a reason, a
 * suppress checkbox) go in `children`.
 */
function GraphConfirm({ title, message, confirmLabel, danger = true, disabled = false, onConfirm, onClose, children }) {
  const { t } = useTranslation();
  const { Modal, btn } = useGraphKit();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  const go = async () => {
    setBusy(true);
    setError('');
    try {
      await onConfirm();
      onClose();
    } catch (err) {
      setError(errorText(err, t('graph.actionFailed')));
      setBusy(false);
    }
  };

  return (
    <Modal
      title={title}
      size="sm"
      onClose={busy ? () => {} : onClose}
      footer={(
        <>
          <button type="button" className={btn.secondary} onClick={onClose} disabled={busy}>{t('graph.cancel')}</button>
          <button type="button" className={danger ? btn.danger : btn.primary} onClick={go} disabled={busy || disabled}>
            {busy ? t('graph.working') : (confirmLabel || t('graph.confirm'))}
          </button>
        </>
      )}
    >
      <div className="gx-root gx-confirm">
        {message && <p className="gx-confirm-message">{message}</p>}
        {children}
        {error && <div className="gx-error" role="alert">{error}</div>}
      </div>
    </Modal>
  );
}

export default GraphConfirm;
