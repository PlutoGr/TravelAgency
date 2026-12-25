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

export function galleryImageKey(messageId: string, fileId: string, fileIndex: number): string {
  return `${messageId}:${fileId}:${fileIndex}`;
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
        name: displayName(file),
        sizeBytes: file.sizeBytes,
      });
    });
  }
  return images;
}
