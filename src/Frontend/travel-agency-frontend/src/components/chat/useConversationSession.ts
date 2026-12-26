import { useCallback, useEffect, useRef, useState } from 'react';
import {
  ensureChatConnected,
  getConversationMessages,
  isCanceled,
  joinConversation,
  leaveConversation,
  markConversationRead,
  notifyTyping,
  subscribeChat,
  type MessageQuery,
  type SendBody,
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
  withScanStatuses,
  type PresenceView,
  type ScanStatus,
  type SenderRole,
  type ThreadAttachment,
  type ThreadMessage,
} from '@/api/chatModel';
import { earliestBookingMessage, isBookingCreatedMessage } from './bookingJump';
import {
  composerDraftEpoch,
  draftKey,
  settleDeliveredComposerMessage,
  enqueueComposerFiles,
  readComposerDraft,
  removeComposerFile,
  releaseHeldAttachments,
  resetComposerSendOptions,
  restoreOutgoingAttachments,
  retryComposerFile,
  setComposerBatchSendMode,
  setComposerGrouped,
  sameComposerRetry,
  subscribeComposerDraft,
  takeOutgoing,
  writeComposerNotice,
  writeComposerRetry,
  writeComposerText,
  type ChatSendAs,
  type ComposerFile,
} from '@/store/composerDraft';
import { CHAT_ATTACHMENTS_PER_MESSAGE } from '@/utils/media';

const SEND_TIMEOUT_MS = 15_000;
const BATCH_SEND_FAILED = 'Не удалось отправить все файлы. Отправьте ещё раз.';
const TYPING_HIDE_MS = 5_000;
const CATCH_UP_PAGES = 20;

export type SessionSend = (input: SendBody) => Promise<ThreadMessage>;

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

function confirmedByClientId(list: ThreadMessage[], clientMessageId: string): ThreadMessage | undefined {
  return list.find(
    (item) =>
      item.clientMessageId === clientMessageId &&
      !item.id.startsWith('local:') &&
      item.delivery !== 'failed' &&
      item.delivery !== 'sending',
  );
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
  const [hasMoreAfter, setHasMoreAfter] = useState(false);
  const [loadingNewer, setLoadingNewer] = useState(false);
  const [newFromId, setNewFromId] = useState<string | null>(null);
  const bucket = draftKey(options.conversationId, options.clientId);
  const [draft, setDraft] = useState(() => readComposerDraft(bucket).text);
  const [files, setFiles] = useState<ComposerFile[]>(() => readComposerDraft(bucket).files);
  const [fileNotice, setFileNotice] = useState<string | null>(() => readComposerDraft(bucket).notice);
  const [sendAs, setSendAs] = useState<ChatSendAs>(() => readComposerDraft(bucket).sendAs);
  const [grouped, setGrouped] = useState(() => readComposerDraft(bucket).grouped);
  const [sending, setSending] = useState(false);
  const [typingName, setTypingName] = useState<string | null>(null);
  const [presence, setPresence] = useState<PresenceView>({ known: false, online: false, lastSeenAt: null });
  const [reloadToken, setReloadToken] = useState(0);
  const [ready, setReady] = useState(false);
  const messagesRef = useRef(messages);
  messagesRef.current = messages;
  const hasMoreBeforeRef = useRef(false);
  const hasMoreAfterRef = useRef(false);
  const olderInFlight = useRef(0);
  const windowGen = useRef(0);
  const locateGen = useRef(0);
  const aroundGen = useRef(0);
  const aroundAbort = useRef<AbortController | null>(null);
  const aroundPending = useRef(false);
  const deferredLoadError = useRef(false);
  const windowEndSeq = useRef(0);

  const bumpWindow = useCallback(() => {
    windowGen.current += 1;
    return windowGen.current;
  }, []);
  const cursors = useRef({ agency: options.agencyReadSeq, client: options.clientReadSeq });
  const boundaryFor = useRef<string | null>(null);
  const timers = useRef<number[]>([]);
  const typingTimer = useRef<number | null>(null);
  const lastTyping = useRef(0);
  const joinedId = useRef<string | null>(null);
  const sendingBatch = useRef(false);
  const batchClientIds = useRef(new Set<string>());
  const pendingBirthIds = useRef(new Set<string>());
  const pendingBorn = useRef<ThreadMessage | null>(null);

  const settleSaved = useCallback((messages: ThreadMessage[]) => {
    const current = optionsRef.current;
    const key = draftKey(current.conversationId, current.clientId);
    for (const message of messages) settleDeliveredComposerMessage(key, message);
  }, []);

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
        // До рождения диалога conversationId ещё пуст, но эхо своего сообщения
        // уже приходит в группу пользователя или сотрудников.
        const ownBirthEcho =
          !current.conversationId &&
          Boolean(message.clientMessageId) &&
          (batchClientIds.current.has(message.clientMessageId ?? '') ||
            pendingBirthIds.current.has(message.clientMessageId ?? '') ||
            messagesRef.current.some((item) => item.clientMessageId === message.clientMessageId));
        if ((conversationId !== current.conversationId && !ownBirthEcho) || !visibleIn(current, message)) return;
        if (hasMoreAfterRef.current && message.seq > windowEndSeq.current) {
          settleSaved([message]);
          return;
        }
        remember(upsertMessage(messagesRef.current, message));
        settleSaved([message]);
        if (ownBirthEcho) {
          if (sendingBatch.current) pendingBorn.current = message;
          else current.onConversationBorn?.(message);
        }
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
          if (hasMoreAfterRef.current) return;
          let afterSeq = maxSeq(messagesRef.current);
          for (let pageNo = 0; pageNo < CATCH_UP_PAGES; pageNo += 1) {
            if (optionsRef.current.conversationId !== conversationId) return;
            const page = await getConversationMessages(conversationId, queryOf(optionsRef.current, { afterSeq }));
            if (optionsRef.current.conversationId !== conversationId) return;
            remember(upsertAll(messagesRef.current, page.messages));
            settleSaved(page.messages);
            if (!page.hasMoreAfter) return;
            const nextSeq = maxSeq(messagesRef.current);
            if (nextSeq <= afterSeq) return;
            afterSeq = nextSeq;
          }
        })().catch(() => {});
      },
    });
  }, [markSeen, remember, settleSaved]);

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
      hasMoreAfterRef.current = false;
      setHasMoreAfter(false);
      windowEndSeq.current = 0;
      if (!options.exists) setMessages([]);
      return;
    }
    const controller = new AbortController();
    let cancelled = false;
    const gen = bumpWindow();
    deferredLoadError.current = false;
    setReady(false);
    setLoading(messagesRef.current.length === 0);
    setError(null);
    void getConversationMessages(id, queryOf(options, { signal: controller.signal }))
      .then((page) => {
        if (cancelled) return;
        if (windowGen.current !== gen) {
          setReady(true);
          return;
        }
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
        settleSaved(page.messages);
        hasMoreBeforeRef.current = page.hasMoreBefore;
        setHasMoreBefore(page.hasMoreBefore);
        hasMoreAfterRef.current = page.hasMoreAfter;
        setHasMoreAfter(page.hasMoreAfter);
        windowEndSeq.current = maxSeq(stamped);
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
      .catch((error: unknown) => {
        if (cancelled || isCanceled(error)) return;
        if (windowGen.current !== gen) {
          setReady(true);
          return;
        }
        if (aroundPending.current) {
          deferredLoadError.current = true;
          return;
        }
        setError('Не удалось загрузить переписку');
        setReady(true);
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
      controller.abort();
    };
  }, [
    options.conversationId,
    options.exists,
    options.bookingId,
    options.withoutBooking,
    options.viewerId,
    options.viewerIsClient,
    reloadToken,
    bumpWindow,
    remember,
    settleSaved,
  ]);

  useEffect(() => () => {
    timers.current.forEach((timer) => window.clearTimeout(timer));
    if (typingTimer.current != null) window.clearTimeout(typingTimer.current);
    locateGen.current += 1;
    aroundGen.current += 1;
    aroundAbort.current?.abort();
    aroundPending.current = false;
    if (joinedId.current) void leaveConversation(joinedId.current);
  }, []);

  useEffect(() => {
    const sync = () => {
      const next = readComposerDraft(bucket);
      setDraft((prev) => (prev === next.text ? prev : next.text));
      setFiles((prev) => (prev === next.files ? prev : next.files));
      setFileNotice((prev) => (prev === next.notice ? prev : next.notice));
      setSendAs((prev) => (prev === next.sendAs ? prev : next.sendAs));
      setGrouped((prev) => (prev === next.grouped ? prev : next.grouped));
    };
    sync();
    return subscribeComposerDraft(bucket, sync);
  }, [bucket]);

  const uploadTarget = useCallback(() => {
    const current = optionsRef.current;
    return { clientId: current.viewerIsClient ? null : current.clientId };
  }, []);

  const changeDraft = useCallback((value: string) => {
    writeComposerText(draftKey(optionsRef.current.conversationId, optionsRef.current.clientId), value);
    const id = optionsRef.current.conversationId;
    if (!id || value.trim() === '') return;
    const now = Date.now();
    if (!canSendTyping(lastTyping.current, now)) return;
    lastTyping.current = now;
    void notifyTyping(id);
  }, []);

  const addFiles = useCallback((list: File[]) => {
    const current = optionsRef.current;
    const key = draftKey(current.conversationId, current.clientId);
    const notice = enqueueComposerFiles(key, list, uploadTarget());
    if (notice) writeComposerNotice(key, notice);
  }, [uploadTarget]);

  const removeFile = useCallback((fileKey: string) => {
    const current = optionsRef.current;
    removeComposerFile(draftKey(current.conversationId, current.clientId), fileKey);
  }, []);

  const retryFile = useCallback((fileKey: string) => {
    const current = optionsRef.current;
    retryComposerFile(draftKey(current.conversationId, current.clientId), fileKey, uploadTarget());
  }, [uploadTarget]);

  const setBatchSendMode = useCallback((next: ChatSendAs) => {
    const current = optionsRef.current;
    setComposerBatchSendMode(draftKey(current.conversationId, current.clientId), next, uploadTarget());
  }, [uploadTarget]);

  const setGroupedMode = useCallback((next: boolean) => {
    const current = optionsRef.current;
    setComposerGrouped(draftKey(current.conversationId, current.clientId), next);
  }, []);

  const deliver = useCallback(async (
    clientMessageId: string,
    text: string,
    attachments: ThreadAttachment[] = [],
    announceBorn = true,
  ): Promise<{ ok: boolean; saved?: ThreadMessage }> => {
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
      attachments,
      delivery: 'sending',
    };
    // Уже сохранённое сообщение с тем же clientMessageId не подменяется локальным
    // пузырём: иначе повтор после эха прячет подтверждённую строку при новом отказе.
    if (!confirmedByClientId(messagesRef.current, clientMessageId)) {
      remember(upsertMessage(messagesRef.current, draftMessage));
    }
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
      const attachmentIds = attachments.map((item) => item.mediaId).filter((id) => id !== '');
      const saved = await current.send({
        clientMessageId,
        text,
        bookingId: current.bookingId,
        ...(attachmentIds.length > 0 ? { attachmentIds } : {}),
      });
      window.clearTimeout(timer);
      const detached = hasMoreAfterRef.current && saved.seq > windowEndSeq.current;
      if (detached) {
        remember(messagesRef.current.filter((item) => item.clientMessageId !== clientMessageId));
        aroundGen.current += 1;
        aroundAbort.current?.abort();
        aroundPending.current = false;
        bumpWindow();
        setReloadToken((value) => value + 1);
      } else if (timedOut && saved.seq > 0) {
        remember(upsertMessage(messagesRef.current, { ...saved, delivery: 'sent' }));
      } else if (!timedOut) {
        remember(upsertMessage(messagesRef.current, { ...saved, delivery: 'sent' }));
      }
      if (announceBorn && (!current.exists || !current.conversationId)) current.onConversationBorn?.(saved);
      return { ok: true, saved };
    } catch {
      window.clearTimeout(timer);
      const failed = messagesRef.current.map((item) =>
        item.clientMessageId === clientMessageId && (item.delivery === 'sending' || item.id.startsWith('local:'))
          ? { ...item, delivery: 'failed' as const }
          : item,
      );
      remember(failed);
      return { ok: false };
    }
  }, [bumpWindow, remember]);

  const sendDraft = useCallback(() => {
    if (sendingBatch.current) return;
    const current = optionsRef.current;
    const key = draftKey(current.conversationId, current.clientId);
    const outgoing = takeOutgoing(key);
    if (!outgoing) return;
    writeComposerNotice(key, null);
    const chunks: ThreadAttachment[][] = [];
    if (!outgoing.grouped && outgoing.attachments.length > 0) {
      for (const item of outgoing.attachments) chunks.push([item]);
    } else {
      for (let offset = 0; offset < outgoing.attachments.length; offset += CHAT_ATTACHMENTS_PER_MESSAGE) {
        chunks.push(outgoing.attachments.slice(offset, offset + CHAT_ATTACHMENTS_PER_MESSAGE));
      }
    }
    if (chunks.length === 0) chunks.push([]);
    const started = composerDraftEpoch();
    const bornLater = !current.exists || !current.conversationId;
    const reuseRetry = sameComposerRetry(outgoing.retry, outgoing.text, chunks[0] ?? []);
    sendingBatch.current = true;
    setSending(true);
    void (async () => {
      let born: ThreadMessage | undefined;
      let sentAny = false;
      try {
        for (let index = 0; index < chunks.length; index += 1) {
          if (composerDraftEpoch() !== started) return;
          const text = index === 0 ? outgoing.text : '';
          const clientMessageId =
            index === 0 && reuseRetry && outgoing.retry
              ? outgoing.retry.clientMessageId
              : newClientMessageId();
          batchClientIds.current.add(clientMessageId);
          pendingBirthIds.current.add(clientMessageId);
          const already = confirmedByClientId(messagesRef.current, clientMessageId);
          if (already) {
            sentAny = true;
            releaseHeldAttachments((chunks[index] ?? []).map((item) => item.mediaId));
            if (bornLater && !born) born = already;
            continue;
          }
          const result = await deliver(clientMessageId, text, chunks[index] ?? [], false);
          if (composerDraftEpoch() !== started) return;
          if (!result.ok) {
            const delivered = confirmedByClientId(messagesRef.current, clientMessageId);
            if (delivered) {
              sentAny = true;
              releaseHeldAttachments((chunks[index] ?? []).map((item) => item.mediaId));
              if (bornLater && !born) born = delivered;
              continue;
            }
            const leftover = chunks.slice(index + 1).flat();
            const failedChunk = chunks[index] ?? [];
            const restoreKey = draftKey(optionsRef.current.conversationId, optionsRef.current.clientId);
            if (chunks.length > 1) {
              // Неудавшийся кусок и остаток возвращаются в черновик в порядке выбора.
              // Пузырь «не отправлено» снимается: иначе в карточке заявки те же файлы
              // остаются и в ленте, и в черновике, а отправка остатка ломает порядок.
              // Повтор первого куска идёт с тем же clientMessageId: отказ HTTP не значит,
              // что сервер сообщение не сохранил.
              restoreOutgoingAttachments(restoreKey, [...failedChunk, ...leftover], outgoing.grouped);
              if (index === 0 && outgoing.text !== '') writeComposerText(restoreKey, outgoing.text);
              writeComposerNotice(restoreKey, BATCH_SEND_FAILED);
              writeComposerRetry(restoreKey, {
                clientMessageId,
                text: index === 0 ? outgoing.text : '',
                attachmentIds: failedChunk.map((item) => item.mediaId),
              });
              remember(
                messagesRef.current.filter(
                  (item) =>
                    !(
                      item.clientMessageId === clientMessageId &&
                      (item.id.startsWith('local:') || item.delivery === 'failed' || item.delivery === 'sending')
                    ),
                ),
              );
            } else {
              restoreOutgoingAttachments(restoreKey, leftover);
            }
            break;
          }
          sentAny = true;
          releaseHeldAttachments((chunks[index] ?? []).map((item) => item.mediaId));
          if (bornLater && result.saved && !born) born = result.saved;
        }
        if (composerDraftEpoch() === started) {
          resetComposerSendOptions(draftKey(optionsRef.current.conversationId, optionsRef.current.clientId));
        }
        if (!born && pendingBorn.current) born = pendingBorn.current;
        pendingBorn.current = null;
        if (born && composerDraftEpoch() === started) optionsRef.current.onConversationBorn?.(born);
        if (born) pendingBirthIds.current.clear();
      } finally {
        sendingBatch.current = false;
        batchClientIds.current.clear();
        setSending(false);
      }
    })();
  }, [deliver]);

  const retry = useCallback((id: string) => {
    const message = messagesRef.current.find((item) => item.id === id);
    if (!message?.clientMessageId) return;
    void deliver(message.clientMessageId, message.text, message.attachments);
  }, [deliver]);

  const patchScan = useCallback((updates: { id: string; scanStatus: ScanStatus }[]) => {
    const next = withScanStatuses(messagesRef.current, updates);
    if (next !== messagesRef.current) remember(next);
  }, [remember]);

  const inflightOlder = useRef(new Map<number, Promise<unknown>>());

  const fetchOlder = useCallback((conversationId: string, beforeSeq: number) => {
    const existing = inflightOlder.current.get(beforeSeq);
    if (existing) return existing;
    optionsRef.current.onBeforeLoadOlder?.();
    const token = windowGen.current;
    olderInFlight.current += 1;
    setLoadingOlder(true);
    const promise = getConversationMessages(conversationId, queryOf(optionsRef.current, { beforeSeq }))
      .then((page) => {
        if (token !== windowGen.current) return page;
        remember(upsertAll(page.messages, messagesRef.current));
        settleSaved(page.messages);
        hasMoreBeforeRef.current = page.hasMoreBefore;
        setHasMoreBefore(page.hasMoreBefore);
        return page;
      })
      .finally(() => {
        if (inflightOlder.current.get(beforeSeq) === promise) inflightOlder.current.delete(beforeSeq);
        olderInFlight.current = Math.max(0, olderInFlight.current - 1);
        if (olderInFlight.current === 0) setLoadingOlder(false);
      });
    inflightOlder.current.set(beforeSeq, promise);
    return promise;
  }, [remember, settleSaved]);

  const loadOlder = useCallback(() => {
    const current = optionsRef.current;
    const beforeSeq = minSeq(messagesRef.current);
    if (!current.conversationId || beforeSeq == null) return;
    void fetchOlder(current.conversationId, beforeSeq).catch(() => {});
  }, [fetchOlder]);

  const inflightNewer = useRef(new Map<number, Promise<unknown>>());

  const loadNewer = useCallback(() => {
    const current = optionsRef.current;
    const afterSeq = windowEndSeq.current || maxSeq(messagesRef.current);
    if (!current.conversationId || afterSeq <= 0) return;
    const existing = inflightNewer.current.get(afterSeq);
    if (existing) return;
    const token = windowGen.current;
    const conversationId = current.conversationId;
    setLoadingNewer(true);
    const promise = getConversationMessages(conversationId, queryOf(current, { afterSeq }))
      .then((page) => {
        if (token !== windowGen.current || optionsRef.current.conversationId !== conversationId) return;
        remember(upsertAll(messagesRef.current, page.messages));
        settleSaved(page.messages);
        hasMoreAfterRef.current = page.hasMoreAfter;
        setHasMoreAfter(page.hasMoreAfter);
        windowEndSeq.current = Math.max(windowEndSeq.current, maxSeq(page.messages), afterSeq);
      })
      .finally(() => {
        if (inflightNewer.current.get(afterSeq) === promise) inflightNewer.current.delete(afterSeq);
        setLoadingNewer(false);
      });
    inflightNewer.current.set(afterSeq, promise);
    void promise.catch(() => {});
  }, [remember, settleSaved]);

  const settleDeferredLoadError = useCallback(() => {
    if (!deferredLoadError.current) return;
    deferredLoadError.current = false;
    setError('Не удалось загрузить переписку');
    setReady(true);
  }, []);

  const cancelLocate = useCallback(() => {
    aroundGen.current += 1;
    aroundAbort.current?.abort();
    aroundPending.current = false;
    aroundAbort.current = null;
  }, []);

  const showAround = useCallback(async (seq: number): Promise<string | null> => {
    const loaded = messagesRef.current.find((message) => message.seq === seq);
    if (loaded) {
      aroundAbort.current?.abort();
      aroundPending.current = false;
      aroundGen.current += 1;
      deferredLoadError.current = false;
      return loaded.id;
    }
    const conversationId = optionsRef.current.conversationId;
    if (!conversationId) return null;
    const gen = ++aroundGen.current;
    aroundAbort.current?.abort();
    aroundPending.current = false;
    const controller = new AbortController();
    aroundAbort.current = controller;
    aroundPending.current = true;
    try {
      const page = await getConversationMessages(
        conversationId,
        queryOf(optionsRef.current, { aroundSeq: seq, signal: controller.signal }),
      );
      if (aroundGen.current !== gen) return null;
      bumpWindow();
      setLoading(false);
      const pending = messagesRef.current.filter((message) => message.id.startsWith('local:'));
      remember(upsertAll(page.messages, pending));
      settleSaved(page.messages);
      hasMoreBeforeRef.current = page.hasMoreBefore;
      setHasMoreBefore(page.hasMoreBefore);
      hasMoreAfterRef.current = page.hasMoreAfter;
      setHasMoreAfter(page.hasMoreAfter);
      windowEndSeq.current = maxSeq(page.messages);
      deferredLoadError.current = false;
      setError(null);
      setReady(true);
      return page.messages.find((message) => message.seq === seq)?.id ?? null;
    } catch (error) {
      if (isCanceled(error) || aroundGen.current !== gen) return null;
      settleDeferredLoadError();
      throw error;
    } finally {
      if (aroundAbort.current === controller) {
        aroundPending.current = false;
        aroundAbort.current = null;
      }
      if (!aroundPending.current) settleDeferredLoadError();
    }
  }, [bumpWindow, remember, settleDeferredLoadError, settleSaved]);

  const locateBooking = useCallback(async (bookingId: string): Promise<string | null | undefined> => {
    const gen = ++locateGen.current;
    const windowAtStart = windowGen.current;
    const replaced = () => windowGen.current !== windowAtStart;
    const replacedResult = (): string | null | undefined => {
      const card = messagesRef.current.find((message) => isBookingCreatedMessage(message, bookingId));
      return card ? card.id : undefined;
    };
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
          if (replaced()) return replacedResult();
          const card = messagesRef.current.find((message) => isBookingCreatedMessage(message, bookingId));
          if (card) return card.id;
          const nextSeq = minSeq(messagesRef.current);
          if (nextSeq == null || nextSeq >= beforeSeq) break;
        } catch {
          if (locateGen.current !== gen) return undefined;
          if (replaced()) return replacedResult();
          const card = messagesRef.current.find((message) => isBookingCreatedMessage(message, bookingId));
          if (card) return card.id;
          return null;
        }
      }
    }
    if (locateGen.current !== gen) return undefined;
    if (replaced()) return replacedResult();
    return earliestBookingMessage(messagesRef.current, bookingId)?.id ?? null;
  }, [fetchOlder]);

  return {
    messages,
    loading,
    ready,
    loadingOlder,
    loadingNewer,
    error,
    hasMoreBefore,
    hasMoreAfter,
    newFromId,
    draft,
    files,
    fileNotice,
    sendAs,
    grouped,
    sending,
    changeDraft,
    addFiles,
    removeFile,
    retryFile,
    setBatchSendMode,
    setGroupedMode,
    sendDraft,
    retry,
    patchScan,
    loadOlder,
    loadNewer,
    showAround,
    cancelLocate,
    locateBooking,
    typingName,
    presence,
    reload: () => {
      locateGen.current += 1;
      aroundGen.current += 1;
      aroundAbort.current?.abort();
      aroundPending.current = false;
      bumpWindow();
      setReloadToken((value) => value + 1);
    },
  };
}

export function failedRetryId(messages: ThreadMessage[], viewerId: string): string | null {
  return messages.find((message) => isOwnMessage(message, viewerId) && message.delivery === 'failed')?.id ?? null;
}
