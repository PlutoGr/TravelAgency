import { showsRasterPreview } from '@/utils/media';
import type { ThreadFileView } from './MessageAttachments';

export type ChatGalleryImage = {
  key: string;
  id: string;
  messageId: string;
  fileIndex: number;
  name: string;
  sizeBytes: number;
};

export type GalleryOpenTarget = {
  messageId: string;
  messageIndex: number;
  fileId: string;
  fileIndex: number;
  fileIds: string[];
  knownMessageIds: string[];
};

function sameFiles(message: GalleryMessage, fileIds: string[]): boolean {
  const files = message.files ?? [];
  return files.length === fileIds.length && files.every((file, index) => file.id === fileIds[index]);
}

type GalleryMessage = {
  id: string;
  files?: ThreadFileView[];
};

function displayName(file: ThreadFileView): string {
  const name = file.name.trim();
  return name || 'Изображение';
}

export function galleryImageKey(messageId: string, fileId: string, fileIndex: number): string {
  return `${messageId}:${fileIndex}:${fileId}`;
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
  for (const message of messages) {
    (message.files ?? []).forEach((file, fileIndex) => {
      if (!isGalleryImage(file, failed)) return;
      images.push({
        key: galleryImageKey(message.id, file.id, fileIndex),
        id: file.id,
        messageId: message.id,
        fileIndex,
        name: displayName(file),
        sizeBytes: file.sizeBytes,
      });
    });
  }
  return images;
}

/** Ключ открытой картинки. Если локальное сообщение сменило id, ищет ту же копию по составу файлов. */
export function resolveGalleryOpenKey(
  messages: GalleryMessage[],
  target: GalleryOpenTarget,
  failed: Record<string, true> = {},
): string | null {
  const images = collectChatGalleryImages(messages, failed);
  const exact = galleryImageKey(target.messageId, target.fileId, target.fileIndex);
  if (images.some((image) => image.key === exact)) return exact;
  if (!target.messageId.startsWith('local:')) return null;
  if (messages.some((message) => message.id === target.messageId)) return null;
  const matches = messages.filter((message) => sameFiles(message, target.fileIds));
  const fresh = matches.filter((message) => !target.knownMessageIds.includes(message.id));
  const replacement = (fresh.length === 1 ? fresh[0] : null) ?? (matches.length === 1 ? matches[0] : null);
  const file = replacement?.files?.[target.fileIndex];
  if (!replacement || !file || file.id !== target.fileId || !isGalleryImage(file, failed)) return null;
  const remapped = galleryImageKey(replacement.id, file.id, target.fileIndex);
  return images.some((image) => image.key === remapped) ? remapped : null;
}
