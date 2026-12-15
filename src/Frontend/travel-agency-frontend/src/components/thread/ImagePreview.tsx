import { Download } from 'lucide-react';
import { useState } from 'react';
import { Modal } from '@/components/ui';
import { formatByteSize, mediaOriginalUrl } from '@/utils/media';

type ImagePreviewProps = {
  mediaId: string;
  name: string;
  sizeBytes: number;
  onClose: () => void;
};

export default function ImagePreview({ mediaId, name, sizeBytes, onClose }: ImagePreviewProps) {
  const [failed, setFailed] = useState(false);
  const label = name.trim() || 'Изображение';
  const href = mediaOriginalUrl(mediaId);

  return (
    <Modal isOpen onClose={onClose} title="Просмотр изображения" size="lg" dialogLabel="Просмотр изображения">
      <p className="break-all text-sm font-medium text-dark">{label}</p>
      <p className="mt-1 text-xs text-warm-gray">{formatByteSize(sizeBytes)}</p>
      <div className="mt-4 flex min-h-40 items-center justify-center rounded-[16px] bg-sand">
        {failed ? (
          <p className="px-4 py-8 text-center text-sm text-dark/70">Не удалось показать изображение.</p>
        ) : (
          <img
            src={href}
            alt={label}
            className="max-h-[min(52vh,28rem)] w-full rounded-[16px] object-contain"
            onError={() => setFailed(true)}
          />
        )}
      </div>
      <div className="mt-4 flex justify-end">
        <a
          href={href}
          download={label}
          className="inline-flex cursor-pointer items-center justify-center gap-1.5 rounded-[12px] bg-primary px-4 py-2 font-heading text-sm font-semibold text-white shadow-button transition-colors hover:bg-primary-light active:bg-primary-dark focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary"
        >
          <Download size={16} aria-hidden />
          Скачать
        </a>
      </div>
    </Modal>
  );
}
