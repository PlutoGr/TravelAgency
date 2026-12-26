import { useEffect, useMemo, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { ChevronLeft, Search } from 'lucide-react';
import { getMediaFileStatuses } from '@/api/chatAttachment';
import { getClientCard } from '@/api/clientCards';
import { getManagerCard } from '@/api/managerCard';
import {
  bookingStatusLabel,
  presenceLine,
  userTimeZone,
  type ConversationBooking,
  type ConversationDetails,
  type ScanStatus,
  type SenderRole,
  type ThreadMessage,
} from '@/api/chatModel';
import { Avatar } from '@/components/ui';
import ClientShortCard from '@/components/booking/ClientShortCard';
import ManagerShortCard from '@/components/booking/ManagerShortCard';
import Composer from '@/components/thread/Composer';
import MessageFeed, { type FeedHighlight, type FeedMessage, type MessageFeedHandle } from '@/components/thread/MessageFeed';
import ThreadDropSurface from '@/components/thread/ThreadDropSurface';
import { ThreadEmpty, ThreadError, ThreadLoading } from '@/components/thread/ThreadState';
import { bookingEventContent } from './bookingEvent';
import BookingJumpMenu from './BookingJumpMenu';
import { BOOKING_JUMP_HIGHLIGHT_MS } from './bookingJump';
import { DialogSearchBar } from './DialogSearchBar';
import { useChatViewportLock } from './useChatViewportLock';
import { useDialogSearch } from './useDialogSearch';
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
  lockBookingId?: string;
  fullDialogHref?: string;
  jumpBookingId?: string | null;
  onJumpSettled?: () => void;
  showBack?: boolean;
  onBack?: () => void;
  emptyTitle: string;
  emptyText: string;
  seedSearch?: string | null;
  send: SessionSend;
  onConversationBorn?: (message: ThreadMessage) => void;
  now?: Date;
  timeZone?: string;
};

const JUMP_MISSED = 'Начало этой заявки в переписке не найдено';
const SCAN_POLL_MS = 3000;
const SCAN_STALL_MS = 120000;

function useFinePointer(): boolean {
  const [fine, setFine] = useState(() => {
    if (typeof window.matchMedia !== 'function') return false;
    return window.matchMedia('(hover: hover) and (pointer: fine)').matches;
  });
  useEffect(() => {
    if (typeof window.matchMedia !== 'function') return;
    const query = window.matchMedia('(hover: hover) and (pointer: fine)');
    const apply = () => setFine(query.matches);
    apply();
    query.addEventListener('change', apply);
    return () => query.removeEventListener('change', apply);
  }, []);
  return fine;
}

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

function useHeaderFace(details: ConversationDetails | null, viewerIsClient: boolean) {
  const clientId = details?.clientId ?? '';
  const managerId = details?.header.managerId ?? '';
  const key = viewerIsClient ? `manager:${managerId}` : `client:${clientId}`;
  const [face, setFace] = useState<{ key: string; src?: string }>({ key: '' });

  useEffect(() => {
    let cancelled = false;
    const pending = viewerIsClient
      ? managerId
        ? getManagerCard(managerId).then((card) => card.avatarUrl)
        : null
      : clientId
        ? getClientCard(clientId).then((card) => card.avatarUrl)
        : null;
    if (!pending) return;
    pending
      .then((avatarUrl) => {
        if (!cancelled) setFace({ key, src: avatarUrl || undefined });
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [clientId, key, managerId, viewerIsClient]);

  return face.key === key ? face.src : undefined;
}

export default function ConversationPane({
  details,
  viewer,
  filter,
  lockBookingId,
  fullDialogHref,
  jumpBookingId = null,
  onJumpSettled,
  showBack = false,
  onBack,
  emptyTitle,
  emptyText,
  seedSearch = null,
  send,
  onConversationBorn,
  now,
  timeZone: timeZoneProp,
}: PaneProps) {
  const viewerIsClient = viewer.role === 'client';
  const timeZone = timeZoneProp ?? userTimeZone();
  const clock = now ?? new Date();
  const feedRef = useRef<MessageFeedHandle | null>(null);
  const searchButtonRef = useRef<HTMLButtonElement>(null);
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
    onBeforeLoadOlder: () => feedRef.current?.captureOlderAnchor(),
  });
  const faces = useFaces(session.messages, viewer);
  const headerSrc = useHeaderFace(details, viewerIsClient);
  useChatViewportLock(true);
  const dialogSearch = useDialogSearch({
    conversationId: details?.id ?? null,
    exists: details?.exists === true,
    filter: {
      bookingId: filter.kind === 'booking' ? filter.bookingId : null,
      withoutBooking: filter.kind === 'none',
    },
    seed: seedSearch,
    showAround: session.showAround,
    cancelLocate: session.cancelLocate,
    reload: session.reload,
  });
  const [highlight, setHighlight] = useState<FeedHighlight | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [queuedJump, setQueuedJump] = useState<string | null>(null);
  const request = useRef(0);
  const { ready, loading, error, locateBooking, patchScan } = session;
  const finePointer = useFinePointer();
  const pendingSince = useRef(new Map<string, number>());
  const [stalledIds, setStalledIds] = useState<Record<string, true>>({});
  const pendingIds = session.messages.flatMap((message) =>
    (message.attachments ?? []).filter((item) => item.scanStatus === 'pending').map((item) => item.mediaId),
  );
  const unknownIds = session.messages.flatMap((message) =>
    (message.attachments ?? []).filter((item) => item.scanStatus === 'unknown').map((item) => item.mediaId),
  );
  const pendingKey = pendingIds.slice().sort().join(',');
  const unknownKey = unknownIds.slice().sort().join(',');
  const pendingKeyRef = useRef(pendingKey);
  const unknownKeyRef = useRef(unknownKey);
  pendingKeyRef.current = pendingKey;
  unknownKeyRef.current = unknownKey;
  const alive = useRef(true);
  const hasPending = pendingIds.some((id) => !stalledIds[id]) || unknownIds.length > 0;

  const applyScan = (updates: { id: string; scanStatus: ScanStatus }[]) => {
    if (updates.length > 0) patchScan(updates);
  };

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  useEffect(() => {
    const now = Date.now();
    const live = new Set(pendingKey === '' ? [] : pendingKey.split(','));
    for (const id of [...pendingSince.current.keys()]) {
      if (!live.has(id)) pendingSince.current.delete(id);
    }
    for (const id of live) {
      if (!pendingSince.current.has(id)) pendingSince.current.set(id, now);
    }
  }, [pendingKey]);

  useEffect(() => {
    if (!hasPending) return;
    let stopped = false;
    let inflight = false;
    const markStalled = () => {
      const now = Date.now();
      const pending = new Set(pendingKeyRef.current === '' ? [] : pendingKeyRef.current.split(','));
      setStalledIds((prev) => {
        let changed = false;
        const next = { ...prev };
        for (const [id, started] of pendingSince.current) {
          if (!pending.has(id)) continue;
          if (now - started >= SCAN_STALL_MS && !next[id]) {
            next[id] = true;
            changed = true;
          }
        }
        return changed ? next : prev;
      });
    };
    const tick = () => {
      if (stopped || inflight || document.hidden) return;
      markStalled();
      const unknown = new Set(unknownKeyRef.current === '' ? [] : unknownKeyRef.current.split(','));
      const ids = (feedRef.current?.visiblePendingIds() ?? []).filter((id) => {
        if (unknown.has(id)) return true;
        const started = pendingSince.current.get(id);
        return started == null || Date.now() - started < SCAN_STALL_MS;
      });
      if (ids.length === 0) return;
      inflight = true;
      void getMediaFileStatuses(ids)
        .then((updates) => {
          if (alive.current) applyScan(updates);
        })
        .catch(() => {})
        .finally(() => {
          inflight = false;
        });
    };
    const poll = window.setInterval(tick, SCAN_POLL_MS);
    const stall = window.setInterval(markStalled, 1000);
    const onVisible = () => {
      if (!document.hidden) tick();
    };
    document.addEventListener('visibilitychange', onVisible);
    return () => {
      stopped = true;
      window.clearInterval(poll);
      window.clearInterval(stall);
      document.removeEventListener('visibilitychange', onVisible);
    };
  }, [hasPending, patchScan]);

  const retryScan = (id: string) => {
    if (pendingIds.includes(id) || stalledIds[id]) {
      pendingSince.current.set(id, Date.now());
      setStalledIds((prev) => {
        if (!prev[id]) return prev;
        const next = { ...prev };
        delete next[id];
        return next;
      });
    }
    void getMediaFileStatuses([id])
      .then((updates) => {
        if (alive.current) applyScan(updates);
      })
      .catch(() => {});
  };
  const [card, setCard] = useState<{ kind: 'manager' | 'client'; id: string } | null>(null);
  const searchWasOpen = useRef(false);
  const status = presenceLine(session.presence, clock, timeZone);
  const managerName = publicName(details?.header.managerName);
  const title = viewerIsClient
    ? managerName || details?.header.title || 'Турагентство'
    : publicName(details?.clientName) || 'Клиент';
  const eyebrow = viewerIsClient ? (managerName ? 'Ваш менеджер' : null) : 'Клиент';
  const headerCard =
    viewerIsClient && details?.header.managerId
      ? { kind: 'manager' as const, id: details.header.managerId }
      : !viewerIsClient && details?.clientId
        ? { kind: 'client' as const, id: details.clientId }
        : null;
  const headerLabel =
    headerCard?.kind === 'manager' ? `Карточка менеджера, ${title}` : headerCard ? `Карточка клиента, ${title}` : undefined;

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
        clientMessageId: message.clientMessageId,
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
        files: (message.attachments ?? []).map((item) => ({
          id: item.mediaId,
          name: item.fileName,
          sizeBytes: item.sizeBytes,
          contentType: item.contentType,
          kind: item.kind,
          scanStatus: item.scanStatus === 'pending' && stalledIds[item.mediaId] ? 'stalled' : item.scanStatus,
        })),
        content: bookingEventContent(message, viewerIsClient, timeZone),
      };
    });
  }, [details?.bookings, faces, lockBookingId, session.messages, stalledIds, timeZone, viewer.avatar, viewer.id, viewer.name, viewerIsClient]);

  useEffect(() => {
    if (!highlight) return;
    const token = highlight.token;
    const timer = window.setTimeout(() => {
      setHighlight((current) => (current?.token === token ? null : current));
    }, BOOKING_JUMP_HIGHLIGHT_MS);
    return () => window.clearTimeout(timer);
  }, [highlight]);

  useEffect(() => {
    if (!jumpBookingId || !ready || loading || error || lockBookingId) return;
    const bookingId = jumpBookingId;
    const requestId = ++request.current;
    let cancelled = false;
    void locateBooking(bookingId).then((result) => {
      if (cancelled || request.current !== requestId || result === undefined) return;
      if (result) {
        setNotice(null);
        setHighlight((current) => ({ id: result, token: (current?.token ?? 0) + 1 }));
      } else {
        setHighlight(null);
        setNotice(JUMP_MISSED);
      }
      onJumpSettled?.();
    });
    return () => {
      cancelled = true;
    };
  }, [error, jumpBookingId, loading, locateBooking, lockBookingId, onJumpSettled, ready]);

  useEffect(() => {
    if (!queuedJump || !ready || loading || error || lockBookingId) return;
    const bookingId = queuedJump;
    const requestId = ++request.current;
    let cancelled = false;
    void locateBooking(bookingId).then((result) => {
      if (cancelled || request.current !== requestId) return;
      if (result === undefined) {
        setQueuedJump((current) => (current === bookingId ? null : current));
        return;
      }
      if (result) {
        setNotice(null);
        setHighlight((current) => ({ id: result, token: (current?.token ?? 0) + 1 }));
      } else {
        setHighlight(null);
        setNotice(JUMP_MISSED);
      }
      setQueuedJump((current) => (current === bookingId ? null : current));
      if (jumpBookingId) onJumpSettled?.();
    });
    return () => {
      cancelled = true;
    };
  }, [error, jumpBookingId, loading, locateBooking, lockBookingId, onJumpSettled, queuedJump, ready]);

  useEffect(() => {
    if (searchWasOpen.current && !dialogSearch.open) {
      searchButtonRef.current?.focus();
    }
    searchWasOpen.current = dialogSearch.open;
  }, [dialogSearch.open]);

  return (
    <ThreadDropSurface enabled={finePointer} onFiles={session.addFiles}>
      {dialogSearch.open ? (
        <DialogSearchBar search={dialogSearch} openerRef={searchButtonRef} />
      ) : (
        <header className="relative flex shrink-0 items-center gap-1.5 border-b border-sand px-2 py-2 md:gap-2 md:px-3">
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
          {headerCard ? (
            <button
              type="button"
              aria-label={headerLabel}
              className="flex min-w-0 flex-1 cursor-pointer items-center gap-1.5 rounded-xl px-1 py-0.5 text-left hover:bg-sand md:gap-2"
              onClick={() => setCard(headerCard)}
            >
              <Avatar name={title} src={headerSrc} size="md" />
              <span className="min-w-0 flex-1">
                <span className="block truncate font-heading text-sm font-semibold text-dark">{title}</span>
                <span className="block truncate text-xs text-warm-gray">
                  {session.typingName ? (
                    <span className="font-medium text-primary">{session.typingName} печатает…</span>
                  ) : (
                    status && <span className={session.presence.online ? 'text-olive-dark' : ''}>{status}</span>
                  )}
                  {(session.typingName || status) && eyebrow ? ' · ' : ''}
                  {eyebrow}
                  {!viewerIsClient && managerName ? ` · Менеджер: ${managerName}` : ''}
                </span>
              </span>
            </button>
          ) : (
            <>
              <Avatar name={title} src={headerSrc} size="md" />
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
            </>
          )}
          {!lockBookingId && (
            <BookingJumpMenu
              bookings={details?.bookings ?? []}
              timeZone={timeZone}
              onSelect={(bookingId) => {
                setNotice(null);
                setQueuedJump(bookingId);
              }}
            />
          )}
          {details?.exists && details.id && (
            <button
              ref={searchButtonRef}
              type="button"
              aria-label="Поиск в диалоге"
              title="Поиск в диалоге"
              className="flex h-10 w-10 shrink-0 cursor-pointer items-center justify-center rounded-full text-dark/70 hover:bg-sand"
              onClick={() => dialogSearch.openSearch()}
            >
              <Search size={20} aria-hidden />
            </button>
          )}
          {fullDialogHref && (
            <Link to={fullDialogHref} className="shrink-0 px-1 text-sm font-medium text-primary hover:underline">
              Весь диалог
            </Link>
          )}
        </header>
      )}
      {notice && !lockBookingId && (
        <div className="flex shrink-0 justify-center border-b border-sand bg-cream px-3 py-2" role="status">
          <span className="text-center text-xs text-dark/70">{notice}</span>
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
              hasMoreAfter={session.hasMoreAfter}
              loadingNewer={session.loadingNewer}
              onLoadNewer={session.loadNewer}
              onRetry={session.retry}
              onRetryScan={retryScan}
              highlight={highlight}
              searchQuery={dialogSearch.open ? dialogSearch.query.trim() : ''}
              searchCurrentId={dialogSearch.open ? dialogSearch.currentId : null}
              captureRef={feedRef}
            />
          )}
        </>
      )}
      <Composer
        value={session.draft}
        onChange={session.changeDraft}
        onSubmit={session.sendDraft}
        disabled={session.sending}
        autoFocus={!showBack && !dialogSearch.open}
        notice={session.fileNotice}
        attachments={session.files.map((item) => ({
          key: item.key,
          name: item.name,
          sizeBytes: item.sizeBytes,
          contentType: item.contentType,
          file: item.file,
          phase: item.phase,
          progress: item.progress,
          error: item.error,
          canRetry: item.canRetry,
          sendAs: item.sendAs,
          switchable: item.switchable,
        }))}
        sendAs={session.sendAs}
        grouped={session.grouped}
        onPickFiles={session.addFiles}
        onRemoveAttachment={session.removeFile}
        onRetryAttachment={session.retryFile}
        onChangeSendMode={session.setBatchSendMode}
        onChangeGrouped={session.setGroupedMode}
      />
      {card?.kind === 'manager' && (
        <ManagerShortCard userId={card.id} onClose={() => setCard(null)} loadCard={getManagerCard} />
      )}
      {card?.kind === 'client' && (
        <ClientShortCard clientId={card.id} onClose={() => setCard(null)} loadCard={getClientCard} />
      )}
    </ThreadDropSurface>
  );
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
