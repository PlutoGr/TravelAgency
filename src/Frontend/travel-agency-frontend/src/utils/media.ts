export const MEDIA_SIZES = ['w200', 'w800', 'w1600'] as const;
export type MediaSize = (typeof MEDIA_SIZES)[number];
export type MediaVariant = 'card' | 'gallery' | 'thumb';

const WIDTH: Record<MediaSize, number> = {
  w200: 200,
  w800: 800,
  w1600: 1600,
};

const VARIANT_SIZE: Record<MediaVariant, MediaSize> = {
  card: 'w800',
  gallery: 'w1600',
  thumb: 'w200',
};

const VARIANT_MAX: Record<MediaVariant, MediaSize> = {
  card: 'w1600',
  gallery: 'w1600',
  thumb: 'w800',
};

export const MEDIA_SIZES_ATTR: Record<MediaVariant, string> = {
  card: '(min-width: 1024px) 300px, (min-width: 640px) 45vw, 92vw',
  gallery: '(min-width: 1024px) 720px, 92vw',
  thumb: '96px',
};

/** Публичный адрес картинки. Клиент собирает его из id файла, сервер адрес не отдаёт. */
export function mediaImageUrl(mediaFileId: string, size: MediaSize): string {
  return `/api/v1/media/files/${mediaFileId}/${size}`;
}

/** Оригинал вложения. Отдаётся как файл, адрес только по id. */
export function mediaOriginalUrl(mediaId: string): string {
  return `/api/v1/media/${mediaId}`;
}

/** Миниатюра ленты для проверенной картинки. Иначе сервер отвечает 404. */
export function mediaFeedPreviewUrl(mediaId: string): string {
  return `/api/v1/media/${mediaId}/preview`;
}

/** Миниатюра около 800 px. У старых картинок сервер отдаёт миниатюру 200 px. */
export function mediaFeedPreviewLargeUrl(mediaId: string): string {
  return `/api/v1/media/${mediaId}/preview?size=feed-lg`;
}

/** Набор миниатюр ленты: браузер выбирает по размеру показа и плотности экрана. */
export function mediaFeedPreviewSrcSet(mediaId: string): string {
  return `${mediaFeedPreviewUrl(mediaId)} 200w, ${mediaFeedPreviewLargeUrl(mediaId)} 800w`;
}

/** 25 МиБ включительно — предел вложения чата. */
export const CHAT_ATTACHMENT_MAX_BYTES = 25 * 1024 * 1024;

/** Сколько файлов уходит одним сообщением. Выбранные сверх этого делятся на следующие сообщения. В API верхняя граница 100. */
export const CHAT_ATTACHMENTS_PER_MESSAGE = 10;

const RASTER_TYPES = new Set(['image/jpeg', 'image/png', 'image/webp', 'image/gif']);

export function localAttachmentProblem(file: { size: number }): string | null {
  if (file.size <= 0) return 'Пустой файл.';
  if (file.size > CHAT_ATTACHMENT_MAX_BYTES) return 'Файл больше 25 МБ.';
  return null;
}

export function guessAttachmentKind(contentType: string): 'image' | 'file' {
  const type = contentType.toLowerCase().split(';')[0]?.trim() ?? '';
  return RASTER_TYPES.has(type) ? 'image' : 'file';
}

/** Картинкой в ленте бывает только проверенный растр. SVG и HTML — всегда строка файла. */
export function showsRasterPreview(file: {
  kind: string;
  contentType: string;
  scanStatus: string;
}): boolean {
  if (file.kind !== 'image' || file.scanStatus !== 'clean') return false;
  const type = file.contentType.toLowerCase().split(';')[0]?.trim() ?? '';
  if (type.includes('svg') || type.includes('html') || type.includes('xml')) return false;
  if (type === '') return true;
  return RASTER_TYPES.has(type);
}

export function formatByteSize(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return '0 Б';
  if (bytes < 1024) return `${Math.round(bytes)} Б`;
  const mega = bytes >= 1024 * 1024;
  const value = bytes / (mega ? 1024 * 1024 : 1024);
  const rounded = value >= 10 ? Math.round(value) : Math.round(value * 10) / 10;
  const text = Number.isInteger(rounded) ? String(rounded) : rounded.toFixed(1).replace('.', ',');
  return `${text} ${mega ? 'МБ' : 'КБ'}`;
}

/** Превью черновика. Публичный /media/files/{id} до публикации отвечает 404. */
export function manageMediaFileUrl(mediaFileId: string, size: MediaSize): string {
  return `/api/v1/media/manage/files/${mediaFileId}/${size}`;
}

export function mediaSrcSet(mediaFileId: string, max: MediaSize = 'w1600'): string {
  const limit = WIDTH[max];
  return MEDIA_SIZES.filter((size) => WIDTH[size] <= limit)
    .map((size) => `${mediaImageUrl(mediaFileId, size)} ${WIDTH[size]}w`)
    .join(', ');
}

export type ResolvedMedia = {
  src: string;
  srcSet?: string;
  sizes?: string;
  width: number;
  height: number;
};

export function resolveTourMedia(
  mediaFileId: string | null | undefined,
  variant: MediaVariant,
): ResolvedMedia | null {
  if (!mediaFileId) return null;
  const size = VARIANT_SIZE[variant];
  const width = WIDTH[size];
  return {
    src: mediaImageUrl(mediaFileId, size),
    srcSet: mediaSrcSet(mediaFileId, VARIANT_MAX[variant]),
    sizes: MEDIA_SIZES_ATTR[variant],
    width,
    height: Math.round(width * (variant === 'gallery' ? 9 / 16 : 3 / 4)),
  };
}

export function coverMediaFileId(tour: {
  coverMediaFileId?: string | null;
  images?: { mediaFileId: string; isCover: boolean }[] | null;
}): string | null {
  return tour.coverMediaFileId
    || tour.images?.find((image) => image.isCover)?.mediaFileId
    || tour.images?.[0]?.mediaFileId
    || null;
}
