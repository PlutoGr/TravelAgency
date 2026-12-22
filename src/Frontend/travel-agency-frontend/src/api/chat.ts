import * as signalR from '@microsoft/signalr';
import { apiClient } from '@/api/client';
import {
  mapDtoToMessage,
  type ConversationBooking,
  type ConversationDetails,
  type ConversationHeader,
  type ConversationListItem,
  type MessagePage,
  type ThreadMessage,
  type UnreadSnapshot,
} from '@/api/chatModel';

export {
  mapDtoToMessage,
  upsertMessage,
  canSendTyping,
  presenceLine,
  splitLinks,
  dayLabel,
  calendarDay,
} from '@/api/chatModel';

export type {
  ThreadMessage,
  ConversationDetails,
  ConversationListItem,
  MessagePage,
  UnreadSnapshot,
  Delivery,
  SenderRole,
} from '@/api/chatModel';

export type SendBody = {
  clientMessageId: string;
  text: string;
  bookingId?: string | null;
  attachmentIds?: string[];
};

export type ChatListener = {
  onMessage?: (conversationId: string, message: ThreadMessage) => void;
  onRead?: (conversationId: string, side: string, seq: number) => void;
  onTyping?: (conversationId: string, side: string, authorName: string) => void;
  onPresence?: (subject: string, online: boolean, lastSeenAt: string | null) => void;
  onConversation?: (conversationId: string) => void;
  onReconnected?: () => void;
};

type ChatHub = {
  start: () => Promise<void>;
  stop?: () => Promise<void>;
  invoke: (method: string, ...args: unknown[]) => Promise<unknown>;
  on: (event: string, handler: (...args: unknown[]) => void) => void;
  onreconnected: (handler: () => void) => void;
  state: string;
};

const TYPING_GAP_MS = 3000;

let hubFactory: () => ChatHub = createSignalRHub;
let hub: ChatHub | null = null;
let starting: Promise<void> | null = null;
let epoch = 0;
let attached = false;
const listeners = new Set<ChatListener>();
const joined = new Set<string>();
const typingAt = new Map<string, number>();

function getHubBaseUrl(): string {
  const override = import.meta.env.VITE_CHAT_HUB_URL;
  if (override && typeof override === 'string' && override.trim() !== '') {
    return override.trim();
  }
  const base = typeof window !== 'undefined' ? window.location.origin : '';
  return `${base}/api/v1/chat/hubs/chat`;
}

function createSignalRHub(): ChatHub {
  if (import.meta.env.MODE === 'test') {
    return {
      state: 'Connected',
      start: async () => {},
      stop: async () => {},
      invoke: async () => undefined,
      on: () => {},
      onreconnected: () => {},
    };
  }
  const connection = new signalR.HubConnectionBuilder()
    .withUrl(getHubBaseUrl(), { withCredentials: true })
    .withAutomaticReconnect()
    .build();
  return {
    get state() {
      return connection.state;
    },
    start: () => connection.start(),
    stop: () => connection.stop(),
    invoke: (method, ...args) => connection.invoke(method, ...args),
    on: (event, handler) => {
      connection.on(event, handler);
    },
    onreconnected: (handler) => {
      connection.onreconnected(handler);
    },
  };
}

function asRecord(value: unknown): Record<string, unknown> | null {
  if (value !== null && typeof value === 'object' && !Array.isArray(value)) {
    return value as Record<string, unknown>;
  }
  return null;
}

function attach(connection: ChatHub): void {
  if (attached) return;
  attached = true;
  connection.on('MessageCreated', (conversationId: unknown, dto: unknown) => {
    const record = asRecord(dto);
    if (!record) return;
    const message = mapDtoToMessage(record);
    const id = String(conversationId ?? message.conversationId);
    for (const listener of listeners) listener.onMessage?.(id, message);
  });
  connection.on('ReadUpTo', (conversationId: unknown, side: unknown, seq: unknown) => {
    const id = String(conversationId ?? '');
    const readSeq = typeof seq === 'number' ? seq : Number(seq);
    if (!Number.isFinite(readSeq)) return;
    for (const listener of listeners) listener.onRead?.(id, String(side ?? ''), readSeq);
  });
  connection.on('Typing', (conversationId: unknown, side: unknown, authorName: unknown) => {
    for (const listener of listeners) {
      listener.onTyping?.(String(conversationId ?? ''), String(side ?? ''), String(authorName ?? ''));
    }
  });
  connection.on('Presence', (subject: unknown, online: unknown, lastSeenAt: unknown) => {
    const seen = typeof lastSeenAt === 'string' && lastSeenAt !== '' ? lastSeenAt : null;
    for (const listener of listeners) {
      listener.onPresence?.(String(subject ?? ''), online === true, seen);
    }
  });
  connection.on('ConversationUpdated', (conversationId: unknown) => {
    for (const listener of listeners) listener.onConversation?.(String(conversationId ?? ''));
  });
  connection.onreconnected(() => {
    for (const id of joined) void connection.invoke('JoinConversation', id);
    for (const listener of listeners) listener.onReconnected?.();
  });
}

function connection(): ChatHub {
  if (!hub) {
    hub = hubFactory();
    attach(hub);
  }
  return hub;
}

export async function disconnectChat(): Promise<void> {
  const current = hub;
  epoch += 1;
  hub = null;
  starting = null;
  attached = false;
  joined.clear();
  typingAt.clear();
  if (!current?.stop) return;
  try {
    await current.stop();
  } catch {
    // Обрыв сокета не должен мешать выходу.
  }
}

export async function ensureChatConnected(): Promise<ChatHub | null> {
  const ticket = epoch;
  const current = connection();
  if (ticket !== epoch || hub !== current) return null;
  if (current.state === signalR.HubConnectionState.Connected || current.state === 'Connected') return current;
  if (!starting) {
    const pending = current.start().finally(() => {
      if (starting === pending) starting = null;
    });
    starting = pending;
  }
  const pending = starting;
  try {
    await pending;
  } catch (error) {
    if (ticket === epoch && hub === current) throw error;
    return null;
  }
  return ticket === epoch && hub === current ? current : null;
}

export function subscribeChat(listener: ChatListener): () => void {
  listeners.add(listener);
  void ensureChatConnected();
  return () => {
    listeners.delete(listener);
  };
}

export async function joinConversation(conversationId: string): Promise<void> {
  if (!conversationId || joined.has(conversationId)) return;
  const generation = epoch;
  joined.add(conversationId);
  try {
    const current = await ensureChatConnected();
    if (generation !== epoch) return;
    if (!current) {
      joined.delete(conversationId);
      return;
    }
    await current.invoke('JoinConversation', conversationId);
  } catch (error) {
    if (generation !== epoch) return;
    joined.delete(conversationId);
    throw error;
  }
}

export async function leaveConversation(conversationId: string): Promise<void> {
  joined.delete(conversationId);
  const current = hub;
  if (!current) return;
  try {
    await current.invoke('LeaveConversation', conversationId);
  } catch {
    // Уход из группы не блокирует закрытие экрана.
  }
}

export async function notifyTyping(conversationId: string): Promise<boolean> {
  const now = Date.now();
  const last = typingAt.get(conversationId) ?? 0;
  if (now - last < TYPING_GAP_MS) return false;
  typingAt.set(conversationId, now);
  const current = await ensureChatConnected();
  if (!current) return false;
  await current.invoke('Typing', conversationId);
  return true;
}

/** Подмена хаба в тестах. В приложении не вызывается. */
export function installChatHub(factory: () => ChatHub): void {
  epoch += 1;
  hub = null;
  starting = null;
  attached = false;
  joined.clear();
  typingAt.clear();
  hubFactory = factory;
}

export function resetChatHubForTests(): void {
  epoch += 1;
  hub = null;
  starting = null;
  attached = false;
  listeners.clear();
  joined.clear();
  typingAt.clear();
  hubFactory = createSignalRHub;
}

function mapHeader(value: unknown): ConversationHeader {
  const record = asRecord(value);
  return {
    title: typeof record?.title === 'string' && record.title !== '' ? record.title : 'Турагентство',
    managerId: typeof record?.managerId === 'string' ? record.managerId : null,
    managerName: typeof record?.managerName === 'string' && record.managerName !== '' ? record.managerName : null,
  };
}

function mapBooking(value: unknown): ConversationBooking | null {
  const record = asRecord(value);
  if (!record || typeof record.id !== 'string') return null;
  return {
    id: record.id,
    status: typeof record.status === 'string' ? record.status : String(record.status ?? ''),
    assignedManagerId: typeof record.assignedManagerId === 'string' ? record.assignedManagerId : null,
    createdAt: typeof record.createdAt === 'string' ? record.createdAt : '',
  };
}

export function mapConversationDetails(value: unknown): ConversationDetails {
  const record = asRecord(value) ?? {};
  const bookings = Array.isArray(record.bookings)
    ? record.bookings.map(mapBooking).filter((item): item is ConversationBooking => item !== null)
    : [];
  return {
    id: typeof record.id === 'string' ? record.id : null,
    clientId: typeof record.clientId === 'string' ? record.clientId : '',
    clientName: typeof record.clientName === 'string' ? record.clientName : '',
    exists: record.exists === true,
    header: mapHeader(record.header),
    bookings,
    clientReadSeq: typeof record.clientReadSeq === 'number' ? record.clientReadSeq : 0,
    agencyReadSeq: typeof record.agencyReadSeq === 'number' ? record.agencyReadSeq : 0,
    unreadCount: typeof record.unreadCount === 'number' ? record.unreadCount : 0,
  };
}

function mapListItem(value: unknown): ConversationListItem | null {
  const record = asRecord(value);
  if (!record || typeof record.id !== 'string') return null;
  return {
    id: record.id,
    clientId: typeof record.clientId === 'string' ? record.clientId : '',
    clientName: typeof record.clientName === 'string' ? record.clientName : '',
    lastMessageText: typeof record.lastMessageText === 'string' ? record.lastMessageText : '',
    lastMessageAt: typeof record.lastMessageAt === 'string' ? record.lastMessageAt : null,
    unreadCount: typeof record.unreadCount === 'number' ? record.unreadCount : 0,
    managerId: typeof record.managerId === 'string' ? record.managerId : null,
    managerName: typeof record.managerName === 'string' ? record.managerName : '',
  };
}

export function isCanceled(error: unknown): boolean {
  return Boolean(
    error &&
      typeof error === 'object' &&
      'code' in error &&
      (error as { code?: string }).code === 'ERR_CANCELED',
  );
}

export async function listConversations(
  tab: 'mine' | 'all',
  cursor?: string | null,
  q?: string | null,
  signal?: AbortSignal,
): Promise<{ items: ConversationListItem[]; nextCursor: string | null }> {
  const params = new URLSearchParams({ tab });
  if (cursor) params.set('cursor', cursor);
  const query = q?.trim() ?? '';
  if (query) params.set('q', query);
  const { data } = await apiClient.get<unknown>(`chat/conversations?${params.toString()}`, { signal });
  const record = asRecord(data);
  const items = Array.isArray(record?.items)
    ? record.items.map(mapListItem).filter((item): item is ConversationListItem => item !== null)
    : [];
  const nextCursor = typeof record?.nextCursor === 'string' && record.nextCursor !== '' ? record.nextCursor : null;
  return { items, nextCursor };
}

export async function getMyConversation(): Promise<ConversationDetails> {
  const { data } = await apiClient.get<unknown>('chat/conversations/me');
  return mapConversationDetails(data);
}

export async function getConversation(id: string): Promise<ConversationDetails> {
  const { data } = await apiClient.get<unknown>(`chat/conversations/${id}`);
  return mapConversationDetails(data);
}

export async function getClientConversation(clientId: string): Promise<ConversationDetails> {
  const { data } = await apiClient.get<unknown>(`chat/clients/${clientId}/conversation`);
  return mapConversationDetails(data);
}

export type MessageQuery = {
  beforeSeq?: number;
  afterSeq?: number;
  aroundSeq?: number;
  bookingId?: string | null;
  withoutBooking?: boolean;
  signal?: AbortSignal;
};

export async function getConversationMessages(id: string, query: MessageQuery = {}): Promise<MessagePage> {
  const params = new URLSearchParams();
  if (query.beforeSeq != null) params.set('beforeSeq', String(query.beforeSeq));
  if (query.afterSeq != null) params.set('afterSeq', String(query.afterSeq));
  if (query.aroundSeq != null) params.set('aroundSeq', String(query.aroundSeq));
  if (query.bookingId) params.set('bookingId', query.bookingId);
  if (query.withoutBooking) params.set('withoutBooking', 'true');
  const suffix = params.toString();
  const { data } = await apiClient.get<unknown>(
    `chat/conversations/${id}/messages${suffix ? `?${suffix}` : ''}`,
    { signal: query.signal },
  );
  const record = asRecord(data);
  const messages = Array.isArray(record?.messages)
    ? record.messages.map((item) => mapDtoToMessage(asRecord(item) ?? { id: '' }))
    : [];
  return {
    messages,
    hasMoreBefore: record?.hasMoreBefore === true,
    hasMoreAfter: record?.hasMoreAfter === true,
  };
}

function sendPayload(body: SendBody): {
  clientMessageId: string;
  text: string;
  bookingId?: string;
  attachmentIds?: string[];
} {
  const attachmentIds = body.attachmentIds?.filter((id) => id !== '');
  return {
    clientMessageId: body.clientMessageId,
    text: body.text,
    ...(body.bookingId ? { bookingId: body.bookingId } : {}),
    ...(attachmentIds && attachmentIds.length > 0 ? { attachmentIds } : {}),
  };
}

export async function sendMyMessage(body: SendBody): Promise<ThreadMessage> {
  const { data } = await apiClient.post<unknown>('chat/conversations/me/messages', sendPayload(body));
  return mapDtoToMessage(asRecord(data) ?? { id: '' });
}

export async function sendConversationMessage(id: string, body: SendBody): Promise<ThreadMessage> {
  const { data } = await apiClient.post<unknown>(`chat/conversations/${id}/messages`, sendPayload(body));
  return mapDtoToMessage(asRecord(data) ?? { id: '' });
}

export async function sendToClient(clientId: string, body: SendBody): Promise<ThreadMessage> {
  const { data } = await apiClient.post<unknown>(`chat/clients/${clientId}/messages`, sendPayload(body));
  return mapDtoToMessage(asRecord(data) ?? { id: '' });
}

export async function markConversationRead(
  id: string,
  upToSeq: number,
): Promise<{ clientReadSeq: number; agencyReadSeq: number }> {
  const { data } = await apiClient.post<unknown>(`chat/conversations/${id}/read`, { upToSeq });
  const record = asRecord(data);
  return {
    clientReadSeq: typeof record?.clientReadSeq === 'number' ? record.clientReadSeq : 0,
    agencyReadSeq: typeof record?.agencyReadSeq === 'number' ? record.agencyReadSeq : 0,
  };
}

export type ConversationSearchHit = {
  seqs: number[];
  total: number;
};

export async function searchConversation(
  id: string,
  q: string,
  query: { bookingId?: string | null; withoutBooking?: boolean; signal?: AbortSignal } = {},
): Promise<ConversationSearchHit> {
  const params = new URLSearchParams({ q });
  if (query.bookingId) params.set('bookingId', query.bookingId);
  if (query.withoutBooking) params.set('withoutBooking', 'true');
  const { data } = await apiClient.get<unknown>(`chat/conversations/${id}/search?${params.toString()}`, {
    signal: query.signal,
  });
  const record = asRecord(data);
  const seqs = Array.isArray(record?.seqs)
    ? record.seqs.filter((item): item is number => typeof item === 'number' && Number.isFinite(item))
    : [];
  const total = typeof record?.total === 'number' && Number.isFinite(record.total) ? record.total : seqs.length;
  return { seqs, total };
}

export async function getUnread(): Promise<UnreadSnapshot> {
  if (import.meta.env.MODE === 'test') {
    return { kind: 'client', count: 0, mine: 0, all: 0, total: 0 };
  }
  const { data } = await apiClient.get<unknown>('chat/unread');
  const record = asRecord(data) ?? {};
  if ('count' in record) {
    const count = typeof record.count === 'number' ? record.count : 0;
    return { kind: 'client', count, mine: 0, all: 0, total: count };
  }
  const mine = typeof record.mine === 'number' ? record.mine : 0;
  const all = typeof record.all === 'number' ? record.all : 0;
  const total = typeof record.total === 'number' ? record.total : mine + all;
  return { kind: 'staff', count: 0, mine, all, total };
}
