import { describe, expect, it, vi } from 'vitest';
import {
  canSendChatPhoto,
  compressChatPhoto,
  drawOrientedImage,
  fitChatPhotoSize,
  isAnimatedWebp,
  readJpegOrientation,
} from './compressChatPhoto';

function jpegWithOrientation(orientation: number): Uint8Array {
  const tiff = new Uint8Array([
    0x49, 0x49, 0x2a, 0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x00, 0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00,
    orientation, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
  ]);
  const payload = new Uint8Array(6 + tiff.length);
  payload.set([0x45, 0x78, 0x69, 0x66, 0x00, 0x00]);
  payload.set(tiff, 6);
  const size = payload.length + 2;
  const out = new Uint8Array(4 + size);
  out[0] = 0xff;
  out[1] = 0xd8;
  out[2] = 0xff;
  out[3] = 0xe1;
  out[4] = (size >> 8) & 0xff;
  out[5] = size & 0xff;
  out.set(payload, 6);
  return out;
}

function webpWithAnim(): Uint8Array {
  const bytes = new Uint8Array(12 + 8 + 4);
  bytes.set([0x52, 0x49, 0x46, 0x46], 0);
  bytes.set([0x57, 0x45, 0x42, 0x50], 8);
  bytes.set([0x41, 0x4e, 0x49, 0x4d], 12);
  bytes[16] = 4;
  return bytes;
}

describe('compressChatPhoto helpers', () => {
  it('считает JPEG, PNG и WebP фото, а GIF и PDF — нет', () => {
    expect(canSendChatPhoto({ type: 'image/jpeg' })).toBe(true);
    expect(canSendChatPhoto({ type: 'image/png' })).toBe(true);
    expect(canSendChatPhoto({ type: 'image/webp' })).toBe(true);
    expect(canSendChatPhoto({ type: 'image/gif' })).toBe(false);
    expect(canSendChatPhoto({ type: 'application/pdf' })).toBe(false);
    expect(canSendChatPhoto({ type: '', name: 'снимок.JPG' })).toBe(true);
  });

  it('считает HEIC и HEIF фото по MIME и по расширению без типа', () => {
    expect(canSendChatPhoto({ type: 'image/heic' })).toBe(true);
    expect(canSendChatPhoto({ type: 'image/heif' })).toBe(true);
    expect(canSendChatPhoto({ type: 'image/heic-sequence' })).toBe(true);
    expect(canSendChatPhoto({ type: 'image/heif-sequence' })).toBe(true);
    expect(canSendChatPhoto({ type: 'IMAGE/HEIC' })).toBe(true);
    expect(canSendChatPhoto({ type: '', name: 'море.heic' })).toBe(true);
    expect(canSendChatPhoto({ type: '', name: 'море.HEIF' })).toBe(true);
    expect(canSendChatPhoto({ type: 'application/octet-stream', name: 'снимок.heic' })).toBe(true);
    expect(canSendChatPhoto({ type: 'application/octet-stream', name: 'снимок.heif' })).toBe(true);
    expect(canSendChatPhoto({ type: 'application/octet-stream', name: 'архив.bin' })).toBe(false);
    expect(canSendChatPhoto({ type: 'application/pdf', name: 'море.heic' })).toBe(false);
  });

  it('уменьшает длинную сторону до 1600 и не увеличивает маленькое фото', () => {
    expect(fitChatPhotoSize(4000, 3000)).toEqual({ width: 1600, height: 1200 });
    expect(fitChatPhotoSize(800, 600)).toEqual({ width: 800, height: 600 });
  });

  it('читает вертикальную ориентацию EXIF у JPEG с телефона', () => {
    expect(readJpegOrientation(jpegWithOrientation(6))).toBe(6);
    expect(readJpegOrientation(jpegWithOrientation(1))).toBe(1);
    expect(readJpegOrientation(new Uint8Array([0x00, 0x01]))).toBe(1);
  });

  it('узнаёт анимированный WebP по чанку ANIM', () => {
    expect(isAnimatedWebp(webpWithAnim())).toBe(true);
    expect(isAnimatedWebp(new Uint8Array([0x52, 0x49, 0x46, 0x46]))).toBe(false);
  });

  it('для ориентации 6 ставит матрицу по ориентированному холсту и рисует неповернутый кадр', () => {
    const transform = vi.fn();
    const drawImage = vi.fn();
    const ctx = {
      save: vi.fn(),
      restore: vi.fn(),
      transform,
      drawImage,
    } as unknown as CanvasRenderingContext2D;
    drawOrientedImage(ctx, {} as CanvasImageSource, 6, 120, 160);
    expect(transform).toHaveBeenCalledWith(0, 1, -1, 0, 120, 0);
    expect(drawImage).toHaveBeenCalledWith({}, 0, 0, 160, 120);
  });

  it('для ориентации 3 зеркалит кадр по ориентированному холсту', () => {
    const transform = vi.fn();
    const drawImage = vi.fn();
    const ctx = {
      save: vi.fn(),
      restore: vi.fn(),
      transform,
      drawImage,
    } as unknown as CanvasRenderingContext2D;
    drawOrientedImage(ctx, {} as CanvasImageSource, 3, 120, 80);
    expect(transform).toHaveBeenCalledWith(-1, 0, 0, -1, 120, 80);
    expect(drawImage).toHaveBeenCalledWith({}, 0, 0, 120, 80);
  });
});

describe('compressChatPhoto', () => {
  it('не трогает GIF, PDF и анимированный WebP', async () => {
    const gif = new File([new Blob([new Uint8Array([1, 2, 3, 4])])], 'ход.gif', { type: 'image/gif' });
    const pdf = new File([new Blob([new Uint8Array([1, 2, 3, 4])])], 'файл.pdf', { type: 'application/pdf' });
    const animatedBytes = webpWithAnim();
    const animatedCopy = new ArrayBuffer(animatedBytes.byteLength);
    new Uint8Array(animatedCopy).set(animatedBytes);
    const animated = new File([animatedCopy], 'анимация.webp', { type: 'image/webp' });
    await expect(compressChatPhoto(gif)).resolves.toEqual({ file: gif, compressed: false });
    await expect(compressChatPhoto(pdf)).resolves.toEqual({ file: pdf, compressed: false });
    await expect(compressChatPhoto(animated)).resolves.toEqual({ file: animated, compressed: false });
  });

  it('сжимает JPEG, если холст отдаёт меньший файл, и сохраняет имя', async () => {
    const source = new File([new ArrayBuffer(4000)], 'море.jpg', { type: 'image/jpeg' });
    const bitmap = {
      width: 2000,
      height: 1000,
      close: vi.fn(),
    };
    vi.stubGlobal(
      'createImageBitmap',
      vi.fn(async () => bitmap),
    );
    const drawImage = vi.fn();
    const canvas = {
      width: 0,
      height: 0,
      getContext: () => ({ drawImage, save: vi.fn(), restore: vi.fn(), transform: vi.fn() }),
      toBlob: (callback: (blob: Blob | null) => void) => {
        callback(new Blob([new ArrayBuffer(200)], { type: 'image/jpeg' }));
      },
    };
    const createElement = document.createElement.bind(document);
    vi.spyOn(document, 'createElement').mockImplementation((tag: string) => {
      if (tag === 'canvas') return canvas as unknown as HTMLCanvasElement;
      return createElement(tag);
    });

    const result = await compressChatPhoto(source);
    expect(result.compressed).toBe(true);
    expect(result.file.name).toBe('море.jpg');
    expect(result.file.size).toBe(200);
    expect(result.file.size).toBeLessThan(source.size);
    expect(bitmap.close).toHaveBeenCalled();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });
});
