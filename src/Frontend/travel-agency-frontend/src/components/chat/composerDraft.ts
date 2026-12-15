import { ChatUploadError, deleteChatAttachment, uploadChatAttachment } from '@/api/chatAttachment';
import { type ThreadAttachment } from '@/api/chatModel';
import {
  CHAT_ATTACHMENTS_PER_MESSAGE,
  guessAttachmentKind,
  localAttachmentProblem,
} from '@/utils/media';

export type ComposerFile = {
  key: string;
  name: string;
  sizeBytes: number;
  contentType: string;
  phase: 'uploading' | 'ready' | 'error';
  progress: number;
  error: string | null;
  canRetry: boolean;
  mediaId: string | null;
  file: File | null;
};

export type ComposerSnapshot = {
  text: string;
  files: ComposerFile[];
};

type Bucket = {
  text: string;
  files: ComposerFile[];
};

const EMPTY_FILES: ComposerFile[] = [];
const EMPTY: ComposerSnapshot = { text: '', files: EMPTY_FILES };

const buckets = new Map<string, Bucket>();
const listeners = new Map<string, Set<() => void>>();
const stops = new Map<string, AbortController>();
let epoch = 0;
let sequence = 0;

export function draftKey(conversationId: string | null, clientId: string): string {
  if (conversationId && conversationId !== '') return conversationId;
  return `client:${clientId}`;
}

export function readComposerDraft(key: string): ComposerSnapshot {
  return buckets.get(key) ?? EMPTY;
}

export function subscribeComposerDraft(key: string, listener: () => void): () => void {
  const set = listeners.get(key) ?? new Set<() => void>();
  set.add(listener);
  listeners.set(key, set);
  return () => {
    set.delete(listener);
    if (set.size === 0) listeners.delete(key);
  };
}

export function writeComposerText(key: string, text: string): void {
  const bucket = ensure(key);
  if (bucket.text === text) return;
  bucket.text = text;
  notify(key);
}

export function enqueueComposerFiles(
  key: string,
  incoming: File[],
  target: { clientId: string | null },
): string | null {
  if (incoming.length === 0) return null;
  const bucket = ensure(key);
  const room = CHAT_ATTACHMENTS_PER_MESSAGE - bucket.files.length;
  if (room <= 0) return 'В одном сообщении не больше 10 файлов.';
  const accepted = incoming.slice(0, room);
  const overflow = incoming.length > room;
  const started = epoch;
  const added: ComposerFile[] = [];
  for (const file of accepted) {
    const local = localAttachmentProblem(file);
    const missingClient = target.clientId === '' ? 'Не удалось определить клиента диалога.' : null;
    const problem = local ?? missingClient;
    const row: ComposerFile = {
      key: nextKey(),
      name: file.name || 'Файл',
      sizeBytes: file.size,
      contentType: file.type,
      phase: problem ? 'error' : 'uploading',
      progress: 0,
      error: problem,
      canRetry: false,
      mediaId: null,
      file: problem ? null : file,
    };
    added.push(row);
  }
  bucket.files = [...bucket.files, ...added];
  notify(key);
  for (const row of added) {
    if (row.phase === 'uploading' && row.file) {
      void runUpload(key, row.key, row.file, target, started);
    }
  }
  return overflow ? 'В одном сообщении не больше 10 файлов. Лишние не добавлены.' : null;
}

export function retryComposerFile(
  key: string,
  fileKey: string,
  target: { clientId: string | null },
): void {
  const bucket = buckets.get(key);
  const row = bucket?.files.find((item) => item.key === fileKey);
  if (!row?.file || !row.canRetry || row.phase === 'uploading') return;
  updateFile(key, fileKey, { phase: 'uploading', progress: 0, error: null, canRetry: false });
  void runUpload(key, fileKey, row.file, target, epoch);
}

export function removeComposerFile(key: string, fileKey: string): void {
  const bucket = buckets.get(key);
  if (!bucket) return;
  const row = bucket.files.find((item) => item.key === fileKey);
  if (!row) return;
  stops.get(fileKey)?.abort();
  stops.delete(fileKey);
  bucket.files = bucket.files.filter((item) => item.key !== fileKey);
  notify(key);
  if (row.mediaId) void deleteChatAttachment(row.mediaId);
}

/** Забирает текст и готовые файлы. Неготовые остаются в черновике. */
export function takeOutgoing(key: string): { text: string; attachments: ThreadAttachment[] } | null {
  const bucket = buckets.get(key);
  if (!bucket) {
    return null;
  }
  if (bucket.files.some((item) => item.phase === 'uploading')) return null;
  const ready = bucket.files.filter((item) => item.phase === 'ready' && item.mediaId);
  const text = bucket.text.trim();
  if (text === '' && ready.length === 0) return null;
  bucket.text = '';
  bucket.files = bucket.files.filter((item) => !(item.phase === 'ready' && item.mediaId));
  notify(key);
  return {
    text,
    attachments: ready.map((item) => ({
      mediaId: item.mediaId ?? '',
      fileName: item.name,
      sizeBytes: item.sizeBytes,
      contentType: item.contentType,
      kind: guessAttachmentKind(item.contentType),
      scanStatus: 'pending' as const,
    })),
  };
}

export function resetComposerDraftsForTests(): void {
  epoch += 1;
  for (const controller of stops.values()) controller.abort();
  stops.clear();
  buckets.clear();
  listeners.clear();
}

function ensure(key: string): Bucket {
  const existing = buckets.get(key);
  if (existing) return existing;
  const created: Bucket = { text: '', files: [] };
  buckets.set(key, created);
  return created;
}

function notify(key: string): void {
  for (const listener of listeners.get(key) ?? []) listener();
}

function nextKey(): string {
  sequence += 1;
  return `file-${sequence}`;
}

function updateFile(key: string, fileKey: string, patch: Partial<ComposerFile>): void {
  const bucket = buckets.get(key);
  if (!bucket) return;
  let touched = false;
  bucket.files = bucket.files.map((item) => {
    if (item.key !== fileKey) return item;
    touched = true;
    return { ...item, ...patch };
  });
  if (touched) notify(key);
}

async function runUpload(
  key: string,
  fileKey: string,
  file: File,
  target: { clientId: string | null },
  started: number,
): Promise<void> {
  const controller = new AbortController();
  stops.set(fileKey, controller);
  try {
    const uploaded = await uploadChatAttachment(file, {
      clientId: target.clientId,
      signal: controller.signal,
      onProgress: (ratio) => {
        if (started !== epoch || controller.signal.aborted) return;
        const progress = Math.max(0, Math.min(100, Math.round(ratio * 100)));
        const bucket = buckets.get(key);
        const row = bucket?.files.find((item) => item.key === fileKey);
        if (!row || row.progress === progress) return;
        updateFile(key, fileKey, { progress });
      },
    });
    const still = buckets.get(key)?.files.some((item) => item.key === fileKey) === true;
    if (started !== epoch || controller.signal.aborted || !still) {
      void deleteChatAttachment(uploaded.id);
      return;
    }
    updateFile(key, fileKey, {
      phase: 'ready',
      progress: 100,
      error: null,
      canRetry: false,
      mediaId: uploaded.id,
      name: uploaded.fileName || file.name,
      contentType: uploaded.contentType || file.type,
      sizeBytes: uploaded.sizeBytes > 0 ? uploaded.sizeBytes : file.size,
    });
  } catch (error) {
    if (started !== epoch || controller.signal.aborted) return;
    if (error instanceof ChatUploadError && error.canceled) return;
    const retry = error instanceof ChatUploadError ? error.retry : true;
    const message = error instanceof Error ? error.message : 'Не удалось загрузить файл. Попробуйте ещё раз.';
    if (!buckets.get(key)?.files.some((item) => item.key === fileKey)) return;
    updateFile(key, fileKey, { phase: 'error', error: message, canRetry: retry, progress: 0 });
  } finally {
    if (stops.get(fileKey) === controller) stops.delete(fileKey);
  }
}
