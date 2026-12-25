import { describe, expect, it } from 'vitest';
import { filesFromClipboard } from './clipboardFiles';

function fileOf(name: string, type: string): File {
  return new File([new Uint8Array([1, 2, 3])], name, { type });
}

describe('filesFromClipboard', () => {
  it('берёт файлы из списка буфера', () => {
    const shot = fileOf('снимок.png', 'image/png');
    const data = { files: [shot], items: [] } as unknown as DataTransfer;
    expect(filesFromClipboard(data)).toEqual([shot]);
  });

  it('берёт снимок из items, если список files пуст', () => {
    const shot = fileOf('image.png', 'image/png');
    const data = {
      files: [],
      items: [
        { kind: 'string', type: 'text/plain', getAsFile: () => null },
        { kind: 'file', type: 'image/png', getAsFile: () => shot },
      ],
    } as unknown as DataTransfer;
    expect(filesFromClipboard(data)).toEqual([shot]);
  });

  it('обычный текст без файлов не даёт вложений', () => {
    const data = {
      files: [],
      items: [{ kind: 'string', type: 'text/plain', getAsFile: () => null }],
    } as unknown as DataTransfer;
    expect(filesFromClipboard(data)).toEqual([]);
    expect(filesFromClipboard(null)).toEqual([]);
  });
});
