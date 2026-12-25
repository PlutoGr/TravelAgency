import { describe, expect, it } from 'vitest';
import { filesFromClipboard, filesToAttachFromClipboard } from './clipboardFiles';

function fileOf(name: string, type: string): File {
  return new File([new Uint8Array([1, 2, 3])], name, { type });
}

function clipboard(payload: {
  files?: File[];
  text?: string;
  html?: string;
  rtf?: string;
  itemsOnly?: boolean;
}): DataTransfer {
  const files = payload.files ?? [];
  return {
    files: payload.itemsOnly ? [] : files,
    items: [
      ...(payload.text
        ? [{ kind: 'string' as const, type: 'text/plain', getAsFile: () => null }]
        : []),
      ...files.map((file) => ({
        kind: 'file' as const,
        type: file.type,
        getAsFile: () => file,
      })),
    ],
    getData: (type: string) => {
      if (type === 'text/plain' || type === 'text') return payload.text ?? '';
      if (type === 'text/html') return payload.html ?? '';
      if (type === 'text/rtf') return payload.rtf ?? '';
      return '';
    },
  } as unknown as DataTransfer;
}

describe('filesFromClipboard', () => {
  it('берёт файлы из списка буфера', () => {
    const shot = fileOf('снимок.png', 'image/png');
    expect(filesFromClipboard(clipboard({ files: [shot] }))).toEqual([shot]);
  });

  it('берёт снимок из items, если список files пуст', () => {
    const shot = fileOf('image.png', 'image/png');
    expect(filesFromClipboard(clipboard({ files: [shot], itemsOnly: true }))).toEqual([shot]);
  });

  it('обычный текст без файлов не даёт вложений', () => {
    expect(filesFromClipboard(clipboard({ text: 'привет' }))).toEqual([]);
    expect(filesFromClipboard(null)).toEqual([]);
  });
});

describe('filesToAttachFromClipboard', () => {
  it('снимок без текста становится вложением', () => {
    const shot = fileOf('image.png', 'image/png');
    expect(filesToAttachFromClipboard(clipboard({ files: [shot] }))).toEqual([shot]);
  });

  it('текст Word с картинкой выделения остаётся текстом', () => {
    const bitmap = fileOf('image.png', 'image/png');
    expect(
      filesToAttachFromClipboard(
        clipboard({
          files: [bitmap],
          text: 'Добрый день',
          html: '<p>Добрый день</p>',
          rtf: '{\\rtf1 Добрый день}',
        }),
      ),
    ).toEqual([]);
  });

  it('скопированный с диска файл остаётся вложением даже с путём в тексте', () => {
    const doc = fileOf('ваучер.pdf', 'application/pdf');
    expect(
      filesToAttachFromClipboard(clipboard({ files: [doc], text: 'C:\\Docs\\ваучер.pdf' })),
    ).toEqual([doc]);
  });

  it('картинка со страницы со ссылкой остаётся вложением', () => {
    const shot = fileOf('image.png', 'image/png');
    expect(
      filesToAttachFromClipboard(
        clipboard({
          files: [shot],
          text: 'https://example.com/photo.png',
          html: '<img src="https://example.com/photo.png">',
        }),
      ),
    ).toEqual([shot]);
  });

  it('скопированная картинка с пробелом в имени остаётся вложением', () => {
    const shot = fileOf('Мой снимок.png', 'image/png');
    expect(
      filesToAttachFromClipboard(
        clipboard({ files: [shot], text: 'C:\\Users\\Public\\Мой снимок.png' }),
      ),
    ).toEqual([shot]);
  });

  it('картинка с data-ссылкой остаётся вложением', () => {
    const shot = fileOf('image.png', 'image/png');
    expect(
      filesToAttachFromClipboard(
        clipboard({ files: [shot], text: 'data:image/png;base64,aaa' }),
      ),
    ).toEqual([shot]);
  });

  it('текст с косой чертой рядом с картинкой остаётся текстом', () => {
    const shot = fileOf('image.png', 'image/png');
    expect(
      filesToAttachFromClipboard(clipboard({ files: [shot], text: 'дата 25/12/2026' })),
    ).toEqual([]);
  });

  it('несколько скопированных картинок остаются вложением', () => {
    const first = fileOf('снимок 1.png', 'image/png');
    const second = fileOf('снимок 2.png', 'image/png');
    expect(
      filesToAttachFromClipboard(
        clipboard({ files: [first, second], text: 'снимок 1.png\nснимок 2.png' }),
      ),
    ).toEqual([first, second]);
  });
});
