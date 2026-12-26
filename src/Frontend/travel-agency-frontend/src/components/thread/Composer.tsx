import { useEffect, useId, useLayoutEffect, useRef, useState, type KeyboardEvent as ReactKeyboardEvent, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { FileText, Image as ImageIcon, MoreVertical, Paperclip, Send, X } from 'lucide-react';
import clsx from 'clsx';
import { CloseButton } from '@/components/ui';
import { composerHasSwitchablePhoto, composerPhotoCount } from '@/store/composerDraft';
import { formatByteSize, guessAttachmentKind } from '@/utils/media';
import { filesToAttachFromClipboard } from './clipboardFiles';

const PHOTO_ACCEPT = 'image/jpeg,image/png,image/webp,image/gif,.jpg,.jpeg,.png,.webp,.gif';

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
  switchable?: boolean;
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
  sendAs?: 'photo' | 'file';
  grouped?: boolean;
  onPickFiles?: (files: File[]) => void;
  onRemoveAttachment?: (key: string) => void;
  onRetryAttachment?: (key: string) => void;
  onChangeSendMode?: (sendAs: 'photo' | 'file') => void;
  onChangeGrouped?: (grouped: boolean) => void;
};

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

/** Мышь на любой ширине — меню у скрепки. Телефон — шторка. Широкое окно без точного указателя тоже меню. */
function useDesktopAttach(): boolean {
  const fine = useFinePointer();
  const [wide, setWide] = useState(() => (typeof window === 'undefined' ? false : window.innerWidth >= 1024));
  useEffect(() => {
    const apply = () => setWide(window.innerWidth >= 1024);
    apply();
    window.addEventListener('resize', apply);
    return () => window.removeEventListener('resize', apply);
  }, []);
  return fine || wide;
}

function useKeyboardInset(active: boolean): number {
  const [inset, setInset] = useState(0);
  useLayoutEffect(() => {
    if (!active) return;
    const viewport = window.visualViewport;
    if (!viewport) return;
    const update = () => {
      const covered = window.innerHeight - viewport.height - viewport.offsetTop;
      setInset(covered > 0 ? Math.round(covered) : 0);
    };
    update();
    viewport.addEventListener('resize', update);
    viewport.addEventListener('scroll', update);
    return () => {
      viewport.removeEventListener('resize', update);
      viewport.removeEventListener('scroll', update);
    };
  }, [active]);
  return inset;
}

export default function Composer({
  value,
  onChange,
  onSubmit,
  disabled = false,
  placeholder,
  autoFocus = false,
  attachments = [],
  notice = null,
  sendAs = 'photo',
  grouped = true,
  onPickFiles,
  onRemoveAttachment,
  onRetryAttachment,
  onChangeSendMode,
  onChangeGrouped,
}: ComposerProps) {
  const field = useRef<HTMLTextAreaElement>(null);
  const previewField = useRef<HTMLTextAreaElement>(null);
  const photoPicker = useRef<HTMLInputElement>(null);
  const filePicker = useRef<HTMLInputElement>(null);
  const attachRoot = useRef<HTMLDivElement>(null);
  const optionsRoot = useRef<HTMLDivElement>(null);
  const focusOnOpen = useRef(autoFocus);
  const finePointer = useDesktopAttach();
  const [attachOpen, setAttachOpen] = useState(false);
  const [optionsOpen, setOptionsOpen] = useState(false);
  const [previewOpen, setPreviewOpen] = useState(false);
  const pending = attachments.some((item) => item.phase === 'uploading' || item.phase === 'queued');
  const hasReady = attachments.some((item) => item.phase === 'ready');
  const canSend = !disabled && !pending && (value.trim() !== '' || hasReady);
  const hint = placeholder ?? (attachments.length > 0 ? 'Добавьте подпись...' : 'Введите сообщение...');
  const photoCount = composerPhotoCount(attachments);
  const canChooseMode = composerHasSwitchablePhoto(
    attachments.map((item) => ({ switchable: item.switchable ?? false })),
  );
  const showOptions = canChooseMode || photoCount >= 2;
  const previewVisible = previewOpen && attachments.length > 0 && !finePointer;
  const keyboardInset = useKeyboardInset(previewVisible || attachOpen);
  const attachMenuId = useId();
  const optionsMenuId = useId();

  useEffect(() => {
    if (focusOnOpen.current) field.current?.focus();
  }, []);

  useEffect(() => {
    if (!attachOpen && !optionsOpen) return;
    function onPointerDown(event: MouseEvent) {
      const target = event.target as Node;
      // Шторка телефона рисуется в document.body, поэтому нажатие по «Галерея»
      // или «Файл» не входит в attachRoot. Закрытие шторки делает её фон.
      if (attachOpen && finePointer && !attachRoot.current?.contains(target)) setAttachOpen(false);
      if (optionsOpen && !optionsRoot.current?.contains(target)) setOptionsOpen(false);
    }
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape') {
        setAttachOpen(false);
        setOptionsOpen(false);
      }
    }
    document.addEventListener('mousedown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('mousedown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [attachOpen, finePointer, optionsOpen]);

  useEffect(() => {
    if (previewVisible) previewField.current?.focus();
  }, [previewVisible]);

  const submit = () => {
    if (!canSend) return;
    onSubmit();
  };

  const pickFiles = (files: File[]) => {
    if (files.length === 0) return;
    onPickFiles?.(files);
    setAttachOpen(false);
    if (!finePointer) setPreviewOpen(true);
  };

  const openPicker = (kind: 'photo' | 'file') => {
    setAttachOpen(false);
    if (kind === 'photo') photoPicker.current?.click();
    else filePicker.current?.click();
  };

  const onAttachClick = () => {
    if (disabled) return;
    setOptionsOpen(false);
    setAttachOpen((open) => !open);
  };

  const previewList = (
    <AttachmentPreview
      attachments={attachments}
      onRemove={onRemoveAttachment}
      onRetry={onRetryAttachment}
    />
  );

  const optionsMenu = showOptions ? (
    <SendOptionsMenu
      open={optionsOpen}
      menuId={optionsMenuId}
      rootRef={optionsRoot}
      sendAs={sendAs}
      grouped={grouped}
      canChooseMode={canChooseMode}
      canGroup={photoCount >= 2}
      onToggle={() => {
        setAttachOpen(false);
        setOptionsOpen((open) => !open);
      }}
      onChangeSendMode={(next) => {
        onChangeSendMode?.(next);
        setOptionsOpen(false);
      }}
      onChangeGrouped={(next) => {
        onChangeGrouped?.(next);
        setOptionsOpen(false);
      }}
    />
  ) : null;

  return (
    <div className="flex min-h-0 max-h-full flex-col border-t border-sand bg-white px-3 pt-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] md:px-4">
      {notice && (
        <p className="mb-2 shrink-0 text-xs text-terracotta-dark" role="status">
          {notice}
        </p>
      )}
      {attachments.length > 0 && !previewVisible && (
        <>
          <div className="mb-1 flex shrink-0 items-center justify-between gap-2">
            <button
              type="button"
              className={clsx(
                'min-w-0 truncate text-left text-xs font-medium text-dark/70',
                !finePointer && 'cursor-pointer',
              )}
              onClick={() => {
                if (!finePointer) setPreviewOpen(true);
              }}
            >
              {filesCountLabel(attachments.length)}
            </button>
            {optionsMenu}
          </div>
          {previewList}
        </>
      )}
      <div className="flex shrink-0 items-end gap-2">
        <div ref={attachRoot} className="relative mb-0.5 shrink-0">
          <button
            type="button"
            aria-label="Прикрепить файл"
            aria-haspopup={finePointer ? 'menu' : 'dialog'}
            aria-expanded={attachOpen}
            aria-controls={attachOpen ? attachMenuId : undefined}
            disabled={disabled}
            onClick={onAttachClick}
            className="flex h-10 w-10 cursor-pointer items-center justify-center rounded-xl text-warm-gray transition-colors hover:bg-sand hover:text-primary disabled:cursor-not-allowed disabled:opacity-60"
          >
            <Paperclip size={18} aria-hidden />
          </button>
          {attachOpen && finePointer && (
            <AttachDropdown
              menuId={attachMenuId}
              photoLabel="Фото / Галерея"
              onPhoto={() => openPicker('photo')}
              onFile={() => openPicker('file')}
            />
          )}
        </div>
        <input
          ref={photoPicker}
          type="file"
          accept={PHOTO_ACCEPT}
          multiple
          tabIndex={-1}
          aria-hidden
          data-attach="photo"
          className="sr-only"
          onChange={(event) => {
            const list = event.target.files;
            if (list && list.length > 0) pickFiles([...list]);
            event.target.value = '';
          }}
        />
        <input
          ref={filePicker}
          type="file"
          multiple
          tabIndex={-1}
          aria-hidden
          data-attach="file"
          className="sr-only"
          onChange={(event) => {
            const list = event.target.files;
            if (list && list.length > 0) pickFiles([...list]);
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
            pickFiles(files);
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
      {attachOpen && !finePointer && (
        <BottomSheet
          label="Прикрепить"
          keyboardInset={keyboardInset}
          escapeCloses
          onClose={() => setAttachOpen(false)}
        >
          <div id={attachMenuId} className="flex flex-col gap-1 px-3 pb-3">
            <SheetAction icon={<ImageIcon size={20} aria-hidden />} label="Галерея" onClick={() => openPicker('photo')} />
            <SheetAction icon={<FileText size={20} aria-hidden />} label="Файл" onClick={() => openPicker('file')} />
          </div>
        </BottomSheet>
      )}
      {previewVisible && (
        <BottomSheet
          label="Предпросмотр вложений"
          keyboardInset={keyboardInset}
          tall
          escapeCloses={!optionsOpen}
          onClose={() => setPreviewOpen(false)}
          trailing={optionsMenu}
        >
          <div className="flex min-h-0 flex-1 flex-col">
            <div className="min-h-0 flex-1 overflow-y-auto overscroll-contain px-3 [-webkit-overflow-scrolling:touch]">
              {previewList}
            </div>
            <div className="flex shrink-0 items-end gap-2 border-t border-sand px-3 pt-3 pb-[max(0.75rem,env(safe-area-inset-bottom))]">
              <textarea
                ref={previewField}
                value={value}
                rows={1}
                placeholder="Добавьте подпись..."
                aria-label="Подпись"
                disabled={disabled}
                onChange={(event) => onChange(event.target.value)}
                onPaste={(event) => {
                  if (disabled || !onPickFiles) return;
                  const files = filesToAttachFromClipboard(event.clipboardData);
                  if (files.length === 0) return;
                  event.preventDefault();
                  pickFiles(files);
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
          </div>
        </BottomSheet>
      )}
    </div>
  );
}

function filesCountLabel(count: number): string {
  const mod10 = count % 10;
  const mod100 = count % 100;
  if (mod10 === 1 && mod100 !== 11) return `${count} файл`;
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return `${count} файла`;
  return `${count} файлов`;
}

function AttachDropdown({
  menuId,
  photoLabel,
  onPhoto,
  onFile,
}: {
  menuId: string;
  photoLabel: string;
  onPhoto: () => void;
  onFile: () => void;
}) {
  const first = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    first.current?.focus();
  }, []);
  const onKeyDown = (event: ReactKeyboardEvent<HTMLDivElement>) => {
    const items = [...event.currentTarget.querySelectorAll<HTMLButtonElement>('[role="menuitem"]')];
    const index = items.indexOf(document.activeElement as HTMLButtonElement);
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      items[(index + 1) % items.length]?.focus();
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      items[(index - 1 + items.length) % items.length]?.focus();
    } else if (event.key === 'Home') {
      event.preventDefault();
      items[0]?.focus();
    } else if (event.key === 'End') {
      event.preventDefault();
      items[items.length - 1]?.focus();
    }
  };
  return (
    <div
      id={menuId}
      role="menu"
      aria-label="Тип вложения"
      onKeyDown={onKeyDown}
      className="absolute bottom-full left-0 z-30 mb-2 w-52 rounded-[16px] border border-sand bg-white py-1 shadow-card"
    >
      <button
        ref={first}
        type="button"
        role="menuitem"
        className="flex min-h-11 w-full cursor-pointer items-center gap-3 rounded-[12px] px-3 py-2 text-left text-sm text-dark hover:bg-cream focus:bg-cream focus:outline-none"
        onClick={onPhoto}
      >
        <ImageIcon size={18} className="shrink-0 text-primary" aria-hidden />
        {photoLabel}
      </button>
      <button
        type="button"
        role="menuitem"
        className="flex min-h-11 w-full cursor-pointer items-center gap-3 rounded-[12px] px-3 py-2 text-left text-sm text-dark hover:bg-cream focus:bg-cream focus:outline-none"
        onClick={onFile}
      >
        <FileText size={18} className="shrink-0 text-primary" aria-hidden />
        Файл
      </button>
    </div>
  );
}

function SheetAction({
  icon,
  label,
  onClick,
}: {
  icon: ReactNode;
  label: string;
  onClick: () => void;
}) {
  return (
    <button
      type="button"
      className="flex min-h-12 w-full cursor-pointer items-center gap-3 rounded-[12px] px-3 py-2 text-left text-sm font-medium text-dark hover:bg-cream"
      onClick={onClick}
    >
      <span className="flex h-10 w-10 items-center justify-center rounded-full bg-sand text-primary">{icon}</span>
      {label}
    </button>
  );
}

function BottomSheet({
  label,
  keyboardInset,
  tall = false,
  trailing,
  escapeCloses = true,
  onClose,
  children,
}: {
  label: string;
  keyboardInset: number;
  tall?: boolean;
  trailing?: ReactNode;
  escapeCloses?: boolean;
  onClose: () => void;
  children: ReactNode;
}) {
  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (event.key === 'Escape' && escapeCloses) onClose();
    }
    document.addEventListener('keydown', onKeyDown);
    const previous = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    return () => {
      document.removeEventListener('keydown', onKeyDown);
      document.body.style.overflow = previous;
    };
  }, [escapeCloses, onClose]);

  return createPortal(
    <div className="fixed inset-0 z-50 flex flex-col justify-end" style={{ paddingBottom: keyboardInset }}>
      <button
        type="button"
        aria-label="Закрыть"
        className="absolute inset-0 bg-dark/40"
        onClick={onClose}
      />
      <div
        role="dialog"
        aria-modal="true"
        aria-label={label}
        className={clsx(
          'relative z-10 flex flex-col rounded-t-[20px] bg-white shadow-modal',
          tall ? 'max-h-[min(92dvh,100%)]' : 'pb-[max(0.75rem,env(safe-area-inset-bottom))]',
        )}
      >
        <div className="flex shrink-0 items-center justify-between px-3 pt-3 pb-2">
          <p className="font-heading text-sm font-semibold text-dark">{label}</p>
          <div className="flex items-center gap-1">
            {trailing}
            <CloseButton onClick={onClose} />
          </div>
        </div>
        {children}
      </div>
    </div>,
    document.body,
  );
}

function SendOptionsMenu({
  open,
  menuId,
  rootRef,
  sendAs,
  grouped,
  canChooseMode,
  canGroup,
  onToggle,
  onChangeSendMode,
  onChangeGrouped,
}: {
  open: boolean;
  menuId: string;
  rootRef: { current: HTMLDivElement | null };
  sendAs: 'photo' | 'file';
  grouped: boolean;
  canChooseMode: boolean;
  canGroup: boolean;
  onToggle: () => void;
  onChangeSendMode: (sendAs: 'photo' | 'file') => void;
  onChangeGrouped: (grouped: boolean) => void;
}) {
  return (
    <div ref={rootRef} className="relative shrink-0">
      <button
        type="button"
        aria-label="Параметры отправки"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={open ? menuId : undefined}
        onClick={onToggle}
        className="flex h-10 w-10 cursor-pointer items-center justify-center rounded-full text-warm-gray hover:bg-sand hover:text-primary"
      >
        <MoreVertical size={18} aria-hidden />
      </button>
      {open && (
        <div
          id={menuId}
          role="menu"
          aria-label="Параметры отправки"
          className="absolute right-0 bottom-full z-30 mb-1 w-56 rounded-[16px] border border-sand bg-white py-1 shadow-card"
        >
          {canChooseMode && (
            <>
              <button
                type="button"
                role="menuitemradio"
                aria-checked={sendAs === 'photo'}
                className="flex min-h-11 w-full cursor-pointer items-center justify-between rounded-[12px] px-3 py-2 text-left text-sm text-dark hover:bg-cream focus:bg-cream focus:outline-none"
                onClick={() => onChangeSendMode('photo')}
              >
                Сжатое фото
                {sendAs === 'photo' ? <span className="text-primary" aria-hidden>✓</span> : null}
              </button>
              <button
                type="button"
                role="menuitemradio"
                aria-checked={sendAs === 'file'}
                className="flex min-h-11 w-full cursor-pointer items-center justify-between rounded-[12px] px-3 py-2 text-left text-sm text-dark hover:bg-cream focus:bg-cream focus:outline-none"
                onClick={() => onChangeSendMode('file')}
              >
                Без сжатия
                {sendAs === 'file' ? <span className="text-primary" aria-hidden>✓</span> : null}
              </button>
            </>
          )}
          {canGroup && (
            <button
              type="button"
              role="menuitem"
              className="flex min-h-11 w-full cursor-pointer items-center rounded-[12px] px-3 py-2 text-left text-sm text-dark hover:bg-cream focus:bg-cream focus:outline-none"
              onClick={() => onChangeGrouped(!grouped)}
            >
              {grouped ? 'Без группировки' : 'Группировать'}
            </button>
          )}
        </div>
      )}
    </div>
  );
}

function AttachmentPreview({
  attachments,
  onRemove,
  onRetry,
}: {
  attachments: ComposerAttachment[];
  onRemove?: (key: string) => void;
  onRetry?: (key: string) => void;
}) {
  return (
    <div
      className="mb-2 flex min-h-0 max-h-[min(14rem,32dvh)] flex-col gap-2 overflow-y-auto overscroll-contain [-webkit-overflow-scrolling:touch] sm:max-h-[min(18rem,35dvh)] sm:flex-row sm:flex-wrap"
      aria-label="Выбранные файлы"
      tabIndex={0}
    >
      {attachments.map((item) => (
        <AttachmentChip key={item.key} item={item} onRemove={onRemove} onRetry={onRetry} />
      ))}
    </div>
  );
}

function useLocalImagePreview(file: File | null, contentType: string): string | null {
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    let cancelled = false;
    const apply = (value: string | null) => {
      if (!cancelled) setUrl(value);
    };
    if (!file || guessAttachmentKind(contentType || file.type) !== 'image') {
      queueMicrotask(() => apply(null));
      return () => {
        cancelled = true;
      };
    }
    if (typeof URL.createObjectURL !== 'function') {
      queueMicrotask(() => apply(null));
      return () => {
        cancelled = true;
      };
    }
    const next = URL.createObjectURL(file);
    queueMicrotask(() => apply(next));
    return () => {
      cancelled = true;
      URL.revokeObjectURL(next);
    };
  }, [file, contentType]);
  return url;
}

function AttachmentChip({
  item,
  onRemove,
  onRetry,
}: {
  item: ComposerAttachment;
  onRemove?: (key: string) => void;
  onRetry?: (key: string) => void;
}) {
  const preview = useLocalImagePreview(item.file, item.contentType);
  const failed = item.phase === 'error';
  const waiting = item.phase === 'queued';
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
          {status}
        </span>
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
