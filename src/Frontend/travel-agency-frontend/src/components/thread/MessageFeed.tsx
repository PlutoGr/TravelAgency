import { useEffect, useLayoutEffect, useMemo, useRef, useState, type MutableRefObject, type ReactNode } from 'react';
import { Avatar } from '@/components/ui';
import { dayLabel, readHint } from '@/api/chatModel';
import { collectChatGalleryImages, resolveGalleryOpenKey, type GalleryOpenTarget } from './chatGallery';
import ImagePreview from './ImagePreview';
import MessageAttachments, { type ThreadFileView } from './MessageAttachments';
import MessageText from './MessageText';

export type { ThreadFileView };

export type FeedMessage = {
  id: string;
  authorId: string;
  authorName: string;
  text: string;
  createdAt: string;
  own: boolean;
  status?: 'sending' | 'sent' | 'read' | 'failed';
  avatarSrc?: string;
  onAuthor?: () => void;
  authorLabel?: string;
  mark?: ReactNode;
  files?: ThreadFileView[];
  /** Готовое содержимое вместо пузыря. Лента не знает, что внутри. */
  content?: ReactNode;
};

const STATUS_TEXT = {
  sending: 'отправляется',
  sent: 'отправлено',
  read: 'прочитано',
  failed: 'не отправлено',
} as const;

const NEAR_BOTTOM = 48;

function nearBottom(element: HTMLElement): boolean {
  return element.scrollHeight - element.scrollTop - element.clientHeight <= NEAR_BOTTOM;
}

function samePrefix(prev: string[], next: string[]): boolean {
  return prev.every((id, index) => next[index] === id);
}

export type FeedHighlight = { id: string; token: number };

export type MessageFeedHandle = {
  captureOlderAnchor: () => void;
  visiblePendingIds: () => string[];
};

function intersects(outer: DOMRect, inner: DOMRect): boolean {
  return (
    inner.width > 0 &&
    inner.height > 0 &&
    inner.bottom > outer.top &&
    inner.top < outer.bottom &&
    inner.right > outer.left &&
    inner.left < outer.right
  );
}

type MessageFeedProps = {
  messages: FeedMessage[];
  now?: Date;
  timeZone: string;
  viewerIsClient?: boolean;
  newFromId?: string | null;
  hasMoreBefore?: boolean;
  loadingOlder?: boolean;
  onLoadOlder?: () => void;
  hasMoreAfter?: boolean;
  loadingNewer?: boolean;
  onLoadNewer?: () => void;
  onRetry?: (id: string) => void;
  typingName?: string | null;
  highlight?: FeedHighlight | null;
  searchQuery?: string;
  searchCurrentId?: string | null;
  captureRef?: MutableRefObject<MessageFeedHandle | null>;
};

function cssEscape(value: string): string {
  if (typeof CSS !== 'undefined' && typeof CSS.escape === 'function') return CSS.escape(value);
  return value.replace(/["\\]/g, '\\$&');
}

function sameAuthor(prev: FeedMessage | undefined, message: FeedMessage): boolean {
  if (!prev || prev.content || message.content) return false;
  return prev.authorId === message.authorId && prev.own === message.own;
}

export default function MessageFeed({
  messages,
  now = new Date(),
  timeZone,
  viewerIsClient = false,
  newFromId = null,
  hasMoreBefore = false,
  loadingOlder = false,
  onLoadOlder,
  hasMoreAfter = false,
  loadingNewer = false,
  onLoadNewer,
  onRetry,
  typingName = null,
  highlight = null,
  searchQuery = '',
  searchCurrentId = null,
  captureRef,
}: MessageFeedProps) {
  const scrollerRef = useRef<HTMLDivElement>(null);
  const contentRef = useRef<HTMLDivElement>(null);
  const pinned = useRef(true);
  const seenIds = useRef<string[]>([]);
  const olderHeight = useRef<number | null>(null);
  const revealedToken = useRef<string | null>(null);
  const searchToken = useRef(0);
  const lastSearchId = useRef<string | null>(null);
  const savedScroll = useRef<number | null>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const openerTargetRef = useRef<GalleryOpenTarget | null>(null);
  const [failed, setFailed] = useState<Record<string, true>>({});
  const [openTarget, setOpenTarget] = useState<GalleryOpenTarget | null>(null);
  const gallery = useMemo(() => collectChatGalleryImages(messages, failed), [failed, messages]);
  const openKey = openTarget ? resolveGalleryOpenKey(messages, openTarget, failed) : null;
  const openIndex = openKey ? gallery.findIndex((image) => image.key === openKey) : -1;
  const viewing = openIndex >= 0;
  if (openTarget && !openKey) {
    setOpenTarget(null);
  } else if (openTarget && openKey) {
    const current = gallery[openIndex];
    if (current && (current.messageId !== openTarget.messageId || current.fileIndex !== openTarget.fileIndex)) {
      const message = messages.find((item) => item.id === current.messageId);
      setOpenTarget({
        messageId: current.messageId,
        messageIndex: messages.findIndex((item) => item.id === current.messageId),
        fileId: current.id,
        fileIndex: current.fileIndex,
        fileIds: (message?.files ?? []).map((file) => file.id),
        knownMessageIds: messages.map((item) => item.id),
      });
    }
  }
  let lastDay = '';

  useLayoutEffect(() => {
    if (searchCurrentId === lastSearchId.current) return;
    lastSearchId.current = searchCurrentId;
    searchToken.current += 1;
    revealedToken.current = null;
  }, [searchCurrentId]);

  useLayoutEffect(() => {
    if (!captureRef) return;
    captureRef.current = {
      captureOlderAnchor() {
        const element = scrollerRef.current;
        if (element) olderHeight.current = element.scrollHeight;
      },
      visiblePendingIds() {
        const element = scrollerRef.current;
        if (!element) return [];
        const box = element.getBoundingClientRect();
        const ids: string[] = [];
        element.querySelectorAll<HTMLElement>('[data-pending-media]').forEach((node) => {
          const id = node.dataset.pendingMedia;
          if (!id || !intersects(box, node.getBoundingClientRect())) return;
          if (!ids.includes(id)) ids.push(id);
        });
        return ids;
      },
    };
  }, [captureRef]);

  useLayoutEffect(() => {
    const element = scrollerRef.current;
    if (!element) return;
    const reveal = () => {
      const find = (id: string) => element.querySelector<HTMLElement>(`[data-message-id="${cssEscape(id)}"]`);
      let kind = highlight ? 'booking' : 'search';
      let target = highlight ?? (searchCurrentId ? { id: searchCurrentId, token: searchToken.current } : null);
      let node = target ? find(target.id) : null;
      if (highlight && !node && searchCurrentId) {
        kind = 'search';
        target = { id: searchCurrentId, token: searchToken.current };
        node = find(searchCurrentId);
      }
      if (!target || revealedToken.current === kind + ':' + target.token) return;
      if (!node) return;
      if (typeof node.scrollIntoView === 'function') {
        node.scrollIntoView({ block: 'center', inline: 'nearest' });
      }
      revealedToken.current = kind + ':' + target.token;
      pinned.current = nearBottom(element);
    };
    const nextIds = messages.map((message) => message.id);
    const prevIds = seenIds.current;
    const nextSet = new Set(nextIds);
    const prevSet = new Set(prevIds);
    const prepended =
      nextIds.length > prevIds.length && samePrefix(prevIds, nextIds.slice(nextIds.length - prevIds.length));
    const appended = nextIds.length > prevIds.length && samePrefix(prevIds, nextIds);
    const added = messages.filter((message) => !prevSet.has(message.id));
    const dropped = prevIds.filter((id) => !nextSet.has(id));
    const droppedReal = dropped.some((id) => !id.startsWith('local:'));
    if (olderHeight.current != null && (prepended || !loadingOlder)) {
      if (prepended) element.scrollTop += element.scrollHeight - olderHeight.current;
      olderHeight.current = null;
      pinned.current = nearBottom(element);
      seenIds.current = nextIds;
      reveal();
      if (savedScroll.current != null) savedScroll.current = element.scrollTop;
      return;
    }
    const confirmed = dropped.filter((id) => id.startsWith('local:')).length;
    const freshOwn = added.filter((message) => message.own).length > confirmed;
    const followTail = pinned.current || freshOwn;
    const grewPastPending = added.length > dropped.length && !droppedReal && !prepended;
    if (prevIds.length === 0 && nextIds.length > 0) {
      const marker = element.querySelector<HTMLElement>('[data-new-boundary]');
      element.scrollTop = marker ? marker.offsetTop : element.scrollHeight;
      pinned.current = nearBottom(element);
    } else if (appended || grewPastPending) {
      if (followTail) element.scrollTop = element.scrollHeight;
      pinned.current = nearBottom(element);
    } else if (droppedReal) {
      const marker = element.querySelector<HTMLElement>('[data-new-boundary]');
      element.scrollTop = marker ? marker.offsetTop : element.scrollHeight;
      pinned.current = nearBottom(element);
    }
    seenIds.current = nextIds;
    reveal();
    if (savedScroll.current != null) savedScroll.current = element.scrollTop;
  }, [highlight, loadingOlder, messages, searchCurrentId]);

  useEffect(() => {
    const element = scrollerRef.current;
    const content = contentRef.current;
    if (!element || !content || typeof ResizeObserver === 'undefined') return;
    const stick = () => {
      if (!pinned.current) return;
      const gap = element.scrollHeight - element.scrollTop - element.clientHeight;
      if (gap <= 1) return;
      element.scrollTop = element.scrollHeight;
      pinned.current = nearBottom(element);
      if (savedScroll.current != null) savedScroll.current = element.scrollTop;
    };
    stick();
    const frame = window.requestAnimationFrame(stick);
    const observer = new ResizeObserver(stick);
    observer.observe(content);
    observer.observe(element);
    return () => {
      window.cancelAnimationFrame(frame);
      observer.disconnect();
    };
  }, []);

  useLayoutEffect(() => {
    if (!openTarget || !openerTargetRef.current) return;
    if (openerTargetRef.current.messageId === openTarget.messageId) return;
    if (openerTargetRef.current.fileId !== openTarget.fileId) return;
    openerTargetRef.current = {
      ...openerTargetRef.current,
      messageId: openTarget.messageId,
      messageIndex: openTarget.messageIndex,
    };
  }, [openTarget]);

  useLayoutEffect(() => {
    if (viewing || savedScroll.current == null) return;
    const element = scrollerRef.current;
    const top = savedScroll.current;
    if (element) element.scrollTop = top;
    savedScroll.current = null;
    const opener = openerRef.current;
    const target = openerTargetRef.current;
    if (opener?.isConnected) opener.focus({ preventScroll: true });
    else if (target) {
      const row =
        element?.querySelector<HTMLElement>(`[data-message-id="${cssEscape(target.messageId)}"]`) ??
        element?.querySelectorAll<HTMLElement>('[data-message-id]')[target.messageIndex];
      const button = row?.querySelector<HTMLElement>(
        `[data-gallery-file="${cssEscape(target.fileId)}"][data-gallery-index="${target.fileIndex}"]`,
      );
      button?.focus({ preventScroll: true });
    }
    if (element) element.scrollTop = top;
    openerRef.current = null;
  }, [viewing]);

  function openImage(messageId: string, file: ThreadFileView, opener: HTMLElement, fileIndex: number) {
    const element = scrollerRef.current;
    savedScroll.current = element ? element.scrollTop : 0;
    openerRef.current = opener;
    const message = messages.find((item) => item.id === messageId);
    const target = {
      messageId,
      messageIndex: messages.findIndex((item) => item.id === messageId),
      fileId: file.id,
      fileIndex,
      fileIds: (message?.files ?? []).map((item) => item.id),
      knownMessageIds: messages.map((item) => item.id),
    };
    openerTargetRef.current = target;
    setOpenTarget(target);
  }

  function closeImage() {
    setOpenTarget(null);
  }

  return (
    <div
      ref={scrollerRef}
      data-testid="chat-message-list"
      className="relative min-h-0 flex-1 overflow-y-auto px-3 py-4 md:px-5"
      onScroll={(event) => {
        pinned.current = nearBottom(event.currentTarget);
      }}
    >
      <div ref={contentRef} className="space-y-2">
      {hasMoreBefore && onLoadOlder && (
        <div className="flex justify-center">
          <button
            type="button"
            className="cursor-pointer rounded-full bg-sand px-3 py-1 text-xs font-medium text-dark/70 hover:text-dark"
            onClick={() => {
              const element = scrollerRef.current;
              if (element) olderHeight.current = element.scrollHeight;
              onLoadOlder();
            }}
            disabled={loadingOlder}
          >
            {loadingOlder ? 'Загрузка…' : 'Раньше'}
          </button>
        </div>
      )}
      {messages.map((message, index) => {
        const day = dayLabel(message.createdAt, now, timeZone);
        const showDay = day !== lastDay;
        lastDay = day;
        const prev = messages[index - 1];
        const glued = !showDay && sameAuthor(prev, message);
        const showAuthor = !glued;
        const showNew = message.id === newFromId;
        const highlighted = highlight?.id === message.id;
        const currentMatch = searchCurrentId === message.id;
        const highlightClass = highlighted || currentMatch
          ? 'rounded-[16px] outline outline-2 outline-offset-2 outline-primary'
          : '';
        const searchable = !message.content;
        return (
          <div key={message.id} data-message-id={message.id} className="space-y-2">
            {showDay && (
              <div className="flex justify-center pt-1">
                <span className="rounded-full bg-sand px-3 py-1 text-xs font-medium text-warm-gray">{day}</span>
              </div>
            )}
            {showNew && (
              <div className="flex items-center gap-3 py-1" role="separator" aria-label="Новые сообщения" data-new-boundary="">
                <span className="h-px flex-1 bg-primary/30" />
                <span className="text-xs font-medium text-primary">Новые сообщения</span>
                <span className="h-px flex-1 bg-primary/30" />
              </div>
            )}
            {message.mark}
            {message.content ? (
              <div className="flex justify-center">
                <div data-highlighted={highlighted ? 'true' : undefined} className={`w-full max-w-sm ${highlightClass}`}>
                  {message.content}
                </div>
              </div>
            ) : (
            <article
              className={`flex gap-2 ${message.own ? 'flex-row-reverse' : ''}`}
            >
              <span className="mt-auto shrink-0">
                {message.onAuthor ? (
                  <button
                    type="button"
                    className="cursor-pointer rounded-full"
                    aria-label={message.authorLabel}
                    onClick={message.onAuthor}
                  >
                    <Avatar name={message.authorName} src={message.avatarSrc} size="sm" />
                  </button>
                ) : (
                  <Avatar name={message.authorName} src={message.avatarSrc} size="sm" />
                )}
              </span>
              <div className={`min-w-0 max-w-[85%] md:max-w-[72%] ${message.own ? 'flex flex-col items-end' : ''}`}>
                {showAuthor && (
                  message.onAuthor && !message.own ? (
                    <button
                      type="button"
                      className="mb-0.5 cursor-pointer text-xs font-medium text-warm-gray"
                      aria-label={message.authorLabel}
                      onClick={message.onAuthor}
                    >
                      {message.authorName}
                    </button>
                  ) : (
                    <p className={`mb-0.5 text-xs font-medium text-warm-gray ${message.own ? 'text-right' : ''}`}>
                      {message.authorName}
                      {message.own ? ' (вы)' : ''}
                    </p>
                  )
                )}
                <div
                  data-highlighted={highlighted ? 'true' : undefined}
                  className={`min-w-0 max-w-full rounded-2xl px-3 py-2 ${highlightClass} ${
                    message.own
                      ? `bg-primary text-white ${glued ? '' : 'rounded-br-md'}`
                      : `bg-sand text-dark ${glued ? '' : 'rounded-bl-md'}`
                  }`}
                >
                  {message.files && message.files.length > 0 ? (
                    <MessageAttachments
                      files={message.files}
                      own={message.own}
                      failed={failed}
                      onFail={(id) => setFailed((prev) => ({ ...prev, [id]: true }))}
                      onOpen={(file, opener, fileIndex) => openImage(message.id, file, opener, fileIndex)}
                      query={searchable ? searchQuery : ''}
                      current={currentMatch}
                      caption={
                        message.text !== '' ? (
                          <MessageText
                            text={message.text}
                            own={message.own}
                            query={searchable ? searchQuery : ''}
                            current={currentMatch}
                          />
                        ) : undefined
                      }
                      onLayout={() => {
                        const element = scrollerRef.current;
                        if (element && pinned.current) {
                          element.scrollTop = element.scrollHeight;
                          if (savedScroll.current != null) savedScroll.current = element.scrollTop;
                        }
                      }}
                    />
                  ) : (
                    message.text !== '' && (
                      <MessageText
                        text={message.text}
                        own={message.own}
                        query={searchable ? searchQuery : ''}
                        current={currentMatch}
                      />
                    )
                  )}
                </div>
                {message.own && message.status && (
                  <p
                    className={`mt-1 text-[11px] ${message.status === 'failed' ? 'text-red-600' : 'text-warm-gray'}`}
                    title={message.status === 'read' ? readHint(viewerIsClient) : undefined}
                  >
                    {STATUS_TEXT[message.status]}
                    {message.status === 'failed' && onRetry && (
                      <>
                        {' '}
                        <button
                          type="button"
                          className="cursor-pointer font-medium underline"
                          onClick={() => onRetry(message.id)}
                        >
                          Повторить
                        </button>
                      </>
                    )}
                  </p>
                )}
              </div>
            </article>
            )}
          </div>
        );
      })}
      {hasMoreAfter && onLoadNewer && (
        <div className="flex justify-center">
          <button
            type="button"
            className="cursor-pointer rounded-full bg-sand px-3 py-1 text-xs font-medium text-dark/70 hover:text-dark"
            onClick={onLoadNewer}
            disabled={loadingNewer}
          >
            {loadingNewer ? 'Загрузка…' : 'Позже'}
          </button>
        </div>
      )}
      {typingName && (
        <p className="text-sm font-medium text-primary" aria-live="polite">
          {typingName} печатает…
        </p>
      )}
      </div>
      {viewing && (
        <ImagePreview
          images={gallery}
          index={openIndex}
          onIndexChange={(next) => {
            const image = gallery[next];
            if (!image) return;
            const message = messages.find((item) => item.id === image.messageId);
            setOpenTarget({
              messageId: image.messageId,
              messageIndex: messages.findIndex((item) => item.id === image.messageId),
              fileId: image.id,
              fileIndex: image.fileIndex,
              fileIds: (message?.files ?? []).map((file) => file.id),
              knownMessageIds: messages.map((item) => item.id),
            });
          }}
          onClose={closeImage}
        />
      )}
    </div>
  );
}
