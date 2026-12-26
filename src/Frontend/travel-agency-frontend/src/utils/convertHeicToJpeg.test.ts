import { afterEach, describe, expect, it, vi } from 'vitest';
import { convertHeicToJpeg, HEIC_PREPARE_ERROR, jpegNameFromHeic } from './convertHeicToJpeg';

const heicTo = vi.fn();

vi.mock('heic-to', () => ({
  heicTo: (...args: unknown[]) => heicTo(...args),
}));

afterEach(() => {
  heicTo.mockReset();
});

describe('convertHeicToJpeg', () => {
  it('меняет расширение HEIC и HEIF на .jpg', () => {
    expect(jpegNameFromHeic('море.heic')).toBe('море.jpg');
    expect(jpegNameFromHeic('море.HEIF')).toBe('море.jpg');
    expect(jpegNameFromHeic('без-расширения')).toBe('без-расширения.jpg');
  });

  it('конвертирует HEIC в JPEG через ленивый импорт heic-to', async () => {
    const jpeg = new Blob([new Uint8Array([0xff, 0xd8, 0xff, 0x01])], { type: 'image/jpeg' });
    heicTo.mockResolvedValue(jpeg);
    const source = new File([new Uint8Array([1, 2, 3, 4])], 'море.heic', { type: 'image/heic' });

    const result = await convertHeicToJpeg(source);

    expect(heicTo).toHaveBeenCalledWith({ blob: source, type: 'image/jpeg', quality: 0.92 });
    expect(result).toBeInstanceOf(File);
    expect(result.name).toBe('море.jpg');
    expect(result.type).toBe('image/jpeg');
    expect(result.size).toBe(jpeg.size);
  });

  it('при сбое конвертации отдаёт понятную ошибку на русском', async () => {
    heicTo.mockRejectedValue(new Error('decode failed'));
    const source = new File([new Uint8Array([1, 2, 3])], 'битый.heic', { type: '' });

    await expect(convertHeicToJpeg(source)).rejects.toThrow(HEIC_PREPARE_ERROR);
  });

  it('пустой результат конвертации тоже считается ошибкой', async () => {
    heicTo.mockResolvedValue(new Blob([], { type: 'image/jpeg' }));
    const source = new File([new Uint8Array([1])], 'пусто.heif', { type: 'image/heif' });

    await expect(convertHeicToJpeg(source)).rejects.toThrow(HEIC_PREPARE_ERROR);
  });
});
