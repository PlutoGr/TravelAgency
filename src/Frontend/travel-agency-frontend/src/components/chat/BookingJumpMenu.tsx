import { useEffect, useId, useRef, useState } from 'react';
import { ChevronDown, ClipboardList } from 'lucide-react';
import { bookingStatusLabel, type ConversationBooking } from '@/api/chatModel';
import { bookingCreatedLabel, bookingsNewestFirst } from './bookingJump';

type BookingJumpMenuProps = {
  bookings: ConversationBooking[];
  timeZone: string;
  onSelect: (bookingId: string) => void;
};

export default function BookingJumpMenu({ bookings, timeZone, onSelect }: BookingJumpMenuProps) {
  const [open, setOpen] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);
  const listId = useId();
  const items = bookingsNewestFirst(bookings);

  useEffect(() => {
    if (!open) return;
    function onPointerDown(event: MouseEvent) {
      if (!rootRef.current?.contains(event.target as Node)) setOpen(false);
    }
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') setOpen(false);
    }
    document.addEventListener('mousedown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('mousedown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [open]);

  if (items.length === 0) return null;

  return (
    <div ref={rootRef} className="contents">
      <button
        type="button"
        aria-label="Перейти к заявке"
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={open ? listId : undefined}
        onClick={() => setOpen((value) => !value)}
        className={`flex h-11 shrink-0 cursor-pointer items-center gap-1.5 rounded-xl border px-2.5 text-sm font-medium transition-colors sm:px-3 ${
          open
            ? 'border-primary/40 bg-primary/5 text-primary'
            : 'border-sand bg-white text-dark/80 hover:bg-sand'
        }`}
      >
        <ClipboardList size={18} className="shrink-0 text-primary" aria-hidden />
        <span className="hidden sm:inline">Перейти к заявке</span>
        <ChevronDown size={16} className={`shrink-0 text-warm-gray transition-transform ${open ? 'rotate-180' : ''}`} aria-hidden />
      </button>
      {open && (
        <div
          id={listId}
          role="listbox"
          aria-label="Заявки клиента"
          className="absolute right-3 top-full z-20 mt-1 max-h-80 w-[min(22rem,calc(100%-1.5rem))] overflow-y-auto rounded-[16px] border border-sand bg-white shadow-card"
        >
          <p className="border-b border-sand px-4 py-2 text-xs font-medium text-warm-gray">Перейти к началу заявки</p>
          <div className="py-1">
            {items.map((booking) => {
              const status = bookingStatusLabel(booking.status);
              const when = bookingCreatedLabel(booking.createdAt, timeZone);
              return (
                <button
                  key={booking.id}
                  type="button"
                  role="option"
                  aria-selected={false}
                  className="flex min-h-11 w-full cursor-pointer items-center gap-3 px-4 py-2.5 text-left hover:bg-cream focus:bg-cream focus:outline-none"
                  onClick={() => {
                    setOpen(false);
                    onSelect(booking.id);
                  }}
                >
                  <span className="min-w-0 flex-1 truncate text-sm font-medium text-dark">{when}</span>
                  {status && <span className="shrink-0 text-xs text-dark/60">{status}</span>}
                </button>
              );
            })}
          </div>
        </div>
      )}
    </div>
  );
}
