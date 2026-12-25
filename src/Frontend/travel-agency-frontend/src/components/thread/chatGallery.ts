import { showsRasterPreview } from '@/utils/media';
import type { ThreadFileView } from './MessageAttachments';

export type ChatGalleryImage = {
  key: string;
  id: string;
  name: string;
  sizeBytes: number;
};

type GalleryMessage = {
  id: string;
  files?: ThreadFileView[];
};

function displayName(file: ThreadFileView): string {
  const name = file.name.trim();
  return name || 'Изображение';
}

export function galleryImageKey(fileId: string, occurrence: number): string {
  return `${fileId}:${occurrence}`;
}

/** Номер повтора файла среди уже собранных картинок галереи, без привязки к id сообщения. */
export function galleryOccurrence(
  messages: GalleryMessage[],
  messageId: string,
  fileId: string,
  fileIndex: number,
  failed: Record<string, true> = {},
): number {
  let occurrence = 0;
  for (const message of messages) {
    const files = message.files ?? [];
    const last = message.id === messageId ? fileIndex : files.length - 1;
    for (let index = 0; index <= last && index < files.length; index += 1) {
      const file = files[index];
      if (!file || !isGalleryImage(file, failed) || file.id !== fileId) continue;
      if (message.id === messageId && index === fileIndex) return occurrence;
      occurrence += 1;
    }
    if (message.id === messageId) break;
  }
  return occurrence;
}

/** Картинка, которую можно открыть в галерее: проверенный растр с живой миниатюрой. */
export function isGalleryImage(file: ThreadFileView, failed: Record<string, true> = {}): boolean {
  return showsRasterPreview(file) && !failed[file.id];
}

/** Картинки диалога в порядке ленты: сообщения сверху вниз, внутри сообщения — порядок файлов. */
export function collectChatGalleryImages(
  messages: GalleryMessage[],
  failed: Record<string, true> = {},
): ChatGalleryImage[] {
  const images: ChatGalleryImage[] = [];
  const seen = new Map<string, number>();
  for (const message of messages) {
    for (const file of message.files ?? []) {
      if (!isGalleryImage(file, failed)) continue;
      const occurrence = seen.get(file.id) ?? 0;
      seen.set(file.id, occurrence + 1);
      images.push({
        key: galleryImageKey(file.id, occurrence),
        id: file.id,
        name: displayName(file),
        sizeBytes: file.sizeBytes,
      });
    }
  }
  return images;
}
