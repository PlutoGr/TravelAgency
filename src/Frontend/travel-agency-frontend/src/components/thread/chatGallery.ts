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
  authorName: string;
  createdAt: string;
  avatarSrc?: string;
};

export type GalleryOpenTarget = {
  messageKey: string;
  fileId: string;
  fileIndex: number;
};

export type GalleryMessage = {
  id: string;
  clientMessageId?: string | null;
  authorName?: string;
  createdAt?: string;
  avatarSrc?: string;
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

/** Плитка альбома: растр, включая проверку и блокировку, пока миниатюра не сломалась. */
export function isAlbumTile(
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

/** Сообщение с фото: альбом из двух и больше плиток или одиночная живая миниатюра. */
export function messageHasPhotoLayout(
  files: ThreadFileView[] | undefined,
  failed: Record<string, true>,
  messageKey: string,
): boolean {
  if (!files || files.length === 0) return false;
  const albumCount = files.filter((file, fileIndex) => isAlbumTile(file, failed, messageKey, fileIndex)).length;
  if (albumCount >= 2) return true;
  return files.some(
    (file, fileIndex) => showsRasterPreview(file) && !failed[previewKey(messageKey, file, fileIndex)],
  );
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
        authorName: message.authorName?.trim() || '',
        createdAt: message.createdAt ?? '',
        avatarSrc: message.avatarSrc,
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
