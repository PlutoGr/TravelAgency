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
