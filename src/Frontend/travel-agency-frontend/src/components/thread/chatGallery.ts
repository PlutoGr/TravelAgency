import { showsRasterPreview } from '@/utils/media';
import type { ThreadFileView } from './MessageAttachments';

export type ChatGalleryImage = {
  id: string;
  name: string;
  sizeBytes: number;
};

type GalleryMessage = {
  files?: ThreadFileView[];
};

function displayName(file: ThreadFileView): string {
  const name = file.name.trim();
  return name || 'Изображение';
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
    for (const file of message.files ?? []) {
      if (!isGalleryImage(file, failed)) continue;
      images.push({
        id: file.id,
        name: displayName(file),
        sizeBytes: file.sizeBytes,
      });
    }
  }
  return images;
}
