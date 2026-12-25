import { describe, expect, it } from 'vitest';
import { collectChatGalleryImages } from './chatGallery';
import type { ThreadFileView } from './MessageAttachments';

function image(
  id: string,
  name: string,
  scanStatus: ThreadFileView['scanStatus'] = 'clean',
  contentType = 'image/jpeg',
): ThreadFileView {
  return {
    id,
    name,
    sizeBytes: 2048,
    contentType,
    kind: 'image',
    scanStatus,
  };
}

describe('галерея картинок диалога', () => {
  it('собирает картинки в порядке ленты и внутри альбома, пропуская проверку и блокировку', () => {
    const images = collectChatGalleryImages([
      { id: 'm1', files: [image('one', 'Один.jpg')] },
      {
        id: 'm2',
        files: [
          image('a1', 'Раз.jpg'),
          image('a2', 'Два.jpg', 'pending'),
          image('a3', 'Три.jpg', 'blocked'),
          image('a4', 'Четыре.jpg'),
          {
            id: 'pdf',
            name: 'Договор.pdf',
            sizeBytes: 10,
            contentType: 'application/pdf',
            kind: 'file',
            scanStatus: 'clean',
          },
        ],
      },
      { id: 'm3', files: [image('svg', 'Знак.svg', 'clean', 'image/svg+xml')] },
      { id: 'm4', files: [image('two', 'Пять.jpg')] },
    ]);

    expect(images.map((item) => item.id)).toEqual(['one', 'a1', 'a4', 'two']);
    expect(images.map((item) => item.name)).toEqual(['Один.jpg', 'Раз.jpg', 'Четыре.jpg', 'Пять.jpg']);
    expect(images.map((item) => item.key)).toEqual(['m1:one:0', 'm2:a1:0', 'm2:a4:3', 'm4:two:0']);
  });

  it('не включает картинку без миниатюры', () => {
    const images = collectChatGalleryImages(
      [{ id: 'm1', files: [image('live', 'Живая.jpg'), image('gone', 'Битая.jpg')] }],
      { gone: true },
    );
    expect(images.map((item) => item.id)).toEqual(['live']);
  });

  it('различает повтор одного файла в разных сообщениях', () => {
    const images = collectChatGalleryImages([
      { id: 'm1', files: [image('same', 'Раз.jpg')] },
      { id: 'm2', files: [image('same', 'Раз.jpg')] },
    ]);
    expect(images.map((item) => item.key)).toEqual(['m1:same:0', 'm2:same:0']);
  });
});
