import { showsRasterPreview } from '@/utils/media';
import type { ThreadFileView } from './MessageAttachments';

export type ChatGalleryImage = {
  key: string;
  id: string;
  messageId: string;
  messageKey: string;
  fileIndex: number;
  name: string;
  sizeBytes: number;
};

export type GalleryOpenTarget = {
  messageKey: string;
  fileId: string;
  fileIndex: number;
};

export type GalleryMessage = {
  id: string;
  clientMessageId?: string | null;
  files?: ThreadFileView[];
};

function displayName(file: ThreadFileView): string {
  const name = file.name.trim();
  return name || 'Изображение';
}

/** Стабильный ключ сообщения: clientMessageId переживает смену локального id на серверный. */
export function galleryMessageKey(message: GalleryMessage): string {
  return message.clientMessageId ? `c:${message.clientMessageId}` : message.id;
}

export function galleryImageKey(messageKey: string, fileId: string, fileIndex: number): string {
  return `${messageKey}:${fileIndex}:${fileId}`;
}

/** Картинка, которую можно открыть в галерее: проверенный растр с живой миниатюрой. */
export function isGalleryImage(
  file: ThreadFileView,
  failed: Record<string, true> = {},
  occurrenceKey = file.id,
): boolean {
  return showsRasterPreview(file) && !failed[occurrenceKey];
}

/** Картинки диалога в порядке ленты: сообщения сверху вниз, внутри сообщения — порядок файлов. */
export function collectChatGalleryImages(
  messages: GalleryMessage[],
  failed: Record<string, true> = {},
): ChatGalleryImage[] {
  const images: ChatGalleryImage[] = [];
  for (const message of messages) {
    const messageKey = galleryMessageKey(message);
    (message.files ?? []).forEach((file, fileIndex) => {
      const key = galleryImageKey(messageKey, file.id, fileIndex);
      if (!isGalleryImage(file, failed, key)) return;
      images.push({
        key,
        id: file.id,
        messageId: message.id,
        messageKey,
        fileIndex,
        name: displayName(file),
        sizeBytes: file.sizeBytes,
      });
    });
  }
  return images;
}

/** Ключ открытой картинки. Нет в загруженной ленте — галерея закрывается. */
export function resolveGalleryOpenKey(
  messages: GalleryMessage[],
  target: GalleryOpenTarget,
  failed: Record<string, true> = {},
): string | null {
  const images = collectChatGalleryImages(messages, failed);
  const exact = galleryImageKey(target.messageKey, target.fileId, target.fileIndex);
  return images.some((image) => image.key === exact) ? exact : null;
}
