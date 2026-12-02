import { useEffect, useRef, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { CloseButton, Skeleton } from '@/components/ui';
import { CardFaceBanner } from '@/components/profile/ManagerCardFace';

type ShortCardShellProps = {
  dialogLabel: string;
  onClose: () => void;
  children: ReactNode;
};

/**
 * Одна оболочка коротких карточек: окно по центру на слегка мутном фоне.
 * Поверхность диалога — сама карточка, без внешней подписи и без второго белого кадра.
 * На узкой ширине то же положение: поля, предел высоты, прокрутка внутри.
 */
export default function ShortCardShell({ dialogLabel, onClose, children }: ShortCardShellProps) {
  const dialogRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const node = dialogRef.current;
    if (!node || node.contains(document.activeElement)) return;
    node.focus();
  }, []);

  useEffect(() => {
    const previous = document.body.style.overflow;
    document.body.style.overflow = 'hidden';

    function onKey(event: KeyboardEvent) {
      const node = dialogRef.current;
      if (!node) return;
      if (event.key !== 'Escape' && event.key !== 'Tab') return;
      const top = otherDialog(node);
      if (top) {
        // Просмотр фото выше карточки. Tab остаётся в нём, иначе фокус уходит
        // на крестик под затемнением и закрывает карточку вместо просмотра.
        if (event.key === 'Tab') trapTab(top, event);
        return;
      }
      if (event.key === 'Escape') {
        onClose();
        return;
      }
      if (event.key === 'Tab') trapTab(node, event);
    }

    document.addEventListener('keydown', onKey);
    return () => {
      document.body.style.overflow = previous;
      document.removeEventListener('keydown', onKey);
    };
  }, [onClose]);

  return createPortal(
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4 sm:p-6">
      <div data-card-overlay="" className="short-card-backdrop absolute inset-0" onClick={onClose} />
      <div
        ref={dialogRef}
        tabIndex={-1}
        role="dialog"
        aria-modal="true"
        aria-label={dialogLabel}
        className="relative z-10 min-h-0 max-h-[calc(100dvh-2rem)] w-full max-w-[440px] overflow-y-auto overscroll-contain rounded-[28px] shadow-modal outline-none sm:max-h-[calc(100dvh-3rem)]"
      >
        <div className="pointer-events-none sticky top-0 z-30 flex justify-end px-3 pt-3">
          <CloseButton variant="onPhoto" className="pointer-events-auto" onClick={onClose} />
        </div>
        <div className="-mt-14">{children}</div>
      </div>
    </div>,
    document.body,
  );
}

function otherDialog(node: HTMLElement): HTMLElement | undefined {
  return [...document.querySelectorAll<HTMLElement>('[role="dialog"]')].filter((el) => el !== node).at(-1);
}

function trapTab(dialog: HTMLElement, event: KeyboardEvent) {
  const items = tabbables(dialog);
  const active = document.activeElement;
  if (items.length === 0) {
    event.preventDefault();
    dialog.focus();
    return;
  }
  const first = items[0];
  const last = items[items.length - 1];
  const inside = active instanceof Node && dialog.contains(active);
  if (event.shiftKey) {
    if (!inside || active === first || active === dialog) {
      event.preventDefault();
      last.focus();
    }
  } else if (!inside || active === last) {
    event.preventDefault();
    first.focus();
  }
}

function tabbables(root: HTMLElement): HTMLElement[] {
  const nodes = root.querySelectorAll<HTMLElement>(
    'a[href], button:not([disabled]), textarea:not([disabled]), input:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])',
  );
  return [...nodes].filter((el) => el.tabIndex !== -1 && !el.closest('[aria-hidden="true"]'));
}

export function ShortCardLoading() {
  return (
    <div
      role="status"
      aria-label="Загрузка"
      className="overflow-hidden rounded-[28px] border border-sand bg-warm-white shadow-card"
    >
      <CardFaceBanner compact />
      <div className="px-5 pb-6">
        <Skeleton variant="circular" width={80} height={80} className="-mt-8" />
        <Skeleton className="mt-3 h-7 w-48" />
        <Skeleton className="mt-2 h-4 w-28" />
      </div>
    </div>
  );
}

export function ShortCardError({ message }: { message: string }) {
  return (
    <div className="overflow-hidden rounded-[28px] border border-sand bg-warm-white text-center shadow-card">
      <CardFaceBanner compact />
      <p role="alert" className="px-5 py-8 font-heading text-base font-semibold text-dark">
        {message}
      </p>
    </div>
  );
}
