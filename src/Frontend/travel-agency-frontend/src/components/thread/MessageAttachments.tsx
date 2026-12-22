import { useState } from 'react';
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
import { formatByteSize, mediaFeedPreviewUrl, mediaOriginalUrl, showsRasterPreview } from '@/utils/media';
import HighlightedText from './HighlightedText';
import ImagePreview from './ImagePreview';

export type ThreadFileView = {
  id: string;
  name: string;
  sizeBytes: number;
  contentType: string;
  kind: 'image' | 'file';
  scanStatus: 'pending' | 'clean' | 'blocked';
};

type MessageAttachmentsProps = {
  files: ThreadFileView[];
  own: boolean;
  onLayout?: () => void;
  query?: string;
  current?: boolean;
};

function FileGlyph({ file }: { file: ThreadFileView }) {
  const type = file.contentType.toLowerCase();
  const ext = file.name.split('.').pop()?.toLowerCase() ?? '';
  const icon =
    file.scanStatus === 'blocked'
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

export default function MessageAttachments({ files, own, onLayout, query = '', current = false }: MessageAttachmentsProps) {
  const [failed, setFailed] = useState<Record<string, true>>({});
  const [open, setOpen] = useState<ThreadFileView | null>(null);
  const muted = own ? 'text-white/75' : 'text-warm-gray';

  return (
    <div className="mt-1 flex flex-col gap-2">
      {files.map((file) => {
        const name = displayName(file);
        const preview = showsRasterPreview(file) && !failed[file.id];
        if (preview) {
          return (
            <button
              key={file.id}
              type="button"
              className="block w-full max-w-[220px] cursor-zoom-in overflow-hidden rounded-xl"
              aria-label={`Открыть фото ${name}`}
              onClick={() => setOpen(file)}
            >
              <img
                src={mediaFeedPreviewUrl(file.id)}
                alt=""
                className="max-h-48 w-full object-cover"
                onLoad={onLayout}
                onError={() => setFailed((prev) => ({ ...prev, [file.id]: true }))}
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
          />
        );
      })}
      {open && (
        <ImagePreview
          mediaId={open.id}
          name={displayName(open)}
          sizeBytes={open.sizeBytes}
          onClose={() => setOpen(null)}
        />
      )}
    </div>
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
}: {
  file: ThreadFileView;
  name: string;
  own: boolean;
  muted: string;
  pending: boolean;
  query: string;
  current: boolean;
}) {
  const blocked = file.scanStatus === 'blocked';
  const clean = file.scanStatus === 'clean';
  return (
    <div
      className="flex min-w-0 items-center gap-2"
      data-pending-media={pending ? file.id : undefined}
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
        <span className={clsx('mt-0.5 flex items-center gap-1 text-[11px]', blocked && !own ? 'text-terracotta-dark' : muted)}>
          {file.scanStatus === 'pending' && (
            <>
              <LoaderCircle size={13} className="shrink-0 animate-spin" aria-hidden />
              Проверяется. Скачать пока нельзя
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
