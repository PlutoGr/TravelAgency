import { useEffect, useId, useRef, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { Button, CloseButton } from '@/components/ui';

interface FilterSheetProps {
  open: boolean;
  title: string;
  applyLabel: string;
  onClose: () => void;
  onReset: () => void;
  onApply: () => void;
  children: ReactNode;
}

function focusable(root: HTMLElement): HTMLElement[] {
  return Array.from(
    root.querySelectorAll<HTMLElement>(
      'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
    ),
  ).filter((node) => !node.hasAttribute('disabled') && node.tabIndex !== -1);
}

export default function FilterSheet({
  open,
  title,
  applyLabel,
  onClose,
  onReset,
  onApply,
  children,
}: FilterSheetProps) {
  const titleId = useId();
  const panelRef = useRef<HTMLDivElement>(null);
  const previousFocus = useRef<HTMLElement | null>(null);
  const onCloseRef = useRef(onClose);
  useEffect(() => {
    onCloseRef.current = onClose;
  }, [onClose]);

  useEffect(() => {
    if (!open) return;
    previousFocus.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    document.body.style.overflow = 'hidden';
    const panel = panelRef.current;
    const first = panel ? focusable(panel)[0] : undefined;
    first?.focus();

    function onKey(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        event.preventDefault();
        onCloseRef.current();
        return;
      }
      if (event.key !== 'Tab' || !panelRef.current) return;
      const items = focusable(panelRef.current);
      if (items.length === 0) return;
      const firstItem = items[0]!;
      const lastItem = items[items.length - 1]!;
      if (event.shiftKey && document.activeElement === firstItem) {
        event.preventDefault();
        lastItem.focus();
      } else if (!event.shiftKey && document.activeElement === lastItem) {
        event.preventDefault();
        firstItem.focus();
      }
    }

    document.addEventListener('keydown', onKey);
    return () => {
      document.body.style.overflow = '';
      document.removeEventListener('keydown', onKey);
      previousFocus.current?.focus();
    };
  }, [open]);

  if (!open) return null;

  return createPortal(
    <div className="fixed inset-0 z-50 flex items-end justify-center">
      <button
        type="button"
        aria-label="Закрыть фильтры"
        className="absolute inset-0 bg-dark/40"
        onClick={onClose}
      />
      <div
        ref={panelRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        className="relative z-10 flex max-h-[92dvh] w-full flex-col rounded-t-[20px] bg-white shadow-modal"
      >
        <div className="flex items-center justify-between border-b border-sand px-4 py-3">
          <h2 id={titleId} className="font-heading text-lg font-semibold text-dark">
            {title}
          </h2>
          <CloseButton onClick={onClose} />
        </div>
        <div className="min-h-0 flex-1 overflow-y-auto px-4 py-4">{children}</div>
        <div className="flex gap-3 border-t border-sand px-4 py-3 pb-[max(0.75rem,env(safe-area-inset-bottom))]">
          <Button
            type="button"
            variant="secondary"
            className="min-h-11 min-w-0 flex-1 whitespace-normal px-3 text-center text-sm leading-tight"
            onClick={onReset}
          >
            Сбросить
          </Button>
          <Button
            type="button"
            className="min-h-11 min-w-0 flex-1 whitespace-normal px-3 text-center text-sm leading-tight"
            onClick={onApply}
          >
            {applyLabel}
          </Button>
        </div>
      </div>
    </div>,
    document.body,
  );
}
