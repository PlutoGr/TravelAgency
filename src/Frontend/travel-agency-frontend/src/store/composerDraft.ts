import { ChatUploadError, deleteChatAttachment, uploadChatAttachment } from '@/api/chatAttachment';
import { type ThreadAttachment } from '@/api/chatModel';
import { canSendChatPhoto, canSwitchChatPhotoMode, compressChatPhoto } from '@/utils/compressChatPhoto';
import { convertHeicToJpeg, HEIC_PREPARE_ERROR } from '@/utils/convertHeicToJpeg';
import { isHeicChatPhoto } from '@/utils/heicChatPhoto';
import { guessAttachmentKind, localAttachmentProblem } from '@/utils/media';

export type ChatSendAs = 'photo' | 'file';

export type ComposerFile = {
  key: string;
  name: string;
  sizeBytes: number;
  contentType: string;
  phase: 'preparing' | 'queued' | 'uploading' | 'ready' | 'error';
  progress: number;
  error: string | null;
  canRetry: boolean;
  mediaId: string | null;
  file: File | null;
  previewFile: File | null;
  sendAs: ChatSendAs;
  switchable: boolean;
};

export type ComposerRetry = {
  clientMessageId: string;
  text: string;
  attachmentIds: string[];
};

export type ComposerSnapshot = {
  text: string;
  files: ComposerFile[];
  notice: string | null;
  retry: ComposerRetry | null;
  sendAs: ChatSendAs;
  grouped: boolean;
};

type Bucket = {
  text: string;
  files: ComposerFile[];
  notice: string | null;
  retry: ComposerRetry | null;
  sendAs: ChatSendAs;
  grouped: boolean;
};

const EMPTY_FILES: ComposerFile[] = [];
const EMPTY: ComposerSnapshot = {
  text: '',
  files: EMPTY_FILES,
  notice: null,
  retry: null,
  sendAs: 'photo',
  grouped: true,
};
/** Одновременно грузятся не больше трёх файлов; остальные ждут в очереди. */
export const CHAT_ATTACHMENT_UPLOAD_CONCURRENCY = 3;

type UploadJob = {
  key: string;
  fileKey: string;
  file: File;
  target: { clientId: string | null };
  started: number;
};

const buckets = new Map<string, Bucket>();
const listeners = new Map<string, Set<() => void>>();
const stops = new Map<string, AbortController>();
const moved = new Map<string, string>();
const waiting: UploadJob[] = [];
/** Исходный файл по mediaId: после сбоя пачки черновик снова может сменить режим отправки. */
const heldFiles = new Map<
  string,
  { file: File; previewFile: File | null; switchable: boolean; sendAs: ChatSendAs }
>();
const convertingHeic = new Set<string>();
let epoch = 0;
let sequence = 0;

function holdFile(item: {
  mediaId: string | null;
  file: File | null;
  previewFile?: File | null;
  switchable: boolean;
  sendAs: ChatSendAs;
}): void {
  if (item.mediaId && item.file) {
    heldFiles.set(item.mediaId, {
      file: item.file,
      previewFile: item.previewFile ?? null,
      switchable: item.switchable,
      sendAs: item.sendAs,
    });
  }
}

export function releaseHeldAttachments(mediaIds: string[]): void {
  for (const id of mediaIds) releaseFile(id);
}

export function resetComposerSendOptions(key: string): void {
  const name = resolveKey(key);
  const bucket = buckets.get(name);
  if (!bucket || bucket.files.length > 0) return;
  if (bucket.sendAs === 'photo' && bucket.grouped) return;
  bucket.sendAs = 'photo';
  bucket.grouped = true;
  notify(name);
}

function releaseFile(mediaId: string | null): void {
  if (mediaId) heldFiles.delete(mediaId);
}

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

export function writeComposerNotice(key: string, notice: string | null): void {
  const name = resolveKey(key);
  const bucket = ensure(name);
  if (bucket.notice === notice) return;
  bucket.notice = notice;
  notify(name);
}

export function writeComposerRetry(key: string, retry: ComposerRetry | null): void {
  const name = resolveKey(key);
  const bucket = ensure(name);
  bucket.retry = retry;
  notify(name);
}

export function sameComposerRetry(
  retry: ComposerRetry | null,
  text: string,
  attachments: { mediaId: string }[],
): boolean {
  if (!retry) return false;
  if (retry.text !== text) return false;
  if (retry.attachmentIds.length !== attachments.length) return false;
  return retry.attachmentIds.every((id, index) => id === attachments[index]?.mediaId);
}

export function enqueueComposerFiles(
  key: string,
  incoming: File[],
  target: { clientId: string | null },
): string | null {
  if (incoming.length === 0) return null;
  const name = resolveKey(key);
  const bucket = ensure(name);
  const started = epoch;
  const added: ComposerFile[] = [];
  for (const file of incoming) {
    const local = localAttachmentProblem(file);
    const missingClient = target.clientId === '' ? 'Не удалось определить клиента диалога.' : null;
    const problem = local ?? missingClient;
    const photo = canSendChatPhoto(file);
    const sendAs = photo ? bucket.sendAs : 'file';
    const heic = !problem && isHeicChatPhoto(file);
    const row: ComposerFile = {
      key: nextKey(),
      name: file.name || 'Файл',
      sizeBytes: file.size,
      contentType: file.type,
      phase: problem ? 'error' : heic && sendAs === 'photo' ? 'preparing' : 'queued',
      progress: 0,
      error: problem,
      canRetry: false,
      mediaId: null,
      file: problem ? null : file,
      previewFile: null,
      sendAs,
      switchable: photo,
    };
    added.push(row);
  }
  bucket.files = [...bucket.files, ...added];
  syncGrouped(bucket);
  for (const row of added) {
    if (!row.file) continue;
    if (isHeicChatPhoto(row.file)) {
      void prepareHeicPreview(name, row.key, row.file, target, started);
    }
    if (row.phase === 'queued') {
      waiting.push({ key: name, fileKey: row.key, file: row.file, target, started });
      if (row.switchable) void markSwitchable(name, row.key, row.file, target, started);
    }
  }
  pumpUploads();
  notify(name);
  return null;
}

export function setComposerBatchSendMode(
  key: string,
  sendAs: ChatSendAs,
  target: { clientId: string | null },
): void {
  const name = resolveKey(key);
  const bucket = ensure(name);
  if (bucket.sendAs !== sendAs) {
    bucket.sendAs = sendAs;
    notify(name);
  }
  for (const row of bucket.files) {
    if (!row.switchable || !row.file) continue;
    setComposerSendMode(name, row.key, sendAs, target);
  }
}

export function setComposerGrouped(key: string, grouped: boolean): void {
  const name = resolveKey(key);
  const bucket = ensure(name);
  const next = grouped || composerPhotoCount(bucket.files) < 2;
  if (bucket.grouped === next) return;
  bucket.grouped = next;
  notify(name);
}

export function composerPhotoCount(files: { contentType: string; name: string; file: File | null }[]): number {
  return files.filter((item) => isComposerPhoto(item)).length;
}

export function composerHasSwitchablePhoto(files: { switchable: boolean }[]): boolean {
  return files.some((item) => item.switchable);
}

export function setComposerSendMode(
  key: string,
  fileKey: string,
  sendAs: ChatSendAs,
  target: { clientId: string | null },
): void {
  const name = resolveKey(key);
  const bucket = buckets.get(name);
  const row = bucket?.files.find((item) => item.key === fileKey);
  if (!row?.file || !row.switchable || !canSendChatPhoto(row.file) || row.sendAs === sendAs) return;
  dropWaiting(fileKey);
  stops.get(fileKey)?.abort();
  stops.delete(fileKey);
  const previousId = row.mediaId;
  const heicPhoto = sendAs === 'photo' && isHeicChatPhoto(row.file) && !row.previewFile;
  updateFile(name, fileKey, {
    sendAs,
    phase: heicPhoto ? 'preparing' : 'queued',
    progress: 0,
    error: null,
    canRetry: false,
    mediaId: null,
    sizeBytes: row.file.size,
    contentType: row.file.type,
    name: row.file.name || row.name,
  });
  releaseFile(previousId);
  if (previousId) void deleteChatAttachment(previousId);
  if (heicPhoto) {
    void prepareHeicPreview(name, fileKey, row.file, target, epoch);
    return;
  }
  waiting.push({ key: name, fileKey, file: row.file, target, started: epoch });
  pumpUploads();
}

export function retryComposerFile(
  key: string,
  fileKey: string,
  target: { clientId: string | null },
): void {
  const name = resolveKey(key);
  const bucket = buckets.get(name);
  const row = bucket?.files.find((item) => item.key === fileKey);
  if (!row?.file || !row.canRetry || row.phase === 'uploading' || row.phase === 'queued' || row.phase === 'preparing') {
    return;
  }
  if (row.sendAs === 'photo' && isHeicChatPhoto(row.file) && !row.previewFile) {
    updateFile(name, fileKey, { phase: 'preparing', progress: 0, error: null, canRetry: false });
    void prepareHeicPreview(name, fileKey, row.file, target, epoch);
    return;
  }
  updateFile(name, fileKey, { phase: 'queued', progress: 0, error: null, canRetry: false });
  waiting.push({ key: name, fileKey, file: row.file, target, started: epoch });
  pumpUploads();
}

export function removeComposerFile(key: string, fileKey: string): void {
  const name = resolveKey(key);
  const bucket = buckets.get(name);
  if (!bucket) return;
  const row = bucket.files.find((item) => item.key === fileKey);
  if (!row) return;
  dropWaiting(fileKey);
  stops.get(fileKey)?.abort();
  stops.delete(fileKey);
  bucket.files = bucket.files.filter((item) => item.key !== fileKey);
  syncGrouped(bucket);
  if (!composerHasSwitchablePhoto(bucket.files)) {
    bucket.sendAs = 'photo';
  }
  notify(name);
  releaseFile(row.mediaId);
  if (row.mediaId) void deleteChatAttachment(row.mediaId);
  pumpUploads();
}

export function composerDraftEpoch(): number {
  return epoch;
}

/** Забирает текст и готовые файлы. Неготовые остаются в черновике. */
export function takeOutgoing(key: string): {
  text: string;
  attachments: ThreadAttachment[];
  retry: ComposerRetry | null;
  grouped: boolean;
} | null {
  const name = resolveKey(key);
  const bucket = buckets.get(name);
  if (!bucket) {
    return null;
  }
  if (bucket.files.some((item) => item.phase === 'uploading' || item.phase === 'queued' || item.phase === 'preparing')) {
    return null;
  }
  const ready = bucket.files.filter((item) => item.phase === 'ready' && item.mediaId);
  const text = bucket.text.trim();
  if (text === '' && ready.length === 0) return null;
  const retry = bucket.retry;
  const grouped = bucket.grouped || composerPhotoCount(ready) < 2;
  for (const item of ready) holdFile(item);
  bucket.text = '';
  bucket.retry = null;
  bucket.files = bucket.files.filter((item) => !(item.phase === 'ready' && item.mediaId));
  // Если среди оставшихся файлов нет переключаемого фото, режим снова сжатый.
  // Оставшееся переключаемое фото сохраняет «Без сжатия» и группировку.
  // При сбое restoreOutgoingAttachments вернёт режим и группировку неудавшейся пачки.
  if (!composerHasSwitchablePhoto(bucket.files)) {
    bucket.sendAs = 'photo';
  }
  if (bucket.files.length === 0) {
    bucket.grouped = true;
  } else {
    syncGrouped(bucket);
  }
  notify(name);
  return {
    text,
    retry,
    grouped,
    attachments: ready.map((item) => ({
      mediaId: item.mediaId ?? '',
      fileName: item.name,
      sizeBytes: item.sizeBytes,
      contentType: item.contentType,
      kind: outgoingKind(item),
      scanStatus: 'pending' as const,
    })),
  };
}

/** Снимает из черновика уже доставленное сообщение: файлы, подпись этого куска и пустой отказ. */
export function settleDeliveredComposerMessage(
  key: string,
  message: { clientMessageId: string | null; text: string; attachments: { mediaId: string }[] },
): void {
  const name = resolveKey(key);
  const bucket = buckets.get(name);
  if (!bucket) return;
  const beforeFiles = bucket.files;
  const beforeText = bucket.text;
  const beforeNotice = bucket.notice;
  const beforeRetry = bucket.retry;
  const drop = new Set(message.attachments.map((item) => item.mediaId).filter((id) => id !== ''));
  if (drop.size > 0) {
    bucket.files = bucket.files.filter((item) => !(item.mediaId && drop.has(item.mediaId)));
    for (const id of drop) releaseFile(id);
    syncGrouped(bucket);
  }
  if (bucket.retry && message.clientMessageId && bucket.retry.clientMessageId === message.clientMessageId) {
    if (bucket.text === bucket.retry.text) bucket.text = '';
    bucket.retry = null;
  }
  const pending = bucket.files.some(
    (item) =>
      item.phase === 'ready' || item.phase === 'queued' || item.phase === 'uploading' || item.phase === 'preparing',
  );
  if (!pending && bucket.text.trim() === '') {
    bucket.notice = null;
    bucket.retry = null;
  }
  if (
    bucket.files !== beforeFiles ||
    bucket.text !== beforeText ||
    bucket.notice !== beforeNotice ||
    bucket.retry !== beforeRetry
  ) {
    notify(name);
  }
}

/** Возвращает уже загруженные файлы в черновик, сохраняя их порядок перед новыми строками. */
export function restoreOutgoingAttachments(
  key: string,
  attachments: ThreadAttachment[],
  grouped?: boolean,
): void {
  if (attachments.length === 0) return;
  const name = resolveKey(key);
  const bucket = ensure(name);
  const rows: ComposerFile[] = attachments.map((item) => {
    const held = heldFiles.get(item.mediaId);
    const file = held?.file ?? null;
    return {
      key: nextKey(),
      name: item.fileName,
      sizeBytes: item.sizeBytes,
      contentType: item.contentType,
      phase: 'ready',
      progress: 100,
      error: null,
      canRetry: false,
      mediaId: item.mediaId,
      file,
      previewFile: held?.previewFile ?? null,
      sendAs: held?.sendAs ?? (item.kind === 'image' ? 'photo' : 'file'),
      switchable: Boolean(held?.switchable),
    };
  });
  bucket.files = [...rows, ...bucket.files];
  for (const row of rows) {
    if (row.file && isHeicChatPhoto(row.file) && !row.previewFile) {
      void refreshHeicPreview(name, row.key, row.file, epoch);
    }
  }
  const restoredMode = rows.find((item) => item.switchable)?.sendAs;
  if (restoredMode) bucket.sendAs = restoredMode;
  if (grouped != null) bucket.grouped = grouped;
  syncGrouped(bucket);
  notify(name);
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
  if (target.notice == null) target.notice = source.notice;
  if (target.retry == null) target.retry = source.retry;
  if (target.files.length === 0) {
    target.sendAs = source.sendAs;
    target.grouped = source.grouped;
  }
  const present = new Set(target.files.map((item) => item.key));
  target.files = [...target.files, ...source.files.filter((item) => !present.has(item.key))];
  syncGrouped(target);
  buckets.delete(sourceKey);
  notify(sourceKey);
  notify(targetKey);
}

/**
 * Выход, конец сессии и вход другого пользователя: оборвать загрузки и стереть черновики.
 * Удаление уже известных файлов только запускается. Вызывающий его не ждёт.
 * Ответ, который всё же вернётся после обрыва, удаляет файл сам: эпоха уже сменилась.
 */
export function discardComposerDrafts(): Promise<void> {
  epoch += 1;
  waiting.length = 0;
  for (const controller of stops.values()) controller.abort();
  stops.clear();
  const ids: string[] = [];
  const keys = [...buckets.keys()];
  for (const bucket of buckets.values()) {
    for (const file of bucket.files) {
      if (file.mediaId) ids.push(file.mediaId);
    }
  }
  buckets.clear();
  moved.clear();
  heldFiles.clear();
  convertingHeic.clear();
  for (const key of keys) notify(key);
  for (const id of ids) void deleteChatAttachment(id);
  return Promise.resolve();
}

export function resetComposerDraftsForTests(): void {
  epoch += 1;
  waiting.length = 0;
  for (const controller of stops.values()) controller.abort();
  stops.clear();
  buckets.clear();
  moved.clear();
  heldFiles.clear();
  convertingHeic.clear();
  listeners.clear();
}

function isComposerPhoto(item: { contentType: string; name: string; file: File | null }): boolean {
  const type = item.file?.type || item.contentType;
  return guessAttachmentKind(type) === 'image' || canSendChatPhoto({ type, name: item.name });
}

function syncGrouped(bucket: Bucket): void {
  if (composerPhotoCount(bucket.files) < 2) bucket.grouped = true;
}

async function refreshHeicPreview(key: string, fileKey: string, file: File, started: number): Promise<void> {
  try {
    const jpeg = await convertHeicToJpeg(file);
    if (started !== epoch) return;
    const found = locate(key, fileKey);
    const row = found?.bucket.files.find((item) => item.key === fileKey);
    if (!found || !row) return;
    updateFile(found.name, fileKey, { previewFile: jpeg });
  } catch {
    // Превью после возврата в черновик не обязательно: исходник можно отправить файлом.
  }
}

async function prepareHeicPreview(
  key: string,
  fileKey: string,
  file: File,
  target: { clientId: string | null },
  started: number,
): Promise<void> {
  if (convertingHeic.has(fileKey)) return;
  convertingHeic.add(fileKey);
  try {
    const jpeg = await convertHeicToJpeg(file);
    if (started !== epoch) return;
    const found = locate(key, fileKey);
    const row = found?.bucket.files.find((item) => item.key === fileKey);
    if (!found || !row?.file) return;
    updateFile(found.name, fileKey, { previewFile: jpeg });
    const current = locate(found.name, fileKey)?.bucket.files.find((item) => item.key === fileKey);
    if (!current || current.sendAs !== 'photo' || current.phase !== 'preparing') return;
    updateFile(found.name, fileKey, { phase: 'queued', error: null, canRetry: false });
    waiting.push({ key: found.name, fileKey, file: current.file ?? file, target, started });
    if (current.switchable) void markSwitchable(found.name, fileKey, current.file ?? file, target, started);
    pumpUploads();
  } catch {
    if (started !== epoch) return;
    const found = locate(key, fileKey);
    const row = found?.bucket.files.find((item) => item.key === fileKey);
    if (!found || !row) return;
    if (row.sendAs !== 'photo') return;
    updateFile(found.name, fileKey, {
      phase: 'error',
      error: HEIC_PREPARE_ERROR,
      canRetry: true,
      progress: 0,
    });
  } finally {
    convertingHeic.delete(fileKey);
  }
}

async function markSwitchable(
  key: string,
  fileKey: string,
  file: File,
  target: { clientId: string | null },
  started: number,
): Promise<void> {
  const switchable = await canSwitchChatPhotoMode(file);
  if (started !== epoch) return;
  const found = locate(key, fileKey);
  const row = found?.bucket.files.find((item) => item.key === fileKey);
  if (!found || !row) return;
  if (row.switchable === switchable) return;
  if (switchable) {
    updateFile(found.name, fileKey, { switchable: true });
    return;
  }
  const previousId = row.mediaId;
  dropWaiting(fileKey);
  stops.get(fileKey)?.abort();
  stops.delete(fileKey);
  updateFile(found.name, fileKey, {
    switchable: false,
    sendAs: 'photo',
    phase: row.file ? 'queued' : row.phase,
    progress: 0,
    mediaId: row.file ? null : row.mediaId,
  });
  if (row.file) waiting.push({ key: found.name, fileKey, file: row.file, target, started: epoch });
  if (previousId && row.file) releaseFile(previousId);
  if (previousId && row.file) void deleteChatAttachment(previousId);
  pumpUploads();
}

function ensure(key: string): Bucket {
  const existing = buckets.get(key);
  if (existing) return existing;
  const created: Bucket = { text: '', files: [], notice: null, retry: null, sendAs: 'photo', grouped: true };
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

function outgoingKind(item: ComposerFile): 'image' | 'file' {
  const photo = item.file
    ? canSendChatPhoto(item.file)
    : canSendChatPhoto({ type: item.contentType, name: item.name });
  if (item.sendAs === 'photo') return 'image';
  if (item.sendAs === 'file' && photo) return 'file';
  return guessAttachmentKind(item.contentType);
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

function dropWaiting(fileKey: string): void {
  for (let index = waiting.length - 1; index >= 0; index -= 1) {
    if (waiting[index]?.fileKey === fileKey) waiting.splice(index, 1);
  }
}

function activeUploads(): number {
  let count = 0;
  for (const bucket of buckets.values()) {
    for (const file of bucket.files) {
      if (file.phase === 'uploading') count += 1;
    }
  }
  return count;
}

function pumpUploads(): void {
  while (activeUploads() < CHAT_ATTACHMENT_UPLOAD_CONCURRENCY && waiting.length > 0) {
    const job = waiting.shift();
    if (!job) return;
    if (job.started !== epoch) continue;
    const found = locate(job.key, job.fileKey);
    const row = found?.bucket.files.find((item) => item.key === job.fileKey);
    if (!found || !row || row.phase !== 'queued' || !row.file) continue;
    updateFile(found.name, job.fileKey, { phase: 'uploading', progress: 0, error: null, canRetry: false });
    runUpload(found.name, job.fileKey, row.file, job.target, job.started);
  }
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
  void finishUpload(key, fileKey, file, target, started, controller).finally(() => {
    if (stops.get(fileKey) === controller) stops.delete(fileKey);
    pumpUploads();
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
    const current = locate(key, fileKey)?.bucket.files.find((item) => item.key === fileKey);
    const sendAs = current?.sendAs ?? 'file';
    const switchable = current?.switchable ?? canSendChatPhoto(file);
    const asPhoto = sendAs === 'photo' && switchable;
    let source = file;
    if (asPhoto && isHeicChatPhoto(file)) {
      const preview = current?.previewFile ?? (await convertHeicToJpeg(file));
      if (!current?.previewFile) updateFile(key, fileKey, { previewFile: preview });
      source = preview;
    }
    const prepared = asPhoto ? (await compressChatPhoto(source)).file : file;
    if (started !== epoch || controller.signal.aborted || !locate(key, fileKey)) return;
    if (prepared !== file) {
      updateFile(key, fileKey, {
        sizeBytes: prepared.size,
        contentType: prepared.type || file.type,
      });
    }
    const uploaded = await uploadChatAttachment(prepared, {
      clientId: target.clientId,
      asFile: sendAs === 'file' && switchable,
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
    holdFile({
      mediaId: uploaded.id,
      file,
      previewFile: locate(key, fileKey)?.bucket.files.find((item) => item.key === fileKey)?.previewFile ?? null,
      switchable: locate(key, fileKey)?.bucket.files.find((item) => item.key === fileKey)?.switchable ?? switchable,
      sendAs: locate(key, fileKey)?.bucket.files.find((item) => item.key === fileKey)?.sendAs ?? sendAs,
    });
    updateFile(key, fileKey, {
      phase: 'ready',
      progress: 100,
      error: null,
      canRetry: false,
      mediaId: uploaded.id,
      name: uploaded.fileName || file.name,
      contentType: uploaded.contentType || file.type,
      sizeBytes: uploaded.sizeBytes > 0 ? uploaded.sizeBytes : prepared.size,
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
