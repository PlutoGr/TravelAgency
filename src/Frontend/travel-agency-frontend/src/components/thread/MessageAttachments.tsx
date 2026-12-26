import type { ReactNode } from 'react';
import {
  AlertCircle,
  Download,
  File,
  FileArchive,
  FileImage,
  FileText,
  LoaderCircle,
  ShieldCheck,
  ShieldX,
} from 'lucide-react';
import clsx from 'clsx';
import {
  formatByteSize,
  mediaFeedPreviewSrcSet,
  mediaFeedPreviewUrl,
  mediaOriginalUrl,
  showsRasterPreview,
} from '@/utils/media';
import HighlightedText from './HighlightedText';

export type ThreadFileView = {
  id: string;
  name: string;
  sizeBytes: number;
  contentType: string;
  kind: 'image' | 'file';
  scanStatus: 'pending' | 'clean' | 'blocked' | 'unavailable' | 'unknown' | 'stalled';
};

type MessageAttachmentsProps = {
  files: ThreadFileView[];
  own: boolean;
  messageKey: string;
  failed: Record<string, true>;
  onFail: (key: string) => void;
  onOpen: (file: ThreadFileView, opener: HTMLElement, fileIndex: number) => void;
  onRetryScan?: (id: string) => void;
  onLayout?: () => void;
  query?: string;
  current?: boolean;
  caption?: ReactNode;
};

function FileGlyph({ file }: { file: ThreadFileView }) {
  const type = file.contentType.toLowerCase();
  const ext = file.name.split('.').pop()?.toLowerCase() ?? '';
  const icon =
    file.scanStatus === 'blocked' || file.scanStatus === 'unavailable'
      ? 'alert'
      : type.startsWith('image/') || ['jpg', 'jpeg', 'png', 'gif', 'webp', 'svg'].includes(ext)
        ? 'image'
        : type.includes('pdf') || ext === 'pdf' || type.includes('word') || ['doc', 'docx', 'txt'].includes(ext)
          ? 'text'
          : type.includes('zip') || ['zip', 'rar', '7z'].includes(ext)
            ? 'archive'
            : 'file';
  if (icon === 'alert') return <AlertCircle size={18} aria-hidden />;
  if (icon === 'image') return <FileImage size={18} aria-hidden />;
  if (icon === 'text') return <FileText size={18} aria-hidden />;
  if (icon === 'archive') return <FileArchive size={18} aria-hidden />;
  return <File size={18} aria-hidden />;
}

function displayName(file: ThreadFileView): string {
  const name = file.name.trim();
  return name || 'Файл';
}

function isAlbumRaster(file: ThreadFileView): boolean {
  if (file.kind !== 'image') return false;
  const type = file.contentType.toLowerCase().split(';')[0]?.trim() ?? '';
  if (type.includes('svg') || type.includes('html') || type.includes('xml')) return false;
  if (type === '') return true;
  return type === 'image/jpeg' || type === 'image/png' || type === 'image/webp' || type === 'image/gif';
}

function previewKey(messageKey: string, file: ThreadFileView, fileIndex: number): string {
  return `${messageKey}:${fileIndex}:${file.id}`;
}

function isAlbumTile(
  file: ThreadFileView,
  failed: Record<string, true>,
  messageKey: string,
  fileIndex: number,
): boolean {
  if (!isAlbumRaster(file)) return false;
  if (
    file.scanStatus === 'pending' ||
    file.scanStatus === 'blocked' ||
    file.scanStatus === 'unavailable' ||
    file.scanStatus === 'unknown' ||
    file.scanStatus === 'stalled'
  ) {
    return true;
  }
  return showsRasterPreview(file) && !failed[previewKey(messageKey, file, fileIndex)];
}

function albumGridClass(count: number): string {
  if (count === 2 || count === 3 || count === 4) return 'grid-cols-2';
  if (count === 5 || count === 7 || count === 10) return 'grid-cols-6';
  if (count === 8) return 'grid-cols-4';
  return 'grid-cols-3';
}

function albumTileClass(count: number, index: number): string {
  if (count === 3) return index === 0 ? 'row-span-2' : '';
  if (count === 5) return index < 2 ? 'col-span-3' : 'col-span-2';
  if (count === 7) return index < 4 ? 'col-span-3' : 'col-span-2';
  if (count === 10) return index < 2 || index >= 8 ? 'col-span-3' : 'col-span-2';
  return '';
}

export default function MessageAttachments({
  files,
  own,
  messageKey,
  failed,
  onFail,
  onOpen,
  onRetryScan,
  onLayout,
  query = '',
  current = false,
  caption,
}: MessageAttachmentsProps) {
  const muted = own ? 'text-white/75' : 'text-warm-gray';
  const album = files.filter((file, fileIndex) => isAlbumTile(file, failed, messageKey, fileIndex));
  const grouped = album.length >= 2;
  const rest = grouped
    ? files.filter((file, fileIndex) => !isAlbumTile(file, failed, messageKey, fileIndex))
    : files;

  const rows = grouped ? rest : files;

  return (
    <div className="flex min-w-0 flex-col">
      {!grouped && caption}
      {grouped ? (
        <div
          role="group"
          aria-label={`Альбом, фото: ${album.length}`}
          className={clsx(
            'mt-1 grid w-full max-w-[320px] gap-0.5 overflow-hidden rounded-xl',
            album.length === 3 && 'grid-rows-2',
            albumGridClass(album.length),
          )}
        >
          {album.map((file, index) => (
            <AlbumTile
              key={file.id}
              file={file}
              fileIndex={files.indexOf(file)}
              own={own}
              className={albumTileClass(album.length, index)}
              square={!(album.length === 3 && index === 0)}
              onOpen={(opener) => onOpen(file, opener, files.indexOf(file))}
              onRetryScan={onRetryScan}
              onLayout={onLayout}
              onFail={() => onFail(previewKey(messageKey, file, files.indexOf(file)))}
            />
          ))}
        </div>
      ) : null}
      {rows.length > 0 && (
        <div className="mt-1 flex min-w-0 flex-col gap-2">
          {rows.map((file) => {
            const name = displayName(file);
            const fileIndex = files.indexOf(file);
            const preview = !grouped && showsRasterPreview(file) && !failed[previewKey(messageKey, file, fileIndex)];
            if (preview) {
              return (
                <button
                  key={file.id}
                  type="button"
                  className={clsx(
                    'block w-full max-w-[220px] cursor-zoom-in overflow-hidden rounded-xl focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2',
                    own ? 'focus-visible:outline-white' : 'focus-visible:outline-primary',
                  )}
                  aria-label={`Открыть фото ${name}`}
                  data-gallery-file={file.id}
                  data-gallery-index={fileIndex}
                  onClick={(event) => onOpen(file, event.currentTarget, fileIndex)}
                >
                  <img
                    src={mediaFeedPreviewUrl(file.id)}
                    srcSet={mediaFeedPreviewSrcSet(file.id)}
                    sizes="220px"
                    alt=""
                    className="max-h-48 w-full object-cover"
                    onLoad={onLayout}
                    onError={() => onFail(previewKey(messageKey, file, fileIndex))}
                  />
                </button>
              );
            }
            return (
              <FileRow
                key={file.id}
                file={file}
                name={name}
                own={own}
                muted={muted}
                pending={file.scanStatus === 'pending'}
                query={query}
                current={current}
                onRetryScan={onRetryScan}
              />
            );
          })}
        </div>
      )}
      {grouped && caption ? <div className="mt-1">{caption}</div> : null}
    </div>
  );
}

function AlbumTile({
  file,
  fileIndex,
  own,
  className,
  square,
  onOpen,
  onRetryScan,
  onLayout,
  onFail,
}: {
  file: ThreadFileView;
  fileIndex: number;
  own: boolean;
  className: string;
  square: boolean;
  onOpen: (opener: HTMLElement) => void;
  onRetryScan?: (id: string) => void;
  onLayout?: () => void;
  onFail: () => void;
}) {
  const name = displayName(file);
  const frame = clsx(
    'relative min-h-[4.5rem] min-w-0 overflow-hidden',
    square && 'aspect-square',
    className,
  );
  if (file.scanStatus !== 'clean') {
    const pending = file.scanStatus === 'pending';
    const stalled = file.scanStatus === 'stalled';
    const unavailable = file.scanStatus === 'unavailable';
    const unknown = file.scanStatus === 'unknown';
    const label = pending
      ? `${name}. Проверяется. Скачать пока нельзя`
      : stalled
        ? `${name}. Проверка затянулась`
        : unknown
          ? `${name}. Статус неизвестен`
          : unavailable
            ? `${name}. Файл недоступен`
            : `${name}. Заблокирован. Файл недоступен`;
    const caption = pending
      ? 'Проверяется'
      : stalled
        ? 'Проверка затянулась'
        : unknown
          ? 'Статус неизвестен'
          : unavailable
            ? 'Файл недоступен'
            : 'Заблокирован';
    return (
      <div
        role="img"
        className={clsx(
          frame,
          'flex flex-col items-center justify-center gap-1 px-0.5 text-center',
          own ? 'bg-white/15 text-white' : 'bg-white text-dark',
        )}
        data-pending-media={pending || unknown ? file.id : undefined}
        aria-label={label}
      >
        {pending ? (
          <LoaderCircle size={18} className="shrink-0 animate-spin" aria-hidden />
        ) : (
          <ShieldX size={18} className={clsx('shrink-0', own ? 'text-white' : 'text-terracotta-dark')} aria-hidden />
        )}
        <span className="max-w-full text-[11px] leading-tight [overflow-wrap:anywhere]">{caption}</span>
        {stalled || unknown ? (
          <button
            type="button"
            className={clsx(
              'rounded-[12px] px-2 py-0.5 text-[11px] font-heading font-semibold focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2',
              own ? 'bg-white text-primary focus-visible:outline-white' : 'bg-primary text-white focus-visible:outline-primary',
            )}
            onClick={() => onRetryScan?.(file.id)}
          >
            Повторить
          </button>
        ) : null}
      </div>
    );
  }
  return (
    <button
      type="button"
      className={clsx(
        frame,
        'block cursor-zoom-in focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-[-2px]',
        own ? 'focus-visible:outline-white' : 'focus-visible:outline-primary',
      )}
      aria-label={`Открыть фото ${name}`}
      data-gallery-file={file.id}
      data-gallery-index={fileIndex}
      onClick={(event) => onOpen(event.currentTarget)}
    >
      <img
        src={mediaFeedPreviewUrl(file.id)}
        srcSet={mediaFeedPreviewSrcSet(file.id)}
        sizes="160px"
        alt=""
        className="h-full w-full object-cover"
        onLoad={onLayout}
        onError={onFail}
      />
    </button>
  );
}

function FileRow({
  file,
  name,
  own,
  muted,
  pending,
  query,
  current,
  onRetryScan,
}: {
  file: ThreadFileView;
  name: string;
  own: boolean;
  muted: string;
  pending: boolean;
  query: string;
  current: boolean;
  onRetryScan?: (id: string) => void;
}) {
  const blocked = file.scanStatus === 'blocked';
  const clean = file.scanStatus === 'clean';
  const unavailable = file.scanStatus === 'unavailable';
  const unknown = file.scanStatus === 'unknown';
  const stalled = file.scanStatus === 'stalled';
  return (
    <div
      className="flex min-w-0 items-center gap-2"
      data-pending-media={pending || unknown ? file.id : undefined}
    >
      <span
        className={clsx(
          'flex h-9 w-9 shrink-0 items-center justify-center rounded-lg',
          own ? 'bg-white/15 text-white' : 'bg-white text-primary',
        )}
      >
        <FileGlyph file={file} />
      </span>
      <span className="min-w-0 flex-1">
        <span className="block truncate text-sm font-medium" title={name}>
          {blocked ? name : <HighlightedText text={name} query={query} current={current} own={own} />}
        </span>
        <span className={clsx('block text-xs', muted)}>{formatByteSize(file.sizeBytes)}</span>
        <span
          className={clsx(
            'mt-0.5 flex flex-wrap items-center gap-1 text-[11px]',
            (blocked || unavailable) && !own ? 'text-terracotta-dark' : muted,
          )}
        >
          {file.scanStatus === 'pending' && (
            <>
              <LoaderCircle size={13} className="shrink-0 animate-spin" aria-hidden />
              Проверяется. Скачать пока нельзя
            </>
          )}
          {stalled && (
            <>
              Проверка затянулась
              <button
                type="button"
                className={clsx(
                  'rounded-[12px] px-2 py-0.5 font-heading font-semibold focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2',
                  own ? 'bg-white text-primary focus-visible:outline-white' : 'bg-primary text-white focus-visible:outline-primary',
                )}
                onClick={() => onRetryScan?.(file.id)}
              >
                Повторить
              </button>
            </>
          )}
          {clean && (
            <>
              <ShieldCheck size={13} className="shrink-0" aria-hidden />
              Проверен
            </>
          )}
          {blocked && (
            <>
              <ShieldX size={13} className="shrink-0" aria-hidden />
              Заблокирован. Файл недоступен
            </>
          )}
          {unavailable && (
            <>
              <AlertCircle size={13} className="shrink-0" aria-hidden />
              Файл недоступен
            </>
          )}
          {unknown && (
            <>
              Статус неизвестен
              <button
                type="button"
                className={clsx(
                  'rounded-[12px] px-2 py-0.5 font-heading font-semibold focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2',
                  own ? 'bg-white text-primary focus-visible:outline-white' : 'bg-primary text-white focus-visible:outline-primary',
                )}
                onClick={() => onRetryScan?.(file.id)}
              >
                Повторить
              </button>
            </>
          )}
        </span>
      </span>
      {clean && (
        <a
          href={mediaOriginalUrl(file.id)}
          download={name}
          aria-label={`Скачать ${name}`}
          title="Файл скачивается, а не открывается в браузере"
          className={clsx(
            'inline-flex shrink-0 cursor-pointer items-center justify-center gap-1.5 rounded-[12px] px-4 py-2 font-heading text-sm font-semibold shadow-button transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary',
            own
              ? 'bg-white text-primary hover:bg-cream'
              : 'bg-primary text-white hover:bg-primary-light active:bg-primary-dark',
          )}
        >
          <Download size={18} aria-hidden />
        </a>
      )}
    </div>
  );
}
