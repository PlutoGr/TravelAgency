import { describe, expect, it } from 'vitest';
import { collectChatGalleryImages, resolveGalleryOpenKey } from './chatGallery';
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
          image('a5', 'Пять.jpg', 'unavailable'),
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
    expect(images.map((item) => item.key)).toEqual(['m1:0:one', 'm2:0:a1', 'm2:4:a4', 'm4:0:two']);
  });

  it('не включает картинку без миниатюры', () => {
    const images = collectChatGalleryImages(
      [{ id: 'm1', files: [image('live', 'Живая.jpg'), image('gone', 'Битая.jpg')] }],
      { 'm1:1:gone': true },
    );
    expect(images.map((item) => item.id)).toEqual(['live']);
    const copies = collectChatGalleryImages(
      [
        { id: 'm1', files: [image('same', 'Раз.jpg')] },
        { id: 'm2', files: [image('same', 'Раз.jpg')] },
      ],
      { 'm1:0:same': true },
    );
    expect(copies.map((item) => item.key)).toEqual(['m2:0:same']);
  });

  it('различает повтор одного файла и держит ключ при смене id локального сообщения', () => {
    const messages = [
      { id: 'm1', files: [image('same', 'Раз.jpg')] },
      { id: 'local:черновик', clientMessageId: 'черновик', files: [image('same', 'Раз.jpg')] },
    ];
    expect(collectChatGalleryImages(messages).map((item) => item.key)).toEqual(['m1:0:same', 'c:черновик:0:same']);
    expect(
      resolveGalleryOpenKey(
        [
          { id: 'раньше', files: [image('same', 'Раз.jpg')] },
          { id: 'm1', files: [image('same', 'Раз.jpg')] },
          { id: 'local:черновик', clientMessageId: 'черновик', files: [image('same', 'Раз.jpg')] },
        ],
        { messageKey: 'm1', fileId: 'same', fileIndex: 0 },
      ),
    ).toBe('m1:0:same');
    expect(
      resolveGalleryOpenKey(
        [
          { id: 'раньше', files: [image('other', 'Другое.jpg')] },
          { id: 'm1', files: [image('same', 'Раз.jpg')] },
          { id: 'сервер', clientMessageId: 'черновик', files: [image('same', 'Раз.jpg')] },
        ],
        { messageKey: 'c:черновик', fileId: 'same', fileIndex: 0 },
      ),
    ).toBe('c:черновик:0:same');
    expect(
      resolveGalleryOpenKey(
        [
          { id: 'm1', files: [image('same', 'Раз.jpg')] },
          { id: 'сервер', files: [image('same', 'Раз.jpg')] },
        ],
        { messageKey: 'удалённое', fileId: 'same', fileIndex: 0 },
      ),
    ).toBeNull();
    expect(
      resolveGalleryOpenKey([{ id: 'm1', files: [image('same', 'Раз.jpg')] }], {
        messageKey: 'c:черновик',
        fileId: 'same',
        fileIndex: 0,
      }),
    ).toBeNull();
  });
});
