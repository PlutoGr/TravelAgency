import { useEffect, useRef, useState } from 'react';
import { Paperclip, Send, X } from 'lucide-react';
import clsx from 'clsx';
import { canSendChatPhoto } from '@/utils/compressChatPhoto';
import { formatByteSize, guessAttachmentKind } from '@/utils/media';
import { filesToAttachFromClipboard } from './clipboardFiles';

export type ComposerAttachment = {
  key: string;
  name: string;
  sizeBytes: number;
  contentType: string;
  file: File | null;
  phase: 'queued' | 'uploading' | 'ready' | 'error';
  progress: number;
  error: string | null;
  canRetry: boolean;
  sendAs?: 'photo' | 'file';
};

type ComposerProps = {
  value: string;
  onChange: (value: string) => void;
  onSubmit: () => void;
  disabled?: boolean;
  placeholder?: string;
  autoFocus?: boolean;
  attachments?: ComposerAttachment[];
  notice?: string | null;
  onPickFiles?: (files: File[]) => void;
  onRemoveAttachment?: (key: string) => void;
  onRetryAttachment?: (key: string) => void;
  onChangeSendMode?: (key: string, sendAs: 'photo' | 'file') => void;
};

export default function Composer({
  value,
  onChange,
  onSubmit,
  disabled = false,
  placeholder,
  autoFocus = false,
  attachments = [],
  notice = null,
  onPickFiles,
  onRemoveAttachment,
  onRetryAttachment,
  onChangeSendMode,
}: ComposerProps) {
  const field = useRef<HTMLTextAreaElement>(null);
  const picker = useRef<HTMLInputElement>(null);
  const focusOnOpen = useRef(autoFocus);
  const pending = attachments.some((item) => item.phase === 'uploading' || item.phase === 'queued');
  const hasReady = attachments.some((item) => item.phase === 'ready');
  const canSend = !disabled && !pending && (value.trim() !== '' || hasReady);
  const hint = placeholder ?? (attachments.length > 0 ? 'Добавьте подпись...' : 'Введите сообщение...');

  useEffect(() => {
    if (focusOnOpen.current) field.current?.focus();
  }, []);

  const submit = () => {
    if (!canSend) return;
    onSubmit();
  };

  return (
    <div className="flex min-h-0 max-h-full flex-col border-t border-sand bg-white px-3 pt-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] md:px-4">
      {notice && (
        <p className="mb-2 shrink-0 text-xs text-terracotta-dark" role="status">
          {notice}
        </p>
      )}
      {attachments.length > 0 && (
        <div
          className="mb-2 flex min-h-0 max-h-[min(14rem,32dvh)] flex-col gap-2 overflow-y-auto overscroll-contain [-webkit-overflow-scrolling:touch] sm:max-h-[min(18rem,35dvh)] sm:flex-row sm:flex-wrap"
          aria-label="Выбранные файлы"
          tabIndex={0}
        >
          {attachments.map((item) => (
            <AttachmentChip
              key={item.key}
              item={item}
              onRemove={onRemoveAttachment}
              onRetry={onRetryAttachment}
              onChangeSendMode={onChangeSendMode}
            />
          ))}
        </div>
      )}
      <div className="flex shrink-0 items-end gap-2">
        <button
          type="button"
          aria-label="Прикрепить файл"
          disabled={disabled}
          onClick={() => picker.current?.click()}
          className="mb-0.5 flex h-10 w-10 shrink-0 cursor-pointer items-center justify-center rounded-xl text-warm-gray transition-colors hover:bg-sand hover:text-primary disabled:cursor-not-allowed disabled:opacity-60"
        >
          <Paperclip size={18} aria-hidden />
        </button>
        <input
          ref={picker}
          type="file"
          multiple
          tabIndex={-1}
          aria-hidden
          className="sr-only"
          onChange={(event) => {
            const list = event.target.files;
            if (list && list.length > 0) onPickFiles?.([...list]);
            event.target.value = '';
          }}
        />
        <textarea
          ref={field}
          value={value}
          rows={1}
          placeholder={hint}
          aria-label="Сообщение"
          disabled={disabled}
          onChange={(event) => onChange(event.target.value)}
          onPaste={(event) => {
            if (disabled || !onPickFiles) return;
            const files = filesToAttachFromClipboard(event.clipboardData);
            if (files.length === 0) return;
            event.preventDefault();
            onPickFiles(files);
          }}
          onKeyDown={(event) => {
            if (event.key === 'Enter' && !event.shiftKey) {
              event.preventDefault();
              submit();
            }
          }}
          className="max-h-[120px] min-h-[44px] flex-1 resize-none rounded-xl border border-sand bg-cream px-4 py-2.5 text-sm text-dark outline-none transition-colors placeholder:text-warm-gray focus:border-primary focus:ring-2 focus:ring-primary/20 disabled:opacity-60"
        />
        <button
          type="button"
          aria-label="Отправить"
          disabled={!canSend}
          onClick={submit}
          className={clsx(
            'mb-0.5 flex h-10 w-10 shrink-0 cursor-pointer items-center justify-center rounded-xl transition-colors',
            canSend
              ? 'bg-primary text-white shadow-button hover:bg-primary-light'
              : 'cursor-not-allowed bg-sand text-warm-gray',
          )}
        >
          <Send size={18} aria-hidden />
        </button>
      </div>
      <p className="mt-1 hidden shrink-0 px-1 text-[11px] text-warm-gray md:block">
        Enter отправляет, Shift+Enter переносит строку.
        <span className="hidden lg:inline"> Файлы можно перетащить в окно диалога или вставить из буфера обмена.</span>
      </p>
    </div>
  );
}

function useLocalImagePreview(file: File | null, contentType: string): string | null {
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    if (!file || guessAttachmentKind(contentType || file.type) !== 'image') {
      setUrl(null);
      return;
    }
    if (typeof URL.createObjectURL !== 'function') {
      setUrl(null);
      return;
    }
    const next = URL.createObjectURL(file);
    setUrl(next);
    return () => {
      URL.revokeObjectURL(next);
    };
  }, [file, contentType]);
  return url;
}

function AttachmentChip({
  item,
  onRemove,
  onRetry,
  onChangeSendMode,
}: {
  item: ComposerAttachment;
  onRemove?: (key: string) => void;
  onRetry?: (key: string) => void;
  onChangeSendMode?: (key: string, sendAs: 'photo' | 'file') => void;
}) {
  const preview = useLocalImagePreview(item.file, item.contentType);
  const failed = item.phase === 'error';
  const waiting = item.phase === 'queued';
  const sendAs = item.sendAs ?? 'file';
  const canChoose =
    Boolean(item.file) &&
    canSendChatPhoto(item.file ?? { type: item.contentType, name: item.name }) &&
    Boolean(onChangeSendMode);
  const modeLabel = sendAs === 'photo' ? 'как фото' : 'как файл';
  const status = failed
    ? item.error || 'Не удалось загрузить файл.'
    : waiting
      ? `${formatByteSize(item.sizeBytes)} · ожидает загрузки`
      : item.phase === 'uploading'
        ? `${formatByteSize(item.sizeBytes)} · ${item.progress}%`
        : `${formatByteSize(item.sizeBytes)} · готов к отправке`;
  return (
    <div
      className={clsx(
        'flex w-full max-w-full shrink-0 items-start gap-2 rounded-xl border p-2 sm:w-80',
        failed ? 'border-terracotta/40 bg-terracotta/10' : 'border-sand bg-cream',
      )}
    >
      {preview && (
        <img
          src={preview}
          alt={`Превью ${item.name}`}
          className="h-12 w-12 shrink-0 rounded-lg object-cover"
        />
      )}
      <span className="min-w-0 flex-1">
        <span className="block truncate text-xs font-medium text-dark" title={item.name}>
          {item.name}
        </span>
        <span
          className={clsx('block break-words text-[11px]', failed ? 'text-terracotta-dark' : 'text-warm-gray')}
          title={status}
          aria-label={waiting ? `Ожидает загрузки ${item.name}` : undefined}
        >
          {canChoose ? `${status} · ${modeLabel}` : status}
        </span>
        {canChoose && (
          <span className="mt-1 flex flex-nowrap gap-1" role="group" aria-label={`Режим отправки ${item.name}`}>
            <button
              type="button"
              aria-pressed={sendAs === 'photo'}
              aria-label={`Отправить ${item.name} как фото`}
              onClick={() => onChangeSendMode?.(item.key, 'photo')}
              className={clsx(
                'inline-flex min-h-10 shrink-0 cursor-pointer items-center whitespace-nowrap rounded-[12px] px-2.5 text-[11px] font-medium focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary',
                sendAs === 'photo' ? 'bg-primary text-white' : 'bg-white text-dark hover:bg-sand',
              )}
            >
              Как фото
            </button>
            <button
              type="button"
              aria-pressed={sendAs === 'file'}
              aria-label={`Отправить ${item.name} как файл`}
              onClick={() => onChangeSendMode?.(item.key, 'file')}
              className={clsx(
                'inline-flex min-h-10 shrink-0 cursor-pointer items-center whitespace-nowrap rounded-[12px] px-2.5 text-[11px] font-medium focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary',
                sendAs === 'file' ? 'bg-primary text-white' : 'bg-white text-dark hover:bg-sand',
              )}
            >
              Как файл
            </button>
          </span>
        )}
        {item.phase === 'uploading' && (
          <span
            className="mt-1 block h-1 overflow-hidden rounded-full bg-sand"
            role="progressbar"
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={item.progress}
            aria-label={`Загрузка ${item.name}`}
          >
            <span className="block h-full rounded-full bg-primary" style={{ width: `${item.progress}%` }} />
          </span>
        )}
        {failed && item.canRetry && onRetry && (
          <button
            type="button"
            className="mt-1 cursor-pointer text-[11px] font-medium text-primary underline"
            aria-label={`Повторить загрузку ${item.name}`}
            onClick={() => onRetry(item.key)}
          >
            Повторить
          </button>
        )}
      </span>
      <button
        type="button"
        aria-label={`Убрать ${item.name}`}
        onClick={() => onRemove?.(item.key)}
        className="inline-flex h-10 w-10 shrink-0 cursor-pointer items-center justify-center rounded-full text-warm-gray hover:bg-sand focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary"
      >
        <X size={14} aria-hidden />
      </button>
    </div>
  );
}
