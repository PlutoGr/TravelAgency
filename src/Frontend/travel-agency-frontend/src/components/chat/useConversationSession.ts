import { useCallback, useEffect, useRef, useState } from 'react';
import {
  ensureChatConnected,
  getConversationMessages,
  joinConversation,
  leaveConversation,
  markConversationRead,
  notifyTyping,
  subscribeChat,
  type MessageQuery,
} from '@/api/chat';
import {
  canSendTyping,
  firstUnreadId,
  isOwnMessage,
  maxSeq,
  minSeq,
  newClientMessageId,
  otherSide,
  upsertAll,
  upsertMessage,
  withReadState,
  type PresenceView,
  type SenderRole,
  type ThreadMessage,
} from '@/api/chatModel';
import { earliestBookingMessage, isBookingCreatedMessage } from './bookingJump';

const SEND_TIMEOUT_MS = 15_000;
const TYPING_HIDE_MS = 5_000;
const CATCH_UP_PAGES = 20;

export type SessionSend = (input: {
  clientMessageId: string;
  text: string;
  bookingId?: string | null;
}) => Promise<ThreadMessage>;

type SessionOptions = {
  conversationId: string | null;
  exists: boolean;
  viewerId: string;
  viewerIsClient: boolean;
  viewerRole: SenderRole;
  clientId: string;
  clientReadSeq: number;
  agencyReadSeq: number;
  bookingId?: string | null;
  withoutBooking?: boolean;
  send: SessionSend;
  onConversationBorn?: (message: ThreadMessage) => void;
  onBeforeLoadOlder?: () => void;
};

function visibleIn(options: SessionOptions, message: ThreadMessage): boolean {
  if (options.bookingId) return message.bookingId === options.bookingId;
  if (options.withoutBooking) return message.bookingId == null;
  return true;
}

function fullThread(options: SessionOptions): boolean {
  return !options.bookingId && !options.withoutBooking;
}

function queryOf(options: SessionOptions, extra: MessageQuery = {}): MessageQuery {
  return {
    ...extra,
    ...(options.bookingId ? { bookingId: options.bookingId } : {}),
    ...(options.withoutBooking ? { withoutBooking: true } : {}),
  };
}

export function useConversationSession(options: SessionOptions) {
  const optionsRef = useRef(options);
  optionsRef.current = options;
  const [messages, setMessages] = useState<ThreadMessage[]>([]);
  const [loading, setLoading] = useState(false);
  const [loadingOlder, setLoadingOlder] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [hasMoreBefore, setHasMoreBefore] = useState(false);
  const [newFromId, setNewFromId] = useState<string | null>(null);
  const [draft, setDraft] = useState('');
  const [typingName, setTypingName] = useState<string | null>(null);
  const [presence, setPresence] = useState<PresenceView>({ known: false, online: false, lastSeenAt: null });
  const [reloadToken, setReloadToken] = useState(0);
  const [ready, setReady] = useState(false);
  const messagesRef = useRef(messages);
  messagesRef.current = messages;
  const hasMoreBeforeRef = useRef(false);
  const olderInFlight = useRef(0);
  const historyToken = useRef(0);
  const locateGen = useRef(0);
  const cursors = useRef({ agency: options.agencyReadSeq, client: options.clientReadSeq });
  const boundaryFor = useRef<string | null>(null);
  const timers = useRef<number[]>([]);
  const typingTimer = useRef<number | null>(null);
  const lastTyping = useRef(0);
  const joinedId = useRef<string | null>(null);

  const apply = useCallback((list: ThreadMessage[]) => {
    const { viewerId, viewerIsClient } = optionsRef.current;
    return withReadState(list, viewerId, viewerIsClient, cursors.current.agency, cursors.current.client);
  }, []);

  const remember = useCallback((next: ThreadMessage[]) => {
    const stamped = apply(next);
    messagesRef.current = stamped;
    setMessages(stamped);
    return stamped;
  }, [apply]);

  const markSeen = useCallback((seq: number) => {
    const current = optionsRef.current;
    const id = current.conversationId;
    if (!id || seq <= 0) return;
    const cursor = current.viewerIsClient ? cursors.current.client : cursors.current.agency;
    if (seq <= cursor) return;
    void markConversationRead(id, seq)
      .then((state) => {
        cursors.current = {
          agency: Math.max(cursors.current.agency, state.agencyReadSeq),
          client: Math.max(cursors.current.client, state.clientReadSeq),
        };
        remember(messagesRef.current);
      })
      .catch(() => {});
  }, [remember]);

  useEffect(() => {
    cursors.current = {
      agency: Math.max(cursors.current.agency, options.agencyReadSeq),
      client: Math.max(cursors.current.client, options.clientReadSeq),
    };
    if (messagesRef.current.length > 0) remember(messagesRef.current);
  }, [options.agencyReadSeq, options.clientReadSeq, remember]);

  useEffect(() => {
    void ensureChatConnected();
    return subscribeChat({
      onMessage: (conversationId, message) => {
        const current = optionsRef.current;
        if (conversationId !== current.conversationId || !visibleIn(current, message)) return;
        remember(upsertMessage(messagesRef.current, message));
        if (fullThread(current) && otherSide(message, current.viewerIsClient, current.viewerId)) {
          markSeen(message.seq);
        }
      },
      onRead: (conversationId, side, seq) => {
        if (conversationId !== optionsRef.current.conversationId) return;
        if (side === 'agency') cursors.current.agency = Math.max(cursors.current.agency, seq);
        if (side === 'client') cursors.current.client = Math.max(cursors.current.client, seq);
        remember(messagesRef.current);
      },
      onTyping: (conversationId, side, authorName) => {
        const current = optionsRef.current;
        if (conversationId !== current.conversationId) return;
        const fromOther = current.viewerIsClient ? side !== 'client' : side === 'client';
        if (!fromOther) return;
        const name = authorName.trim() || (current.viewerIsClient ? 'Менеджер' : 'Клиент');
        setTypingName(name);
        if (typingTimer.current != null) window.clearTimeout(typingTimer.current);
        typingTimer.current = window.setTimeout(() => setTypingName(null), TYPING_HIDE_MS);
      },
      onPresence: (subject, online, lastSeenAt) => {
        const current = optionsRef.current;
        const match = current.viewerIsClient ? subject === 'agency' : subject === current.clientId;
        if (!match) return;
        setPresence({ known: true, online, lastSeenAt });
      },
      onReconnected: () => {
        const current = optionsRef.current;
        if (!current.conversationId || !current.exists) return;
        const conversationId = current.conversationId;
        void (async () => {
          let afterSeq = maxSeq(messagesRef.current);
          for (let pageNo = 0; pageNo < CATCH_UP_PAGES; pageNo += 1) {
            if (optionsRef.current.conversationId !== conversationId) return;
            const page = await getConversationMessages(conversationId, queryOf(optionsRef.current, { afterSeq }));
            if (optionsRef.current.conversationId !== conversationId) return;
            remember(upsertAll(messagesRef.current, page.messages));
            if (!page.hasMoreAfter) return;
            const nextSeq = maxSeq(messagesRef.current);
            if (nextSeq <= afterSeq) return;
            afterSeq = nextSeq;
          }
        })().catch(() => {});
      },
    });
  }, [markSeen, remember]);

  useEffect(() => {
    const id = options.conversationId;
    if (!id || !options.exists) {
      if (joinedId.current) {
        void leaveConversation(joinedId.current);
        joinedId.current = null;
      }
      return;
    }
    let cancelled = false;
    void joinConversation(id)
      .then(() => {
        if (!cancelled) joinedId.current = id;
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [options.conversationId, options.exists]);

  useEffect(() => {
    const id = options.conversationId;
    if (!id || !options.exists) {
      setLoading(false);
      setError(null);
      setReady(true);
      hasMoreBeforeRef.current = false;
      if (!options.exists) setMessages([]);
      return;
    }
    let cancelled = false;
    setReady(false);
    setLoading(messagesRef.current.length === 0);
    setError(null);
    void getConversationMessages(id, queryOf(options))
      .then((page) => {
        if (cancelled) return;
        const current = optionsRef.current;
        const matches = (item: ThreadMessage) => {
          if (current.bookingId) return item.bookingId === current.bookingId;
          if (current.withoutBooking) return !item.bookingId;
          return true;
        };
        const arrived = new Set(
          page.messages.map((item) => item.clientMessageId).filter((item): item is string => Boolean(item)),
        );
        const keep = messagesRef.current.filter(
          (item) =>
            matches(item) &&
            item.clientMessageId != null &&
            !arrived.has(item.clientMessageId),
        );
        const stamped = remember(upsertAll(page.messages, keep));
        hasMoreBeforeRef.current = page.hasMoreBefore;
        setHasMoreBefore(page.hasMoreBefore);
        setReady(true);
        if (boundaryFor.current !== id) {
          boundaryFor.current = id;
          const readSeq = options.viewerIsClient ? options.clientReadSeq : options.agencyReadSeq;
          setNewFromId(firstUnreadId(stamped, options.viewerIsClient, options.viewerId, readSeq));
        }
        const last = maxSeq(stamped);
        const cursor = options.viewerIsClient ? options.clientReadSeq : options.agencyReadSeq;
        if (fullThread(options) && last > cursor) {
          void markConversationRead(id, last)
            .then((state) => {
              cursors.current = { agency: state.agencyReadSeq, client: state.clientReadSeq };
              remember(messagesRef.current);
            })
            .catch(() => {});
        }
      })
      .catch(() => {
        if (!cancelled) {
          setError('Не удалось загрузить переписку');
          setReady(true);
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [
    options.conversationId,
    options.exists,
    options.bookingId,
    options.withoutBooking,
    options.viewerId,
    options.viewerIsClient,
    reloadToken,
    remember,
  ]);

  useEffect(() => () => {
    timers.current.forEach((timer) => window.clearTimeout(timer));
    if (typingTimer.current != null) window.clearTimeout(typingTimer.current);
    if (joinedId.current) void leaveConversation(joinedId.current);
  }, []);

  const changeDraft = useCallback((value: string) => {
    setDraft(value);
    const id = optionsRef.current.conversationId;
    if (!id || value.trim() === '') return;
    const now = Date.now();
    if (!canSendTyping(lastTyping.current, now)) return;
    lastTyping.current = now;
    void notifyTyping(id);
  }, []);

  const deliver = useCallback(async (clientMessageId: string, text: string) => {
    const current = optionsRef.current;
    const draftMessage: ThreadMessage = {
      id: `local:${clientMessageId}`,
      conversationId: current.conversationId ?? '',
      seq: 0,
      clientMessageId,
      bookingId: current.bookingId ?? null,
      senderId: current.viewerId,
      senderName: '',
      senderRole: current.viewerRole,
      text,
      kind: 'Human',
      createdAt: new Date().toISOString(),
      delivery: 'sending',
    };
    remember(upsertMessage(messagesRef.current, draftMessage));
    let timedOut = false;
    const timer = window.setTimeout(() => {
      timedOut = true;
      const currentList = messagesRef.current.map((item) =>
        item.clientMessageId === clientMessageId && item.delivery === 'sending'
          ? { ...item, delivery: 'failed' as const }
          : item,
      );
      remember(currentList);
    }, SEND_TIMEOUT_MS);
    timers.current.push(timer);
    try {
      const saved = await current.send({
        clientMessageId,
        text,
        bookingId: current.bookingId,
      });
      window.clearTimeout(timer);
      if (timedOut && saved.seq > 0) {
        remember(upsertMessage(messagesRef.current, { ...saved, delivery: 'sent' }));
      } else if (!timedOut) {
        remember(upsertMessage(messagesRef.current, { ...saved, delivery: 'sent' }));
      }
      if (!current.exists || !current.conversationId) current.onConversationBorn?.(saved);
    } catch {
      window.clearTimeout(timer);
      const failed = messagesRef.current.map((item) =>
        item.clientMessageId === clientMessageId && (item.delivery === 'sending' || item.id.startsWith('local:'))
          ? { ...item, delivery: 'failed' as const }
          : item,
      );
      remember(failed);
    }
  }, [remember]);

  const sendDraft = useCallback(() => {
    const text = draft.trim();
    if (text === '') return;
    setDraft('');
    void deliver(newClientMessageId(), text);
  }, [deliver, draft]);

  const retry = useCallback((id: string) => {
    const message = messagesRef.current.find((item) => item.id === id);
    if (!message?.clientMessageId) return;
    void deliver(message.clientMessageId, message.text);
  }, [deliver]);

  const inflightOlder = useRef(new Map<number, Promise<unknown>>());

  const fetchOlder = useCallback((conversationId: string, beforeSeq: number) => {
    const existing = inflightOlder.current.get(beforeSeq);
    if (existing) return existing;
    optionsRef.current.onBeforeLoadOlder?.();
    const token = ++historyToken.current;
    olderInFlight.current += 1;
    setLoadingOlder(true);
    const promise = getConversationMessages(conversationId, queryOf(optionsRef.current, { beforeSeq }))
      .then((page) => {
        remember(upsertAll(page.messages, messagesRef.current));
        if (token === historyToken.current) {
          hasMoreBeforeRef.current = page.hasMoreBefore;
          setHasMoreBefore(page.hasMoreBefore);
        }
        return page;
      })
      .finally(() => {
        if (inflightOlder.current.get(beforeSeq) === promise) inflightOlder.current.delete(beforeSeq);
        olderInFlight.current = Math.max(0, olderInFlight.current - 1);
        if (olderInFlight.current === 0) setLoadingOlder(false);
      });
    inflightOlder.current.set(beforeSeq, promise);
    return promise;
  }, [remember]);

  const loadOlder = useCallback(() => {
    const current = optionsRef.current;
    const beforeSeq = minSeq(messagesRef.current);
    if (!current.conversationId || beforeSeq == null) return;
    void fetchOlder(current.conversationId, beforeSeq).catch(() => {});
  }, [fetchOlder]);

  const locateBooking = useCallback(async (bookingId: string): Promise<string | null | undefined> => {
    const gen = ++locateGen.current;
    const readyCard = messagesRef.current.find((message) => isBookingCreatedMessage(message, bookingId));
    if (readyCard) return readyCard.id;

    const conversationId = optionsRef.current.conversationId;
    if (conversationId) {
      while (locateGen.current === gen) {
        if (!hasMoreBeforeRef.current) break;
        const beforeSeq = minSeq(messagesRef.current);
        if (beforeSeq == null) break;
        try {
          await fetchOlder(conversationId, beforeSeq);
          if (locateGen.current !== gen) return undefined;
          const card = messagesRef.current.find((message) => isBookingCreatedMessage(message, bookingId));
          if (card) return card.id;
          const nextSeq = minSeq(messagesRef.current);
          if (nextSeq == null || nextSeq >= beforeSeq) break;
        } catch {
          if (locateGen.current !== gen) return undefined;
          const card = messagesRef.current.find((message) => isBookingCreatedMessage(message, bookingId));
          if (card) return card.id;
          return null;
        }
      }
    }
    if (locateGen.current !== gen) return undefined;
    return earliestBookingMessage(messagesRef.current, bookingId)?.id ?? null;
  }, [fetchOlder]);

  return {
    messages,
    loading,
    ready,
    loadingOlder,
    error,
    hasMoreBefore,
    newFromId,
    draft,
    changeDraft,
    sendDraft,
    retry,
    loadOlder,
    locateBooking,
    typingName,
    presence,
    reload: () => setReloadToken((value) => value + 1),
  };
}

export function failedRetryId(messages: ThreadMessage[], viewerId: string): string | null {
  return messages.find((message) => isOwnMessage(message, viewerId) && message.delivery === 'failed')?.id ?? null;
}
