/** Понятная ошибка, если HEIC/HEIF нельзя показать и отправить как фото. */
export const HEIC_PREPARE_ERROR =
  'Не удалось подготовить фото HEIC. Можно отправить его как файл или убрать из списка.';

const CONVERT_QUALITY = 0.92;

export function jpegNameFromHeic(name: string): string {
  const trimmed = name.trim() || 'photo';
  const base = trimmed.replace(/\.(heic|heif)$/i, '');
  return `${base || 'photo'}.jpg`;
}

/**
 * Конвертирует HEIC/HEIF в JPEG.
 * Библиотека грузится только при реальном выборе такого файла.
 */
export async function convertHeicToJpeg(file: File): Promise<File> {
  try {
    const { heicTo } = await import('heic-to');
    const blob = await heicTo({ blob: file, type: 'image/jpeg', quality: CONVERT_QUALITY });
    if (!(blob instanceof Blob) || blob.size <= 0) throw new Error(HEIC_PREPARE_ERROR);
    return new File([blob], jpegNameFromHeic(file.name), {
      type: 'image/jpeg',
      lastModified: file.lastModified,
    });
  } catch (error) {
    if (error instanceof Error && error.message === HEIC_PREPARE_ERROR) throw error;
    throw new Error(HEIC_PREPARE_ERROR, { cause: error });
  }
}
