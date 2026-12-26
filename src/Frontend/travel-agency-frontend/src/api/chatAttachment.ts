import axios from 'axios';
import { apiClient } from './client';
import { mapScanStatus, type ScanStatus } from './chatModel';

export type UploadedChatFile = {
  id: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
};

export type ScanUpdate = {
  id: string;
  scanStatus: ScanStatus;
};

const STATUS_BATCH = 100;

export class ChatUploadError extends Error {
  readonly retry: boolean;
  readonly canceled: boolean;

  constructor(message: string, retry: boolean, canceled = false) {
    super(message);
    this.name = 'ChatUploadError';
    this.retry = retry;
    this.canceled = canceled;
  }
}

function failureOf(error: unknown): ChatUploadError {
  if (axios.isAxiosError(error)) {
    if (error.code === 'ERR_CANCELED') return new ChatUploadError('Отменено', false, true);
    const status = error.response?.status;
    if (status === 400 || status === 413) {
      return new ChatUploadError('Файл не принят. Проверьте размер: не больше 25 МБ.', false);
    }
    if (status === 403) return new ChatUploadError('Этот файл нельзя прикрепить в этот диалог.', false);
    if (status === 429) return new ChatUploadError('Слишком много файлов за час. Попробуйте позже.', true);
    if (status === 503) return new ChatUploadError('Сервис файлов недоступен. Попробуйте ещё раз.', true);
  }
  return new ChatUploadError('Не удалось загрузить файл. Попробуйте ещё раз.', true);
}

export async function uploadChatAttachment(
  file: File,
  options: {
    clientId?: string | null;
    asFile?: boolean;
    signal?: AbortSignal;
    onProgress?: (ratio: number) => void;
  } = {},
): Promise<UploadedChatFile> {
  const body = new FormData();
  body.append('file', file);
  const params: Record<string, string> = { purpose: 'chat-attachment' };
  if (options.clientId) params.clientId = options.clientId;
  if (options.asFile) params.asFile = 'true';
  try {
    const { data } = await apiClient.postForm<unknown>('/media/upload', body, {
      params,
      signal: options.signal,
      onUploadProgress: (event) => {
        const total = event.total ?? 0;
        if (total > 0) options.onProgress?.(event.loaded / total);
      },
    });
    const record = data !== null && typeof data === 'object' ? (data as Record<string, unknown>) : {};
    const id = typeof record.id === 'string' ? record.id : '';
    if (id === '') throw new ChatUploadError('Не удалось загрузить файл. Попробуйте ещё раз.', true);
    const size = record.sizeBytes;
    return {
      id,
      fileName: typeof record.fileName === 'string' && record.fileName !== '' ? record.fileName : file.name,
      contentType: typeof record.contentType === 'string' ? record.contentType : file.type,
      sizeBytes: typeof size === 'number' && Number.isFinite(size) ? size : file.size,
    };
  } catch (error) {
    if (error instanceof ChatUploadError) throw error;
    throw failureOf(error);
  }
}

export async function deleteChatAttachment(id: string): Promise<void> {
  if (id === '') return;
  try {
    await apiClient.delete(`/media/${id}`);
  } catch {
    // Ошибку удаления до отправки не показываем.
  }
}

/** Статусы пачками не больше 100 id. Пропущенный id считается недоступным. Пустой статус Media остаётся неизвестным. */
export async function getMediaFileStatuses(ids: string[]): Promise<ScanUpdate[]> {
  const unique: string[] = [];
  const seen = new Set<string>();
  for (const id of ids) {
    const trimmed = id.trim();
    if (trimmed === '' || seen.has(trimmed)) continue;
    seen.add(trimmed);
    unique.push(trimmed);
  }
  const result: ScanUpdate[] = [];
  for (let offset = 0; offset < unique.length; offset += STATUS_BATCH) {
    const chunk = unique.slice(offset, offset + STATUS_BATCH);
    const { data } = await apiClient.get<unknown>('/media/files/status', {
      params: { ids: chunk.join(',') },
    });
    const record = data !== null && typeof data === 'object' ? (data as { files?: unknown }) : {};
    const files = Array.isArray(record.files) ? record.files : [];
    const seen = new Set<string>();
    for (const item of files) {
      if (item === null || typeof item !== 'object') continue;
      const row = item as { id?: unknown; scanStatus?: unknown };
      if (typeof row.id !== 'string' || row.id === '') continue;
      seen.add(row.id);
      result.push({ id: row.id, scanStatus: mapScanStatus(row.scanStatus) });
    }
    for (const id of chunk) {
      if (!seen.has(id)) result.push({ id, scanStatus: 'unavailable' });
    }
  }
  return result;
}
