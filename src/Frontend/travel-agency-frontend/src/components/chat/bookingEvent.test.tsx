import { render, screen, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter } from 'react-router-dom';
import { getConversationMessages } from '@/api/chat';
import type { ConversationDetails, ThreadMessage } from '@/api/chatModel';
import ConversationPane, { type Viewer } from './ConversationPane';

vi.mock('@/api/managerCard', () => ({
  getManagerCard: vi.fn(async () => ({ id: 'manager-1', displayName: 'Тест Менеджер', avatarUrl: '' })),
}));

vi.mock('@/api/clientCards', () => ({
  getClientCard: vi.fn(async () => ({ id: 'client-1', displayName: 'Тест Клиент' })),
}));

vi.mock('@/api/chat', () => ({
  getMyConversation: vi.fn(),
  getClientConversation: vi.fn(),
  getConversation: vi.fn(),
  getConversationMessages: vi.fn(async () => ({ messages: [], hasMoreBefore: false, hasMoreAfter: false })),
  sendMyMessage: vi.fn(),
  sendConversationMessage: vi.fn(),
  sendToClient: vi.fn(),
  markConversationRead: vi.fn(async () => ({ clientReadSeq: 0, agencyReadSeq: 0 })),
  listConversations: vi.fn(async () => ({ items: [], nextCursor: null })),
  searchConversation: vi.fn(async () => ({ seqs: [], total: 0 })),
  isCanceled: (error: unknown) =>
    Boolean(error && typeof error === 'object' && 'code' in error && (error as { code?: string }).code === 'ERR_CANCELED'),
  getUnread: vi.fn(async () => ({ kind: 'client', count: 0, mine: 0, all: 0, total: 0 })),
  subscribeChat: vi.fn(() => () => {}),
  ensureChatConnected: vi.fn(async () => {}),
  joinConversation: vi.fn(async () => {}),
  leaveConversation: vi.fn(async () => {}),
  notifyTyping: vi.fn(async () => true),
}));

const BOOKING = '11111111-2222-3333-4444-555555555555';
const CREATED = '2026-03-02T09:00:00.000Z';

const details: ConversationDetails = {
  id: 'conv-1',
  clientId: 'client-1',
  clientName: 'Тест Клиент',
  exists: true,
  header: { title: 'Турагентство', managerId: 'manager-1', managerName: 'Тест Менеджер' },
  bookings: [],
  clientReadSeq: 1,
  agencyReadSeq: 1,
  unreadCount: 0,
};

function cardMessage(patch: Partial<ThreadMessage> = {}): ThreadMessage {
  return {
    id: 'card-1',
    conversationId: 'conv-1',
    seq: 2,
    clientMessageId: null,
    bookingId: BOOKING,
    senderId: '00000000-0000-0000-0000-000000000001',
    senderName: 'Турагентство',
    senderRole: 'system',
    text: 'Создана заявка: Анталья, 7 ночей',
    kind: 'System',
    createdAt: CREATED,
    delivery: 'sent',
    event: {
      type: 'BookingCreated',
      data: {
        tourTitle: 'Анталья, 7 ночей',
        durationDays: 7,
        createdAt: CREATED,
      },
    },
    ...patch,
    attachments: patch.attachments ?? [],
  };
}

function human(id: string, seq: number): ThreadMessage {
  return {
    id,
    conversationId: 'conv-1',
    seq,
    clientMessageId: null,
    bookingId: null,
    senderId: 'manager-1',
    senderName: 'Тест Менеджер',
    senderRole: 'manager',
    text: id,
    kind: 'Human',
    attachments: [],
    createdAt: '2026-03-02T08:00:00.000Z',
    delivery: 'sent',
  };
}

const viewers: Record<string, Viewer> = {
  client: { id: 'client-1', name: 'Тест Клиент', role: 'client' },
  manager: { id: 'manager-1', name: 'Тест Менеджер', role: 'manager' },
  admin: { id: 'admin-1', name: 'Тест Админ', role: 'admin' },
};

function renderFeed(viewer: Viewer, messages: ThreadMessage[]) {
  vi.mocked(getConversationMessages).mockResolvedValue({
    messages,
    hasMoreBefore: false,
    hasMoreAfter: false,
  });
  return render(
    <MemoryRouter>
      <ConversationPane
        details={details}
        viewer={viewer}
        filter={{ kind: 'all' }}
        emptyTitle="Турагентство"
        emptyText="Пусто"
        send={async () => human('sent', 0)}
        now={new Date('2026-03-02T12:00:00.000Z')}
        timeZone="UTC"
      />
    </MemoryRouter>,
  );
}

describe('карточка заявки в ленте', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it.each([
    ['client', `/dashboard/bookings/${BOOKING}`],
    ['manager', `/manager/bookings/${BOOKING}`],
    ['admin', `/manager/bookings/${BOOKING}`],
  ])('ТК-25 %s видит название, длительность, дату и ссылку', async (role, href) => {
    renderFeed(viewers[role], [cardMessage()]);
    const card = await screen.findByTestId('booking-event-card');
    expect(within(card).getByText('Анталья, 7 ночей')).toBeInTheDocument();
    expect(within(card).getByText('7 дней')).toBeInTheDocument();
    const time = within(card).getByRole('time');
    expect(time).toHaveAttribute('dateTime', new Date(CREATED).toISOString());
    expect(time.textContent).toMatch(/2026/);
    expect(time.textContent).toMatch(/марта/);
    expect(within(card).getByRole('link', { name: 'Открыть заявку' })).toHaveAttribute('href', href);
    expect(within(card).queryByText('Турагентство')).not.toBeInTheDocument();
    expect(within(card).queryByText('отправлено')).not.toBeInTheDocument();
    expect(within(card).queryByRole('button', { name: 'Повторить' })).not.toBeInTheDocument();
  });

  it('ТК-26 карточка не склеивается с соседними сообщениями одного автора', async () => {
    renderFeed(viewers.client, [human('до', 1), cardMessage(), human('после', 3)]);
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    const names = screen.getAllByText('Тест Менеджер');
    expect(names.length).toBeGreaterThanOrEqual(2);
    expect(screen.getByText('до')).toBeInTheDocument();
    expect(screen.getByText('после')).toBeInTheDocument();
  });

  it('ТК-27 неизвестный тип и битые данные остаются строкой с запасным текстом', async () => {
    const { unmount } = renderFeed(viewers.client, [
      cardMessage({
        id: 'unknown',
        event: { type: 'ProposalSent', data: { tourTitle: 'Анталья, 7 ночей', durationDays: 7, createdAt: CREATED } },
        text: 'Создана заявка: Анталья, 7 ночей',
      }),
    ]);
    expect(await screen.findByTestId('system-event-line')).toHaveTextContent('Создана заявка: Анталья, 7 ночей');
    expect(screen.queryByTestId('booking-event-card')).not.toBeInTheDocument();
    unmount();

    renderFeed(viewers.manager, [
      cardMessage({
        id: 'broken',
        event: { type: 'BookingCreated', data: { tourTitle: '' } },
        text: 'Создана заявка',
      }),
    ]);
    expect(await screen.findByTestId('system-event-line')).toHaveTextContent('Создана заявка');
    expect(screen.queryByRole('link', { name: 'Открыть заявку' })).not.toBeInTheDocument();
  });
});
