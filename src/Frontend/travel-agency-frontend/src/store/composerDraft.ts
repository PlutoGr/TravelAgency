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
const inflight = new Set<Promise<void>>();
const moved = new Map<string, string>();
let epoch = 0;
let sequence = 0;

function resolveKey(key: string): string {
  let current = key;
  const seen = new Set<string>();
  while (moved.has(current) && !seen.has(current)) {
    seen.add(current);
    current = moved.get(current) ?? current;
  }
  return current;
}

function locate(key: string, fileKey: string): { name: string; bucket: Bucket } | null {
  const name = resolveKey(key);
  const direct = buckets.get(name);
  if (direct?.files.some((item) => item.key === fileKey)) return { name, bucket: direct };
  for (const [candidate, bucket] of buckets) {
    if (bucket.files.some((item) => item.key === fileKey)) return { name: candidate, bucket };
  }
  return null;
}

export function draftKey(conversationId: string | null, clientId: string): string {
  if (conversationId && conversationId !== '') return conversationId;
  return `client:${clientId}`;
}

export function readComposerDraft(key: string): ComposerSnapshot {
  return buckets.get(resolveKey(key)) ?? EMPTY;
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
  const name = resolveKey(key);
  const bucket = ensure(name);
  if (bucket.text === text) return;
  bucket.text = text;
  notify(name);
}

export function enqueueComposerFiles(
  key: string,
  incoming: File[],
  target: { clientId: string | null },
): string | null {
  if (incoming.length === 0) return null;
  const name = resolveKey(key);
  const bucket = ensure(name);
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
  notify(name);
  for (const row of added) {
    if (row.phase === 'uploading' && row.file) {
      void runUpload(name, row.key, row.file, target, started);
    }
  }
  return overflow ? 'В одном сообщении не больше 10 файлов. Лишние не добавлены.' : null;
}

export function retryComposerFile(
  key: string,
  fileKey: string,
  target: { clientId: string | null },
): void {
  const name = resolveKey(key);
  const bucket = buckets.get(name);
  const row = bucket?.files.find((item) => item.key === fileKey);
  if (!row?.file || !row.canRetry || row.phase === 'uploading') return;
  updateFile(name, fileKey, { phase: 'uploading', progress: 0, error: null, canRetry: false });
  void runUpload(name, fileKey, row.file, target, epoch);
}

export function removeComposerFile(key: string, fileKey: string): void {
  const name = resolveKey(key);
  const bucket = buckets.get(name);
  if (!bucket) return;
  const row = bucket.files.find((item) => item.key === fileKey);
  if (!row) return;
  bucket.files = bucket.files.filter((item) => item.key !== fileKey);
  notify(name);
  if (row.mediaId) void deleteChatAttachment(row.mediaId);
}

/** Забирает текст и готовые файлы. Неготовые остаются в черновике. */
export function takeOutgoing(key: string): { text: string; attachments: ThreadAttachment[] } | null {
  const name = resolveKey(key);
  const bucket = buckets.get(name);
  if (!bucket) {
    return null;
  }
  if (bucket.files.some((item) => item.phase === 'uploading')) return null;
  const ready = bucket.files.filter((item) => item.phase === 'ready' && item.mediaId);
  const text = bucket.text.trim();
  if (text === '' && ready.length === 0) return null;
  bucket.text = '';
  bucket.files = bucket.files.filter((item) => !(item.phase === 'ready' && item.mediaId));
  notify(name);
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

/** Первое сообщение переносит черновик с ключа клиента на id диалога. */
export function adoptComposerDraft(from: string, to: string): void {
  const sourceKey = resolveKey(from);
  const targetKey = resolveKey(to);
  if (targetKey === '' || sourceKey === targetKey) return;
  const source = buckets.get(sourceKey);
  moved.set(sourceKey, targetKey);
  if (from !== sourceKey) moved.set(from, targetKey);
  if (!source) return;
  const target = ensure(targetKey);
  if (target.text === '') target.text = source.text;
  const present = new Set(target.files.map((item) => item.key));
  target.files = [...target.files, ...source.files.filter((item) => !present.has(item.key))];
  buckets.delete(sourceKey);
  notify(sourceKey);
  notify(targetKey);
}

/**
 * Выход и конец сессии: стереть черновики и удалить ещё не отправленные файлы.
 * Загрузку не обрываем: отмена прячет id, и файл остаётся на сервере.
 * Промис завершается, когда удаления уже ушли — выход должен дождаться его до сброса сессии.
 */
export function discardComposerDrafts(): Promise<void> {
  epoch += 1;
  const ids: string[] = [];
  const keys = [...buckets.keys()];
  for (const bucket of buckets.values()) {
    for (const file of bucket.files) {
      if (file.mediaId) ids.push(file.mediaId);
    }
  }
  buckets.clear();
  moved.clear();
  for (const key of keys) notify(key);
  const pending = [...inflight];
  return Promise.all([
    ...ids.map((id) => deleteChatAttachment(id)),
    ...pending,
  ]).then(() => undefined);
}

export function resetComposerDraftsForTests(): void {
  epoch += 1;
  for (const controller of stops.values()) controller.abort();
  stops.clear();
  buckets.clear();
  moved.clear();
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
  const name = resolveKey(key);
  const keys = new Set<string>([key, name]);
  for (const alias of moved.keys()) {
    if (resolveKey(alias) === name) keys.add(alias);
  }
  const called = new Set<() => void>();
  for (const item of keys) {
    for (const listener of listeners.get(item) ?? []) {
      if (called.has(listener)) continue;
      called.add(listener);
      listener();
    }
  }
}

function nextKey(): string {
  sequence += 1;
  return `file-${sequence}`;
}

function updateFile(key: string, fileKey: string, patch: Partial<ComposerFile>): void {
  const found = locate(key, fileKey);
  if (!found) return;
  let touched = false;
  found.bucket.files = found.bucket.files.map((item) => {
    if (item.key !== fileKey) return item;
    touched = true;
    return { ...item, ...patch };
  });
  if (touched) notify(found.name);
}

function runUpload(
  key: string,
  fileKey: string,
  file: File,
  target: { clientId: string | null },
  started: number,
): void {
  const controller = new AbortController();
  stops.set(fileKey, controller);
  const job = finishUpload(key, fileKey, file, target, started, controller);
  inflight.add(job);
  void job.finally(() => {
    inflight.delete(job);
    if (stops.get(fileKey) === controller) stops.delete(fileKey);
  });
}

async function finishUpload(
  key: string,
  fileKey: string,
  file: File,
  target: { clientId: string | null },
  started: number,
  controller: AbortController,
): Promise<void> {
  try {
    const uploaded = await uploadChatAttachment(file, {
      clientId: target.clientId,
      signal: controller.signal,
      onProgress: (ratio) => {
        if (started !== epoch || controller.signal.aborted) return;
        const progress = Math.max(0, Math.min(100, Math.round(ratio * 100)));
        const row = locate(key, fileKey)?.bucket.files.find((item) => item.key === fileKey);
        if (!row || row.progress === progress) return;
        updateFile(key, fileKey, { progress });
      },
    });
    if (started !== epoch || controller.signal.aborted || !locate(key, fileKey)) {
      await deleteChatAttachment(uploaded.id);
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
    if (started !== epoch || !locate(key, fileKey)) await deleteChatAttachment(uploaded.id);
  } catch (error) {
    if (started !== epoch || controller.signal.aborted) return;
    if (error instanceof ChatUploadError && error.canceled) return;
    const retry = error instanceof ChatUploadError ? error.retry : true;
    const message = error instanceof Error ? error.message : 'Не удалось загрузить файл. Попробуйте ещё раз.';
    if (!locate(key, fileKey)) return;
    updateFile(key, fileKey, { phase: 'error', error: message, canRetry: retry, progress: 0 });
  }
}
