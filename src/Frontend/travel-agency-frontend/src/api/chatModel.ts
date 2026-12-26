export type SenderRole = 'client' | 'manager' | 'admin' | 'system';

export type Delivery = 'sending' | 'sent' | 'read' | 'failed';

export type AttachmentKind = 'image' | 'file';

/** Явный unavailable — файла нет. Пустой статус при отказе Media остаётся unknown. */
export type ScanStatus = 'pending' | 'clean' | 'blocked' | 'unavailable' | 'unknown';

export type ThreadAttachment = {
  mediaId: string;
  fileName: string;
  sizeBytes: number;
  contentType: string;
  kind: AttachmentKind;
  scanStatus: ScanStatus;
};

export type MessageEvent = {
  type: string;
  data: unknown;
};

export type ThreadMessage = {
  id: string;
  conversationId: string;
  seq: number;
  clientMessageId: string | null;
  bookingId: string | null;
  senderId: string;
  senderName: string;
  senderRole: SenderRole;
  text: string;
  kind: string;
  createdAt: string;
  attachments: ThreadAttachment[];
  delivery: Delivery;
  event?: MessageEvent | null;
};

export type ConversationHeader = {
  title: string;
  managerId: string | null;
  managerName: string | null;
};

export type ConversationBooking = {
  id: string;
  status: string;
  assignedManagerId: string | null;
  createdAt: string;
};

export type ConversationDetails = {
  id: string | null;
  clientId: string;
  clientName: string;
  exists: boolean;
  header: ConversationHeader;
  bookings: ConversationBooking[];
  clientReadSeq: number;
  agencyReadSeq: number;
  unreadCount: number;
};

export type ConversationListItem = {
  id: string;
  clientId: string;
  clientName: string;
  lastMessageText: string;
  lastMessageAt: string | null;
  unreadCount: number;
  managerId: string | null;
  managerName: string;
};

export type MessagePage = {
  messages: ThreadMessage[];
  hasMoreBefore: boolean;
  hasMoreAfter: boolean;
};

export type UnreadSnapshot =
  | { kind: 'client'; count: number; mine: number; all: number; total: number }
  | { kind: 'staff'; count: number; mine: number; all: number; total: number };

export type TextPart = { kind: 'text' | 'link'; value: string };

const URL_RE = /https?:\/\/[^\s<>"']+/gi;

export function mapSenderRole(value: unknown): SenderRole {
  const role = typeof value === 'string' ? value.toLowerCase() : '';
  if (role === 'manager') return 'manager';
  if (role === 'admin') return 'admin';
  if (role === 'system') return 'system';
  return 'client';
}

function textOf(value: unknown): string {
  return typeof value === 'string' ? value : '';
}

function idOf(value: unknown): string | null {
  if (typeof value === 'string' && value.trim() !== '') return value;
  if (typeof value === 'number') return String(value);
  return null;
}

export function mapScanStatus(value: unknown): ScanStatus {
  const status = typeof value === 'string' ? value.trim().toLowerCase() : '';
  if (status === 'clean' || status === 'blocked' || status === 'pending' || status === 'unavailable') return status;
  return 'unknown';
}

export function mapAttachmentKind(value: unknown): AttachmentKind {
  return typeof value === 'string' && value.trim().toLowerCase() === 'image' ? 'image' : 'file';
}

export function mapAttachment(value: unknown): ThreadAttachment | null {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) return null;
  const record = value as Record<string, unknown>;
  const mediaId = idOf(record.mediaId);
  if (!mediaId) return null;
  const size = record.sizeBytes;
  return {
    mediaId,
    fileName: textOf(record.fileName),
    sizeBytes: typeof size === 'number' && Number.isFinite(size) && size >= 0 ? size : 0,
    contentType: textOf(record.contentType),
    kind: mapAttachmentKind(record.kind),
    scanStatus: mapScanStatus(record.scanStatus),
  };
}

export function mapAttachments(value: unknown): ThreadAttachment[] {
  if (!Array.isArray(value)) return [];
  const items: ThreadAttachment[] = [];
  for (const entry of value) {
    const mapped = mapAttachment(entry);
    if (mapped) items.push(mapped);
  }
  return items;
}

export function mapDtoToMessage(dto: Record<string, unknown> & {
  conversationId?: unknown;
  seq?: unknown;
  clientMessageId?: unknown;
  bookingId?: unknown;
  senderId?: unknown;
  senderName?: unknown;
  senderRole?: unknown;
  text?: unknown;
  kind?: unknown;
  createdAt?: unknown;
  attachments?: unknown;
  event?: unknown;
}): ThreadMessage {
  return {
    id: idOf(dto.id) ?? '',
    conversationId: idOf(dto.conversationId) ?? '',
    seq: typeof dto.seq === 'number' ? dto.seq : 0,
    clientMessageId: idOf(dto.clientMessageId),
    bookingId: idOf(dto.bookingId),
    senderId: idOf(dto.senderId) ?? '',
    senderName: textOf(dto.senderName),
    senderRole: mapSenderRole(dto.senderRole),
    text: textOf(dto.text),
    kind: textOf(dto.kind) || 'Human',
    createdAt: textOf(dto.createdAt),
    attachments: mapAttachments(dto.attachments),
    delivery: 'sent',
    event: mapEvent(dto.event),
  };
}

function isSettledScanStatus(status: ScanStatus): boolean {
  return status === 'clean' || status === 'blocked' || status === 'unavailable';
}

function isOpenScanStatus(status: ScanStatus): boolean {
  return status === 'pending' || status === 'unknown';
}

export function withScanStatuses(
  list: ThreadMessage[],
  updates: { id: string; scanStatus: ScanStatus }[],
): ThreadMessage[] {
  if (updates.length === 0 || list.length === 0) return list;
  const nextStatus = new Map<string, ScanStatus>();
  for (const update of updates) {
    if (update.id) nextStatus.set(update.id, mapScanStatus(update.scanStatus));
  }
  if (nextStatus.size === 0) return list;
  let changed = false;
  const next = list.map((message) => {
    if (message.attachments.length === 0) return message;
    let touched = false;
    const attachments = message.attachments.map((item) => {
      const status = nextStatus.get(item.mediaId);
      if (!status || status === item.scanStatus) return item;
      if (isSettledScanStatus(item.scanStatus) && isOpenScanStatus(status)) return item;
      touched = true;
      return {
        ...item,
        scanStatus: status,
        fileName: status === 'blocked' ? '' : item.fileName,
      };
    });
    if (!touched) return message;
    changed = true;
    return { ...message, attachments };
  });
  return changed ? next : list;
}

function mapEvent(value: unknown): MessageEvent | null {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) return null;
  const event = value as { type?: unknown; data?: unknown };
  if (typeof event.type !== 'string' || event.type.trim() === '') return null;
  return { type: event.type, data: event.data ?? null };
}

function pending(message: ThreadMessage): boolean {
  return message.seq <= 0 || message.id.startsWith('local:');
}

function bySeq(a: ThreadMessage, b: ThreadMessage): number {
  const aPending = pending(a);
  const bPending = pending(b);
  if (aPending !== bPending) return aPending ? 1 : -1;
  return a.seq - b.seq;
}

function mergeDelivery(prev: ThreadMessage, incoming: ThreadMessage): ThreadMessage {
  const delivery =
    prev.delivery === 'read' && incoming.delivery === 'sent'
      ? 'read'
      : prev.delivery === 'failed' && incoming.delivery === 'sending'
        ? 'sending'
        : incoming.delivery;
  return { ...incoming, delivery };
}

/** Сводит ответ и эхо по clientMessageId, повтор того же id не добавляет строку. */
export function upsertMessage(list: ThreadMessage[], incoming: ThreadMessage): ThreadMessage[] {
  const byId = list.findIndex((item) => item.id === incoming.id && incoming.id !== '');
  if (byId >= 0) {
    const next = list.slice();
    next[byId] = mergeDelivery(list[byId], incoming);
    return next.sort(bySeq);
  }
  if (incoming.clientMessageId) {
    const byClient = list.findIndex((item) => item.clientMessageId === incoming.clientMessageId);
    if (byClient >= 0) {
      const next = list.slice();
      next[byClient] = mergeDelivery(list[byClient], incoming);
      return next.sort(bySeq);
    }
  }
  return [...list, incoming].sort(bySeq);
}

export function upsertAll(list: ThreadMessage[], incoming: ThreadMessage[]): ThreadMessage[] {
  return incoming.reduce(upsertMessage, list);
}

export function isOwnMessage(message: ThreadMessage, viewerId: string): boolean {
  return message.senderId === viewerId && message.senderRole !== 'system';
}

export function withReadState(
  list: ThreadMessage[],
  viewerId: string,
  viewerIsClient: boolean,
  agencyReadSeq: number,
  clientReadSeq: number,
): ThreadMessage[] {
  const cursor = viewerIsClient ? agencyReadSeq : clientReadSeq;
  return list.map((message) => {
    if (!isOwnMessage(message, viewerId)) return message;
    if (message.delivery === 'sending' || message.delivery === 'failed') return message;
    if (message.seq > 0 && cursor >= message.seq) {
      return message.delivery === 'read' ? message : { ...message, delivery: 'read' };
    }
    return message.delivery === 'read' ? { ...message, delivery: 'sent' } : message;
  });
}

export function otherSide(message: ThreadMessage, viewerIsClient: boolean, viewerId: string): boolean {
  if (message.senderId === viewerId) return false;
  if (message.senderRole === 'system' || message.kind.toLowerCase() === 'system') return false;
  if (viewerIsClient) return message.senderRole !== 'client';
  return message.senderRole === 'client';
}

export function firstUnreadId(
  list: ThreadMessage[],
  viewerIsClient: boolean,
  viewerId: string,
  readSeq: number,
): string | null {
  const found = list.find(
    (message) => message.seq > readSeq && otherSide(message, viewerIsClient, viewerId),
  );
  return found?.id ?? null;
}

export function maxSeq(list: ThreadMessage[]): number {
  return list.reduce((max, message) => (message.seq > max ? message.seq : max), 0);
}

export function minSeq(list: ThreadMessage[]): number | null {
  const real = list.filter((message) => message.seq > 0);
  if (real.length === 0) return null;
  return real.reduce((min, message) => (message.seq < min ? message.seq : min), real[0].seq);
}

export function canSendTyping(lastAt: number | undefined, now: number, gapMs = 3000): boolean {
  if (lastAt == null || lastAt === 0) return true;
  return now - lastAt >= gapMs;
}

export type PresenceView = {
  known: boolean;
  online: boolean;
  lastSeenAt: string | null;
};

export function presenceLine(state: PresenceView, now: Date, timeZone: string): string | null {
  if (!state.known) return null;
  if (state.online) return 'в сети';
  if (!state.lastSeenAt) return null;
  const seen = new Date(state.lastSeenAt);
  if (Number.isNaN(seen.getTime())) return null;
  const day = calendarDay(seen.toISOString(), timeZone);
  const today = calendarDay(now.toISOString(), timeZone);
  const yesterday = shiftDay(today, -1);
  const clock = new Intl.DateTimeFormat('ru-RU', {
    timeZone,
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).format(seen);
  if (day === today) return `был в сети сегодня в ${clock}`;
  if (day === yesterday) return `был в сети вчера в ${clock}`;
  const date = new Intl.DateTimeFormat('ru-RU', {
    timeZone,
    day: 'numeric',
    month: 'long',
    year: 'numeric',
  }).format(seen);
  return `был в сети ${date} в ${clock}`;
}

export function userTimeZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone;
}

export function calendarDay(iso: string, timeZone: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  return new Intl.DateTimeFormat('en-CA', {
    timeZone,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(date);
}

function shiftDay(day: string, delta: number): string {
  const [year, month, date] = day.split('-').map(Number);
  if (!year || !month || !date) return day;
  const utc = new Date(Date.UTC(year, month - 1, date + delta));
  return utc.toISOString().slice(0, 10);
}

export function clockLabel(iso: string, timeZone: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  return new Intl.DateTimeFormat('ru-RU', {
    timeZone,
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).format(date);
}

export function viewerWhenLabel(iso: string, timeZone: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  return new Intl.DateTimeFormat('ru-RU', {
    timeZone,
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).format(date);
}

export function dayLabel(iso: string, now: Date, timeZone: string): string {
  const day = calendarDay(iso, timeZone);
  const today = calendarDay(now.toISOString(), timeZone);
  if (day === today) return 'Сегодня';
  if (day === shiftDay(today, -1)) return 'Вчера';
  const sameYear = day.slice(0, 4) === today.slice(0, 4);
  return new Intl.DateTimeFormat('ru-RU', {
    timeZone,
    day: 'numeric',
    month: 'long',
    ...(sameYear ? {} : { year: 'numeric' }),
  }).format(new Date(iso));
}

export function splitLinks(text: string): TextPart[] {
  const parts: TextPart[] = [];
  let cursor = 0;
  for (const match of text.matchAll(URL_RE)) {
    const index = match.index ?? 0;
    const raw = match[0];
    const value = raw.replace(/[),.;:!?]+$/u, '');
    if (index > cursor) parts.push({ kind: 'text', value: text.slice(cursor, index) });
    if (value) parts.push({ kind: 'link', value });
    cursor = index + value.length;
  }
  if (cursor < text.length) parts.push({ kind: 'text', value: text.slice(cursor) });
  if (parts.length === 0) parts.push({ kind: 'text', value: text });
  return parts;
}

export function newClientMessageId(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `cm-${Date.now().toString(16)}-${Math.random().toString(16).slice(2)}`;
}

const BOOKING_STATUS: Record<string, string> = {
  '0': 'Новая',
  New: 'Новая',
  new: 'Новая',
  '1': 'В работе',
  InProgress: 'В работе',
  in_progress: 'В работе',
  '2': 'Предложение отправлено',
  ProposalSent: 'Предложение отправлено',
  proposal_sent: 'Предложение отправлено',
  '3': 'Подтверждена',
  Confirmed: 'Подтверждена',
  confirmed: 'Подтверждена',
  '4': 'Закрыта',
  Closed: 'Закрыта',
  closed: 'Закрыта',
  '5': 'Отменена',
  Cancelled: 'Отменена',
  cancelled: 'Отменена',
};

export function bookingStatusLabel(status: string): string {
  return BOOKING_STATUS[status] ?? '';
}

export function readHint(viewerIsClient: boolean): string {
  return viewerIsClient ? 'Прочитано агентством' : 'Прочитано клиентом';
}
