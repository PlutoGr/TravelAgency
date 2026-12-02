import { useEffect, useRef, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { CloseButton, Skeleton } from '@/components/ui';
import { useWideScreen } from '@/components/common/useWideScreen';

type ShortCardShellProps = {
  title: string;
  dialogLabel: string;
  onClose: () => void;
  children: ReactNode;
};

const shellClass =
  'flex w-full flex-col overflow-y-auto border border-white/80 bg-white/45 shadow-modal backdrop-blur-2xl outline-none';

/**
 * Общая оболочка коротких карточек.
 * С 768px — панель справа по высоте содержимого. Уже — нижний лист.
 * Заголовок и крестик лежат на стекле, карточка под ними — на белом.
 */
export default function ShortCardShell({ title, dialogLabel, onClose, children }: ShortCardShellProps) {
  const wide = useWideScreen();
  const dialogRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    dialogRef.current?.focus();
  }, []);

  useEffect(() => {
    const previous = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    function onKey(event: KeyboardEvent) {
      if (event.key === 'Escape') onClose();
    }
    document.addEventListener('keydown', onKey);
    return () => {
      document.body.style.overflow = previous;
      document.removeEventListener('keydown', onKey);
    };
  }, [onClose]);

  return createPortal(
    <div className="fixed inset-0 z-50">
      <div data-card-overlay="" className="absolute inset-0 bg-dark/45" onClick={onClose} />
      <div
        ref={dialogRef}
        tabIndex={-1}
        role="dialog"
        aria-modal="true"
        aria-label={dialogLabel}
        className={
          wide
            ? `absolute top-3 right-3 max-h-[calc(100%-1.5rem)] max-w-[460px] rounded-[28px] ${shellClass}`
            : `absolute inset-x-0 bottom-0 max-h-[92vh] rounded-t-[28px] ${shellClass}`
        }
      >
        <div className="sticky top-0 z-10 bg-white/45 backdrop-blur-2xl">
          {wide ? null : (
            <span aria-hidden="true" className="mx-auto mt-2 block h-1 w-10 rounded-full bg-dark/25" />
          )}
          <div className="flex items-center justify-between gap-3 px-4 py-3">
            <h2 className="font-heading text-lg font-semibold text-dark">{title}</h2>
            <CloseButton onClick={onClose} />
          </div>
        </div>
        <div className="px-3.5 pb-3.5">{children}</div>
      </div>
    </div>,
    document.body,
  );
}

export function ShortCardLoading() {
  return (
    <div
      role="status"
      aria-label="Загрузка"
      className="overflow-hidden rounded-[28px] border border-sand bg-warm-white shadow-card"
    >
      <Skeleton height={104} className="w-full !rounded-none" />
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
    <div className="rounded-[28px] border border-sand bg-warm-white px-5 py-10 text-center shadow-card">
      <p role="alert" className="font-heading text-base font-semibold text-dark">
        {message}
      </p>
    </div>
  );
}
