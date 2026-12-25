/** Файлы из буфера обмена: снимок экрана, скопированный файл. Текст без файлов даёт пустой список. */
export function filesFromClipboard(data: DataTransfer | null | undefined): File[] {
  if (!data) return [];
  const listed = data.files ? [...data.files] : [];
  if (listed.length > 0) return listed;
  const items = data.items ? [...data.items] : [];
  const files: File[] = [];
  for (const item of items) {
    if (item.kind !== 'file') continue;
    const file = item.getAsFile();
    if (file) files.push(file);
  }
  return files;
}

function clipboardText(data: DataTransfer, type: string): string {
  try {
    return data.getData(type) ?? '';
  } catch {
    return '';
  }
}

function isImageFile(file: File): boolean {
  return file.type.toLowerCase().startsWith('image/');
}

function htmlHasPlainText(html: string): boolean {
  const text = html
    .replace(/<img\b[^>]*>/gi, ' ')
    .replace(/<[^>]+>/g, ' ')
    .replace(/&nbsp;/gi, ' ')
    .trim();
  return text !== '';
}

function fileBaseName(path: string): string {
  const parts = path.split(/[\\/]/);
  return parts[parts.length - 1] ?? path;
}

function lineLooksLikeFileRef(line: string, files: File[]): boolean {
  if (/^(https?:|file:|blob:)\S+$/i.test(line)) return true;
  const names = new Set(files.map((file) => file.name));
  if (names.has(line) || names.has(fileBaseName(line))) return true;
  return /[\\/]/.test(line);
}

function textIsOnlyFileRefs(text: string, files: File[]): boolean {
  const lines = text
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean);
  if (lines.length === 0) return true;
  return lines.every((line) => lineLooksLikeFileRef(line, files));
}

/**
 * Файлы, которые нужно положить в черновик.
 * Текст из Word или Excel часто сопровождается картинкой выделения: тогда остаётся вставка текста.
 * Снимок без текста, ссылка на картинку и скопированный с диска файл становятся вложением.
 */
export function filesToAttachFromClipboard(data: DataTransfer | null | undefined): File[] {
  const files = filesFromClipboard(data);
  if (!data || files.length === 0) return [];
  if (files.some((file) => !isImageFile(file))) return files;

  const plain = clipboardText(data, 'text/plain').trim();
  const html = clipboardText(data, 'text/html');
  const rtf = clipboardText(data, 'text/rtf').trim();
  if (rtf !== '') return [];
  if (html.trim() !== '' && htmlHasPlainText(html)) return [];
  if (plain !== '' && !textIsOnlyFileRefs(plain, files)) return [];
  return files;
}
