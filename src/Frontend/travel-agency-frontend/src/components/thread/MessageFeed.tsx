import type { ReactNode } from 'react';
import { Avatar } from '@/components/ui';
import { dayLabel, readHint } from '@/api/chatModel';
import MessageText from './MessageText';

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
};

const STATUS_TEXT = {
  sending: 'отправляется',
  sent: 'отправлено',
  read: 'прочитано',
  failed: 'не отправлено',
} as const;

type MessageFeedProps = {
  messages: FeedMessage[];
  now?: Date;
  timeZone: string;
  viewerIsClient?: boolean;
  newFromId?: string | null;
  hasMoreBefore?: boolean;
  loadingOlder?: boolean;
  onLoadOlder?: () => void;
  onRetry?: (id: string) => void;
  typingName?: string | null;
};

function sameAuthor(prev: FeedMessage | undefined, message: FeedMessage): boolean {
  return Boolean(prev) && prev?.authorId === message.authorId && prev.own === message.own;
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
  onRetry,
  typingName = null,
}: MessageFeedProps) {
  let lastDay = '';
  return (
    <div data-testid="chat-message-list" className="min-h-0 flex-1 space-y-2 overflow-y-auto px-3 py-4 md:px-5">
      {hasMoreBefore && onLoadOlder && (
        <div className="flex justify-center">
          <button
            type="button"
            className="cursor-pointer rounded-full bg-sand px-3 py-1 text-xs font-medium text-dark/70 hover:text-dark"
            onClick={onLoadOlder}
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
        return (
          <div key={message.id} className="space-y-2">
            {showDay && (
              <div className="flex justify-center pt-1">
                <span className="rounded-full bg-sand px-3 py-1 text-xs font-medium text-warm-gray">{day}</span>
              </div>
            )}
            {showNew && (
              <div className="flex items-center gap-3 py-1" role="separator" aria-label="Новые сообщения">
                <span className="h-px flex-1 bg-primary/30" />
                <span className="text-xs font-medium text-primary">Новые сообщения</span>
                <span className="h-px flex-1 bg-primary/30" />
              </div>
            )}
            {message.mark}
            <article className={`flex gap-2 ${message.own ? 'flex-row-reverse' : ''}`}>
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
              <div className={`max-w-[85%] md:max-w-[72%] ${message.own ? 'flex flex-col items-end' : ''}`}>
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
                  className={`rounded-2xl px-3 py-2 ${
                    message.own
                      ? `bg-primary text-white ${glued ? '' : 'rounded-br-md'}`
                      : `bg-sand text-dark ${glued ? '' : 'rounded-bl-md'}`
                  }`}
                >
                  <MessageText text={message.text} own={message.own} />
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
          </div>
        );
      })}
      {typingName && (
        <p className="text-sm font-medium text-primary" aria-live="polite">
          {typingName} печатает…
        </p>
      )}
    </div>
  );
}
