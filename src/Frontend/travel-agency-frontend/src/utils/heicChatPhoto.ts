const HEIC_TYPES = new Set(['image/heic', 'image/heif', 'image/heic-sequence', 'image/heif-sequence']);

function mimeOf(file: { type: string }): string {
  return file.type.toLowerCase().split(';')[0]?.trim() ?? '';
}

/** HEIC/HEIF: MIME из списка либо расширение, если браузер не дал тип или отдал octet-stream. */
export function isHeicChatPhoto(file: { type: string; name?: string }): boolean {
  const type = mimeOf(file);
  if (HEIC_TYPES.has(type)) return true;
  if (type !== '' && type !== 'application/octet-stream') return false;
  const name = (file.name ?? '').toLowerCase();
  return name.endsWith('.heic') || name.endsWith('.heif');
}
