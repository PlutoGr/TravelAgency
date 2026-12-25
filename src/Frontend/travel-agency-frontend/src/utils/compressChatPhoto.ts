/** Длинная сторона сжатого фото в чате. */
export const CHAT_PHOTO_MAX_SIDE = 1600;

/** Качество JPEG и WebP после сжатия. */
export const CHAT_PHOTO_QUALITY = 0.82;

const COMPRESSIBLE = new Set(['image/jpeg', 'image/png', 'image/webp']);

export type ChatPhotoPrepare = {
  file: File;
  compressed: boolean;
};

function mimeOf(file: File): string {
  return file.type.toLowerCase().split(';')[0]?.trim() ?? '';
}

/** JPEG, PNG и WebP можно отправить «как фото». GIF и прочие типы — нет. */
export function canSendChatPhoto(file: { type: string; name?: string }): boolean {
  const type = file.type.toLowerCase().split(';')[0]?.trim() ?? '';
  if (COMPRESSIBLE.has(type)) return true;
  if (type !== '') return false;
  const name = (file.name ?? '').toLowerCase();
  return name.endsWith('.jpg') || name.endsWith('.jpeg') || name.endsWith('.png') || name.endsWith('.webp');
}

export function fitChatPhotoSize(
  width: number,
  height: number,
  maxSide = CHAT_PHOTO_MAX_SIDE,
): { width: number; height: number } {
  const side = Math.max(width, height);
  if (side <= maxSide || side <= 0) return { width, height };
  const scale = maxSide / side;
  return {
    width: Math.max(1, Math.round(width * scale)),
    height: Math.max(1, Math.round(height * scale)),
  };
}

/** Ориентация EXIF JPEG: 1, если метки нет или файл не JPEG. */
export function readJpegOrientation(bytes: Uint8Array): number {
  if (bytes.length < 4 || bytes[0] !== 0xff || bytes[1] !== 0xd8) return 1;
  let offset = 2;
  while (offset + 4 <= bytes.length) {
    if (bytes[offset] !== 0xff) break;
    const marker = bytes[offset + 1] ?? 0;
    if (marker === 0xda || marker === 0xd9) break;
    const size = ((bytes[offset + 2] ?? 0) << 8) | (bytes[offset + 3] ?? 0);
    if (size < 2 || offset + 2 + size > bytes.length) break;
    if (marker === 0xe1) {
      const start = offset + 4;
      const end = offset + 2 + size;
      const found = orientationFromExif(bytes.subarray(start, end));
      if (found !== null) return found;
    }
    offset += 2 + size;
  }
  return 1;
}

function orientationFromExif(app1: Uint8Array): number | null {
  if (app1.length < 14) return null;
  if (app1[0] !== 0x45 || app1[1] !== 0x78 || app1[2] !== 0x69 || app1[3] !== 0x66) return null;
  const tiff = 6;
  const le = app1[tiff] === 0x49 && app1[tiff + 1] === 0x49;
  const be = app1[tiff] === 0x4d && app1[tiff + 1] === 0x4d;
  if (!le && !be) return null;
  const view = new DataView(app1.buffer, app1.byteOffset, app1.byteLength);
  const ifd = view.getUint32(tiff + 4, le);
  const entriesAt = tiff + ifd;
  if (entriesAt + 2 > app1.length) return null;
  const count = view.getUint16(entriesAt, le);
  for (let i = 0; i < count; i += 1) {
    const entry = entriesAt + 2 + i * 12;
    if (entry + 12 > app1.length) break;
    if (view.getUint16(entry, le) !== 0x0112) continue;
    const value = view.getUint16(entry + 8, le);
    return value >= 1 && value <= 8 ? value : 1;
  }
  return null;
}

/** Размер кадра JPEG из SOF. Пусто, если маркера нет. */
export function readJpegSize(bytes: Uint8Array): { width: number; height: number } | null {
  if (bytes.length < 4 || bytes[0] !== 0xff || bytes[1] !== 0xd8) return null;
  let offset = 2;
  while (offset + 4 <= bytes.length) {
    if (bytes[offset] !== 0xff) break;
    const marker = bytes[offset + 1] ?? 0;
    if (marker === 0xda || marker === 0xd9) break;
    const size = ((bytes[offset + 2] ?? 0) << 8) | (bytes[offset + 3] ?? 0);
    if (size < 2 || offset + 2 + size > bytes.length) break;
    if (marker >= 0xc0 && marker <= 0xc3 && size >= 7) {
      const height = ((bytes[offset + 5] ?? 0) << 8) | (bytes[offset + 6] ?? 0);
      const width = ((bytes[offset + 7] ?? 0) << 8) | (bytes[offset + 8] ?? 0);
      if (width > 0 && height > 0) return { width, height };
    }
    offset += 2 + size;
  }
  return null;
}

/** Браузер уже применил EXIF: стороны совпали с повёрнутым кадром, а не с SOF. */
export function browserAlreadyOriented(
  decodedWidth: number,
  decodedHeight: number,
  stored: { width: number; height: number } | null,
  orientation: number,
): boolean {
  if (!stored || orientation < 5 || orientation > 8) return false;
  if (stored.width === stored.height) return false;
  return decodedWidth === stored.height && decodedHeight === stored.width;
}

/** Рисует кадр на холст уже с учётом ориентации EXIF. Размер холста — ориентированный. */
export function drawOrientedImage(
  ctx: CanvasRenderingContext2D,
  image: CanvasImageSource,
  orientation: number,
  targetWidth: number,
  targetHeight: number,
): void {
  ctx.save();
  switch (orientation) {
    case 2:
      ctx.transform(-1, 0, 0, 1, targetWidth, 0);
      break;
    case 3:
      ctx.transform(-1, 0, 0, -1, targetWidth, targetHeight);
      break;
    case 4:
      ctx.transform(1, 0, 0, -1, 0, targetHeight);
      break;
    case 5:
      ctx.transform(0, 1, 1, 0, 0, 0);
      break;
    case 6:
      ctx.transform(0, 1, -1, 0, targetWidth, 0);
      break;
    case 7:
      ctx.transform(0, -1, -1, 0, targetWidth, targetHeight);
      break;
    case 8:
      ctx.transform(0, -1, 1, 0, 0, targetHeight);
      break;
    default:
      break;
  }
  const swap = orientation >= 5 && orientation <= 8;
  ctx.drawImage(image, 0, 0, swap ? targetHeight : targetWidth, swap ? targetWidth : targetHeight);
  ctx.restore();
}

/** Анимированный WebP: чанк ANIM или флаг анимации в VP8X. */
export function isAnimatedWebp(bytes: Uint8Array): boolean {
  if (bytes.length < 16) return false;
  if (ascii(bytes, 0, 4) !== 'RIFF' || ascii(bytes, 8, 4) !== 'WEBP') return false;
  let offset = 12;
  while (offset + 8 <= bytes.length) {
    const fourcc = ascii(bytes, offset, 4);
    const size =
      (bytes[offset + 4] ?? 0) |
      ((bytes[offset + 5] ?? 0) << 8) |
      ((bytes[offset + 6] ?? 0) << 16) |
      ((bytes[offset + 7] ?? 0) << 24);
    if (fourcc === 'ANIM') return true;
    if (fourcc === 'VP8X' && offset + 8 < bytes.length && ((bytes[offset + 8] ?? 0) & 0x02) !== 0) return true;
    const padded = size + (size & 1);
    if (padded < 0) break;
    offset += 8 + padded;
  }
  return false;
}

function ascii(bytes: Uint8Array, start: number, length: number): string {
  let text = '';
  for (let i = 0; i < length; i += 1) text += String.fromCharCode(bytes[start + i] ?? 0);
  return text;
}

function outputType(file: File): string {
  const type = mimeOf(file);
  if (type === 'image/png' || type === 'image/webp' || type === 'image/jpeg') return type;
  const name = file.name.toLowerCase();
  if (name.endsWith('.png')) return 'image/png';
  if (name.endsWith('.webp')) return 'image/webp';
  return 'image/jpeg';
}

/**
 * Сжимает JPEG, PNG и WebP для отправки «как фото».
 * GIF, анимированный WebP и прочие файлы возвращаются без изменений.
 * Если холст недоступен, уходит исходный файл.
 */
export async function compressChatPhoto(file: File): Promise<ChatPhotoPrepare> {
  if (!canSendChatPhoto(file)) return { file, compressed: false };
  const bytes = new Uint8Array(await file.arrayBuffer());
  if (mimeOf(file) === 'image/webp' || file.name.toLowerCase().endsWith('.webp')) {
    if (isAnimatedWebp(bytes)) return { file, compressed: false };
  }

  try {
    const oriented = await decodeOriented(file, bytes);
    const fitted = fitChatPhotoSize(oriented.width, oriented.height);
    const blob = await encodeCanvas(oriented, fitted, outputType(file));
    oriented.close();
    if (!blob || blob.size <= 0) return { file, compressed: false };
    const orientation = readJpegOrientation(bytes);
    const resized = fitted.width !== oriented.width || fitted.height !== oriented.height;
    if (blob.size >= file.size && !resized && orientation === 1) return { file, compressed: false };
    const next = new File([blob], file.name, { type: blob.type || outputType(file), lastModified: file.lastModified });
    return { file: next, compressed: next.size < file.size || resized || orientation !== 1 };
  } catch {
    return { file, compressed: false };
  }
}

type OrientedBitmap = {
  width: number;
  height: number;
  draw: (ctx: CanvasRenderingContext2D, width: number, height: number) => void;
  close: () => void;
};

function orientedBitmap(
  source: CanvasImageSource,
  width: number,
  height: number,
  orientation: number,
  close: () => void,
): OrientedBitmap {
  return {
    width,
    height,
    draw: (ctx, targetWidth, targetHeight) =>
      drawOrientedImage(ctx, source, orientation, targetWidth, targetHeight),
    close,
  };
}

async function decodeOriented(file: File, bytes: Uint8Array): Promise<OrientedBitmap> {
  const orientation = readJpegOrientation(bytes);
  const stored = readJpegSize(bytes);

  if (typeof createImageBitmap === 'function') {
    try {
      const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
      return orientedBitmap(bitmap, bitmap.width, bitmap.height, 1, () => bitmap.close());
    } catch {
      // Дальше сырой кадр или Image.
    }
    try {
      const bitmap = await createImageBitmap(file);
      const already = browserAlreadyOriented(bitmap.width, bitmap.height, stored, orientation);
      const swap = !already && orientation >= 5 && orientation <= 8;
      return orientedBitmap(
        bitmap,
        swap ? bitmap.height : bitmap.width,
        swap ? bitmap.width : bitmap.height,
        already ? 1 : orientation,
        () => bitmap.close(),
      );
    } catch {
      // Дальше Image.
    }
  }

  const url = URL.createObjectURL(file);
  try {
    const image = await loadImage(url);
    const already = browserAlreadyOriented(image.naturalWidth, image.naturalHeight, stored, orientation);
    const swap = !already && orientation >= 5 && orientation <= 8;
    return orientedBitmap(
      image,
      swap ? image.naturalHeight : image.naturalWidth,
      swap ? image.naturalWidth : image.naturalHeight,
      already ? 1 : orientation,
      () => undefined,
    );
  } finally {
    URL.revokeObjectURL(url);
  }
}

function loadImage(url: string): Promise<HTMLImageElement> {
  return new Promise((resolve, reject) => {
    const image = new Image();
    image.onload = () => resolve(image);
    image.onerror = () => reject(new Error('image'));
    image.src = url;
  });
}

async function encodeCanvas(
  source: OrientedBitmap,
  size: { width: number; height: number },
  type: string,
): Promise<Blob | null> {
  if (typeof document === 'undefined') return null;
  const canvas = document.createElement('canvas');
  canvas.width = size.width;
  canvas.height = size.height;
  const ctx = canvas.getContext('2d');
  if (!ctx) return null;
  source.draw(ctx, size.width, size.height);
  const quality = type === 'image/png' ? undefined : CHAT_PHOTO_QUALITY;
  return await new Promise((resolve) => {
    canvas.toBlob((blob) => resolve(blob), type, quality);
  });
}
