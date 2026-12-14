import { Link } from 'react-router-dom';
import { ClipboardList } from 'lucide-react';
import type { ReactNode } from 'react';
import type { ThreadMessage } from '@/api/chatModel';

const BOOKING_CREATED = 'BookingCreated';

export function bookingEventContent(
  message: ThreadMessage,
  viewerIsClient: boolean,
  timeZone: string,
): ReactNode | undefined {
  if (message.kind.toLowerCase() !== 'system') return undefined;
  const card = readCard(message);
  if (!card) {
    return (
      <p data-testid="system-event-line" className="max-w-md px-4 text-center text-sm text-warm-gray">
        {message.text}
      </p>
    );
  }

  const href = viewerIsClient
    ? `/dashboard/bookings/${card.bookingId}`
    : `/manager/bookings/${card.bookingId}`;
  const when = new Intl.DateTimeFormat('ru-RU', {
    timeZone,
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  }).format(card.createdAt);

  return (
    <div data-testid="booking-event-card" className="w-full max-w-sm">
      <div className="rounded-[16px] bg-white px-4 py-3 shadow-card">
        <div className="flex items-start gap-3">
          <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-sand text-primary">
            <ClipboardList size={20} aria-hidden />
          </span>
          <div className="min-w-0 flex-1">
            <p className="text-xs font-medium text-warm-gray">Создана заявка</p>
            <p className="break-words font-heading text-base font-semibold text-dark">{card.title}</p>
            <p className="mt-1 text-sm text-dark/80">{daysLabel(card.durationDays)}</p>
            <time dateTime={card.createdAt.toISOString()} className="mt-0.5 block text-sm text-warm-gray">
              {when}
            </time>
          </div>
        </div>
        <Link
          to={href}
          className="mt-3 inline-flex rounded-full px-1 py-1 text-sm font-medium text-primary hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary"
        >
          Открыть заявку
        </Link>
      </div>
    </div>
  );
}

type CardFields = {
  bookingId: string;
  title: string;
  durationDays: number;
  createdAt: Date;
};

function readCard(message: ThreadMessage): CardFields | null {
  if (!message.bookingId) return null;
  if (message.event?.type !== BOOKING_CREATED) return null;
  const data = message.event.data;
  if (data === null || typeof data !== 'object' || Array.isArray(data)) return null;
  const record = data as { tourTitle?: unknown; durationDays?: unknown; createdAt?: unknown };
  if (typeof record.tourTitle !== 'string' || record.tourTitle.trim() === '') return null;
  if (typeof record.durationDays !== 'number' || !Number.isInteger(record.durationDays) || record.durationDays <= 0) {
    return null;
  }
  if (typeof record.createdAt !== 'string') return null;
  const createdAt = new Date(record.createdAt);
  if (Number.isNaN(createdAt.getTime())) return null;
  return {
    bookingId: message.bookingId,
    title: record.tourTitle.trim(),
    durationDays: record.durationDays,
    createdAt,
  };
}

function daysLabel(count: number): string {
  const abs = Math.abs(count) % 100;
  const last = abs % 10;
  if (abs > 10 && abs < 20) return `${count} дней`;
  if (last === 1) return `${count} день`;
  if (last >= 2 && last <= 4) return `${count} дня`;
  return `${count} дней`;
}
