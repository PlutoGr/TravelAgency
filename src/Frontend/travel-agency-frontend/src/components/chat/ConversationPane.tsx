import { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { ChevronLeft } from 'lucide-react';
import { getClientCard } from '@/api/clientCards';
import { getManagerCard } from '@/api/managerCard';
import {
  bookingStatusLabel,
  presenceLine,
  userTimeZone,
  type ConversationBooking,
  type ConversationDetails,
  type SenderRole,
  type ThreadMessage,
} from '@/api/chatModel';
import { Avatar } from '@/components/ui';
import ClientShortCard from '@/components/booking/ClientShortCard';
import ManagerShortCard from '@/components/booking/ManagerShortCard';
import Composer from '@/components/thread/Composer';
import MessageFeed, { type FeedMessage } from '@/components/thread/MessageFeed';
import { ThreadEmpty, ThreadError, ThreadLoading } from '@/components/thread/ThreadState';
import { bookingEventContent } from './bookingEvent';
import { useConversationSession, type SessionSend } from './useConversationSession';

export type Viewer = {
  id: string;
  name: string;
  avatar?: string;
  role: SenderRole;
};

type Filter =
  | { kind: 'all' }
  | { kind: 'booking'; bookingId: string }
  | { kind: 'none' };

type PaneProps = {
  details: ConversationDetails | null;
  viewer: Viewer;
  filter: Filter;
  onFilter?: (filter: Filter) => void;
  lockBookingId?: string;
  fullDialogHref?: string;
  showBack?: boolean;
  onBack?: () => void;
  emptyTitle: string;
  emptyText: string;
  send: SessionSend;
  onConversationBorn?: (message: ThreadMessage) => void;
  now?: Date;
  timeZone?: string;
};

function publicName(value: string | null | undefined): string | undefined {
  if (!value) return undefined;
  const name = value.trim();
  if (name === '' || name.includes('@')) return undefined;
  return name;
}

function bookingHref(id: string, viewerIsClient: boolean): string {
  return viewerIsClient ? `/dashboard/bookings/${id}` : `/manager/bookings/${id}`;
}

function useFaces(messages: ThreadMessage[], viewer: Viewer) {
  const [faces, setFaces] = useState<Record<string, { name?: string; src?: string }>>({});
  const key = [...new Set(messages.map((message) => `${message.senderId}:${message.senderRole}`))].sort().join('|');

  useEffect(() => {
    let cancelled = false;
    const seen = new Set<string>();
    for (const message of messages) {
      if (seen.has(message.senderId) || message.senderId === viewer.id) continue;
      seen.add(message.senderId);
      const staff = message.senderRole === 'manager' || message.senderRole === 'admin';
      const client = message.senderRole === 'client' && viewer.role !== 'client';
      if (!staff && !client) continue;
      const pending = staff
        ? getManagerCard(message.senderId).then((card) => ({
            name: publicName(card.displayName),
            src: card.avatarUrl,
          }))
        : getClientCard(message.senderId).then((card) => ({
            name: publicName(card.displayName),
            src: card.avatarUrl,
          }));
      pending
        .then((face) => {
          if (!cancelled) {
            setFaces((prev) => ({ ...prev, [message.senderId]: face }));
          }
        })
        .catch(() => {});
    }
    return () => {
      cancelled = true;
    };
  }, [key, messages, viewer.id, viewer.role]);

  return faces;
}

export default function ConversationPane({
  details,
  viewer,
  filter,
  onFilter,
  lockBookingId,
  fullDialogHref,
  showBack = false,
  onBack,
  emptyTitle,
  emptyText,
  send,
  onConversationBorn,
  now,
  timeZone: timeZoneProp,
}: PaneProps) {
  const viewerIsClient = viewer.role === 'client';
  const timeZone = timeZoneProp ?? userTimeZone();
  const clock = now ?? new Date();
  const session = useConversationSession({
    conversationId: details?.id ?? null,
    exists: details?.exists === true,
    viewerId: viewer.id,
    viewerIsClient,
    viewerRole: viewer.role,
    clientId: details?.clientId ?? viewer.id,
    clientReadSeq: details?.clientReadSeq ?? 0,
    agencyReadSeq: details?.agencyReadSeq ?? 0,
    bookingId: filter.kind === 'booking' ? filter.bookingId : null,
    withoutBooking: filter.kind === 'none',
    send,
    onConversationBorn,
  });
  const faces = useFaces(session.messages, viewer);
  const [card, setCard] = useState<{ kind: 'manager' | 'client'; id: string } | null>(null);
  const status = presenceLine(session.presence, clock, timeZone);
  const managerName = publicName(details?.header.managerName);
  const title = viewerIsClient
    ? managerName || details?.header.title || 'Турагентство'
    : publicName(details?.clientName) || 'Клиент';
  const eyebrow = viewerIsClient ? (managerName ? 'Ваш менеджер' : null) : 'Клиент';

  const feed: FeedMessage[] = useMemo(() => {
    let previousBooking: string | null | undefined;
    return session.messages.map((message) => {
      const own = message.senderId === viewer.id && message.senderRole !== 'system';
      const face = faces[message.senderId];
      const authorName = own
        ? publicName(viewer.name) || 'Вы'
        : face?.name || publicName(message.senderName) || (message.senderRole === 'client' ? 'Клиент' : message.senderRole === 'system' ? 'Сервис' : 'Менеджер');
      const staffAuthor = !own && (message.senderRole === 'manager' || message.senderRole === 'admin');
      const clientAuthor = !own && message.senderRole === 'client' && !viewerIsClient;
      const open = staffAuthor ? 'manager' : clientAuthor ? 'client' : null;
      const bookingChanged = message.bookingId !== previousBooking;
      previousBooking = message.bookingId;
      const booking = details?.bookings.find((item) => item.id === message.bookingId);
      const showMark = !lockBookingId && bookingChanged && message.bookingId && booking;
      return {
        id: message.id,
        authorId: message.senderId,
        authorName,
        text: message.text,
        createdAt: message.createdAt,
        own,
        status: own ? message.delivery : undefined,
        avatarSrc: own ? viewer.avatar : face?.src,
        onAuthor: open ? () => setCard({ kind: open, id: message.senderId }) : undefined,
        authorLabel: open === 'manager' ? `Карточка менеджера, ${authorName}` : open === 'client' ? `Карточка клиента, ${authorName}` : undefined,
        mark: showMark && booking ? <BookingMark booking={booking} viewerIsClient={viewerIsClient} timeZone={timeZone} /> : undefined,
        content: bookingEventContent(message, viewerIsClient, timeZone),
      };
    });
  }, [details?.bookings, faces, lockBookingId, session.messages, timeZone, viewer.avatar, viewer.id, viewer.name, viewerIsClient]);

  return (
    <div className="flex h-full min-h-0 flex-1 flex-col">
      <header className="flex shrink-0 items-center gap-2 border-b border-sand px-3 py-3 md:px-4">
        {showBack && onBack && (
          <button
            type="button"
            aria-label="Назад к списку чатов"
            className="flex h-10 w-10 shrink-0 cursor-pointer items-center justify-center rounded-full text-dark/70 hover:bg-sand"
            onClick={onBack}
          >
            <ChevronLeft size={22} aria-hidden />
          </button>
        )}
        <Avatar name={title} size="md" />
        <div className="min-w-0 flex-1">
          <p className="truncate font-heading text-sm font-semibold text-dark">{title}</p>
          <p className="truncate text-xs text-warm-gray">
            {session.typingName ? (
              <span className="font-medium text-primary">{session.typingName} печатает…</span>
            ) : (
              status && <span className={session.presence.online ? 'text-olive-dark' : ''}>{status}</span>
            )}
            {(session.typingName || status) && eyebrow ? ' · ' : ''}
            {eyebrow}
            {!viewerIsClient && managerName ? ` · Менеджер: ${managerName}` : ''}
          </p>
        </div>
        {fullDialogHref && (
          <Link to={fullDialogHref} className="shrink-0 text-sm font-medium text-primary hover:underline">
            Весь диалог
          </Link>
        )}
      </header>
      {!lockBookingId && onFilter && (details?.bookings.length ?? 0) > 0 && (
        <div className="flex shrink-0 gap-2 overflow-x-auto border-b border-sand px-3 py-2 md:px-4">
          <FilterChip active={filter.kind === 'all'} onClick={() => onFilter({ kind: 'all' })}>
            Все сообщения
          </FilterChip>
          {details?.bookings.map((booking) => (
            <FilterChip
              key={booking.id}
              active={filter.kind === 'booking' && filter.bookingId === booking.id}
              onClick={() => onFilter({ kind: 'booking', bookingId: booking.id })}
            >
              {chipText(booking, timeZone)}
            </FilterChip>
          ))}
          <FilterChip active={filter.kind === 'none'} onClick={() => onFilter({ kind: 'none' })}>
            Без заявки
          </FilterChip>
        </div>
      )}
      {lockBookingId && (
        <div className="flex shrink-0 items-center justify-between gap-2 border-b border-sand bg-cream px-3 py-2 text-xs text-dark/70 md:px-4">
          <span className="truncate">Сообщения по этой заявке</span>
        </div>
      )}
      {session.loading ? (
        <ThreadLoading />
      ) : session.error ? (
        <ThreadError message={session.error} onRetry={session.reload} />
      ) : (
        <>
          {feed.length === 0 ? (
            <ThreadEmpty title={emptyTitle} text={emptyText} />
          ) : (
            <MessageFeed
              messages={feed}
              now={clock}
              timeZone={timeZone}
              viewerIsClient={viewerIsClient}
              newFromId={session.newFromId}
              hasMoreBefore={session.hasMoreBefore}
              loadingOlder={session.loadingOlder}
              onLoadOlder={session.loadOlder}
              onRetry={session.retry}
            />
          )}
        </>
      )}
      <Composer
        value={session.draft}
        onChange={session.changeDraft}
        onSubmit={session.sendDraft}
        autoFocus={!showBack}
      />
      {card?.kind === 'manager' && (
        <ManagerShortCard userId={card.id} onClose={() => setCard(null)} loadCard={getManagerCard} />
      )}
      {card?.kind === 'client' && (
        <ClientShortCard clientId={card.id} onClose={() => setCard(null)} loadCard={getClientCard} />
      )}
    </div>
  );
}

function FilterChip({
  active,
  onClick,
  children,
}: {
  active: boolean;
  onClick: () => void;
  children: string;
}) {
  return (
    <button
      type="button"
      aria-pressed={active}
      onClick={onClick}
      className={`shrink-0 cursor-pointer rounded-full border px-3 py-1 text-xs font-medium ${
        active ? 'border-primary bg-primary text-white' : 'border-sand bg-white text-dark/70 hover:bg-sand'
      }`}
    >
      {children}
    </button>
  );
}

function chipText(booking: ConversationBooking, timeZone: string): string {
  const when = new Intl.DateTimeFormat('ru-RU', { timeZone, day: 'numeric', month: 'long' }).format(
    new Date(booking.createdAt),
  );
  return `Заявка · ${when}`;
}

function BookingMark({
  booking,
  viewerIsClient,
  timeZone,
}: {
  booking: ConversationBooking;
  viewerIsClient: boolean;
  timeZone: string;
}) {
  const when = new Intl.DateTimeFormat('ru-RU', {
    timeZone,
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  }).format(new Date(booking.createdAt));
  const status = bookingStatusLabel(booking.status);
  return (
    <div className="flex justify-center">
      <Link
        to={bookingHref(booking.id, viewerIsClient)}
        className="rounded-full border border-sand bg-white px-3 py-1 text-xs font-medium text-primary"
      >
        Заявка · {when}
        {status ? ` · ${status}` : ''}
      </Link>
    </div>
  );
}
