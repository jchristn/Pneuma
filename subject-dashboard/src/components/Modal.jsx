import { useEffect, useRef } from 'react';
import { createPortal } from 'react-dom';

/**
 * Accessible modal: locks body scroll, closes on ESC and backdrop click,
 * traps focus within the panel. Rendered via portal. An optional `footer` is
 * rendered below the scrolling body; `ariaLabel` names the dialog when the
 * title is not a string.
 */
function Modal({ isOpen, onClose, title, children, size = 'medium', headerAction = null, footer = null, ariaLabel = '' }) {
  const panelRef = useRef(null);
  // Keep the latest onClose in a ref so the effect below depends only on `isOpen`. Depending on onClose too
  // re-runs the effect on every parent render (callers pass a fresh arrow each time), which re-focuses an
  // element on each keystroke and disrupts typing in inputs inside the modal.
  const onCloseRef = useRef(onClose);
  useEffect(() => { onCloseRef.current = onClose; });

  useEffect(() => {
    if (!isOpen) return undefined;

    const handleKey = (e) => {
      if (e.key === 'Escape') {
        onCloseRef.current?.();
        return;
      }
      if (e.key === 'Tab') {
        const focusable = panelRef.current?.querySelectorAll(
          'a[href], button:not([disabled]), textarea, input, select, [tabindex]:not([tabindex="-1"])'
        );
        if (!focusable || focusable.length === 0) return;
        const first = focusable[0];
        const last = focusable[focusable.length - 1];
        if (e.shiftKey && document.activeElement === first) {
          e.preventDefault();
          last.focus();
        } else if (!e.shiftKey && document.activeElement === last) {
          e.preventDefault();
          first.focus();
        }
      }
    };

    document.addEventListener('keydown', handleKey);
    document.body.style.overflow = 'hidden';
    // focus first focusable element
    setTimeout(() => {
      const focusable = panelRef.current?.querySelector(
        'input, textarea, select, button:not(.modal-close)'
      );
      focusable?.focus();
    }, 0);

    return () => {
      document.removeEventListener('keydown', handleKey);
      document.body.style.overflow = '';
    };
  }, [isOpen]);

  if (!isOpen) return null;

  return createPortal(
    <div className="modal-overlay" onMouseDown={onClose}>
      <div
        ref={panelRef}
        className={`modal-container modal-${size}`}
        role="dialog"
        aria-modal="true"
        aria-label={ariaLabel || (typeof title === 'string' ? title : undefined)}
        onMouseDown={(e) => e.stopPropagation()}
      >
        <div className="modal-header">
          <h3 className="modal-title">{title}</h3>
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            {headerAction}
            <button className="modal-close" onClick={onClose} title="Close" aria-label="Close">
              &times;
            </button>
          </div>
        </div>
        <div className="modal-body">{children}</div>
        {footer && <div className="modal-footer">{footer}</div>}
      </div>
    </div>,
    document.body
  );
}

export default Modal;
