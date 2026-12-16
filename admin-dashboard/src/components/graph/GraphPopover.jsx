import { useCallback, useEffect, useId, useRef, useState } from 'react';

/**
 * A button with an anchored panel (a popover or a menu). Closes on outside press, on Escape (taken in the
 * capture phase so an enclosing modal stays open), and, for menus, after an item is chosen. Open state can be
 * controlled (`open` + `onOpenChange`) or left to the component. `renderTrigger(props)` draws the button;
 * `children` is the panel content, or a function of `close`.
 */
function GraphPopover({
  label,
  renderTrigger,
  children,
  open: controlledOpen,
  onOpenChange,
  align = 'start',
  placement = 'below',
  role = 'dialog',
  panelClassName = '',
  className = ''
}) {
  const [ownOpen, setOwnOpen] = useState(false);
  const open = controlledOpen ?? ownOpen;
  const rootRef = useRef(null);
  const panelRef = useRef(null);
  const triggerRef = useRef(null);
  const panelId = useId();

  const setOpen = useCallback((value) => {
    if (controlledOpen === undefined) setOwnOpen(value);
    onOpenChange?.(value);
  }, [controlledOpen, onOpenChange]);

  const close = useCallback(() => {
    setOpen(false);
    triggerRef.current?.focus();
  }, [setOpen]);

  useEffect(() => {
    if (!open) return undefined;
    const onPointer = (e) => {
      if (rootRef.current && !rootRef.current.contains(e.target)) setOpen(false);
    };
    const onKey = (e) => {
      if (e.key !== 'Escape') return;
      e.stopPropagation();
      close();
    };
    document.addEventListener('pointerdown', onPointer, true);
    document.addEventListener('keydown', onKey, true);
    // Move focus into the panel: the first field or menu item.
    const timer = setTimeout(() => {
      const target = panelRef.current?.querySelector('input, select, textarea, button:not([disabled]), [href]');
      target?.focus();
    }, 0);
    return () => {
      document.removeEventListener('pointerdown', onPointer, true);
      document.removeEventListener('keydown', onKey, true);
      clearTimeout(timer);
    };
  }, [open, setOpen, close]);

  const onPanelKeyDown = (e) => {
    if (role !== 'menu' || (e.key !== 'ArrowDown' && e.key !== 'ArrowUp')) return;
    const items = [...(panelRef.current?.querySelectorAll('[role="menuitem"]:not([disabled])') || [])];
    if (items.length === 0) return;
    const at = items.indexOf(document.activeElement);
    const next = e.key === 'ArrowDown' ? (at + 1) % items.length : (at - 1 + items.length) % items.length;
    items[next].focus();
    e.preventDefault();
  };

  const triggerProps = {
    ref: triggerRef,
    type: 'button',
    'aria-haspopup': role === 'menu' ? 'menu' : 'dialog',
    'aria-expanded': open,
    'aria-controls': open ? panelId : undefined,
    onClick: () => setOpen(!open)
  };

  return (
    <div ref={rootRef} className={`gx-popover ${className}`.trim()}>
      {renderTrigger(triggerProps)}
      {open && (
        <div
          ref={panelRef}
          id={panelId}
          role={role}
          aria-label={label}
          className={`gx-popover-panel gx-popover-${align} gx-popover-${placement} ${panelClassName}`.trim()}
          onKeyDown={onPanelKeyDown}
        >
          {typeof children === 'function' ? children(close) : children}
        </div>
      )}
    </div>
  );
}

export default GraphPopover;
