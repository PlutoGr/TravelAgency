import type { ConversationBooking, ThreadMessage } from '@/api/chatModel';

export const BOOKING_JUMP_HIGHLIGHT_MS = 2500;

const BOOKING_CREATED = 'BookingCreated';

export function isBookingCreatedMessage(message: ThreadMessage, bookingId: string): boolean {
  return (
    message.bookingId === bookingId &&
    message.kind.toLowerCase() === 'system' &&
    message.event?.type === BOOKING_CREATED
  );
}

export function earliestBookingMessage(messages: ThreadMessage[], bookingId: string): ThreadMessage | null {
  let found: ThreadMessage | null = null;
  for (const message of messages) {
    if (message.bookingId !== bookingId) continue;
    if (!found || message.seq < found.seq) found = message;
  }
  return found;
}

export function bookingsNewestFirst(bookings: ConversationBooking[]): ConversationBooking[] {
  return [...bookings].sort((left, right) => {
    const leftTime = Date.parse(left.createdAt);
    const rightTime = Date.parse(right.createdAt);
    const leftValue = Number.isNaN(leftTime) ? 0 : leftTime;
    const rightValue = Number.isNaN(rightTime) ? 0 : rightTime;
    return rightValue - leftValue;
  });
}

export function bookingCreatedLabel(createdAt: string, timeZone: string): string {
  const date = new Date(createdAt);
  if (Number.isNaN(date.getTime())) return 'Заявка';
  return new Intl.DateTimeFormat('ru-RU', {
    timeZone,
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  }).format(date);
}
