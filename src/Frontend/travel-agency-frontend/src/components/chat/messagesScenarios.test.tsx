import { useState } from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter, useSearchParams } from 'react-router-dom';
import {
  getClientConversation,
  getConversation,
  getConversationMessages,
  getMyConversation,
  getUnread,
  joinConversation,
  listConversations,
  notifyTyping,
  sendMyMessage,
  sendToClient,
  markConversationRead,
  type ChatListener,
} from '@/api/chat';
import type { ConversationDetails, ThreadMessage } from '@/api/chatModel';
import { useAuthStore } from '@/store/authStore';
import BookingThread from './BookingThread';
import ConversationPane, { type Viewer } from './ConversationPane';
import MessagesSection from './MessagesSection';

const NOW = new Date('2026-04-03T15:00:00Z');
const listeners: ChatListener[] = [];

vi.mock('@/api/managerCard', () => ({
  getManagerCard: vi.fn(async () => ({
    id: 'manager-1',
    displayName: 'Тест Менеджер',
    avatarUrl: '',
  })),
}));

vi.mock('@/api/clientCards', () => ({
  getClientCard: vi.fn(async () => ({
    id: 'client-1',
    displayName: 'Тест Клиент',
  })),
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
  getUnread: vi.fn(async () => ({ kind: 'staff', count: 0, mine: 2, all: 3, total: 5 })),
  subscribeChat: vi.fn((listener: ChatListener) => {
    listeners.push(listener);
    return () => {
      const index = listeners.indexOf(listener);
      if (index >= 0) listeners.splice(index, 1);
    };
  }),
  ensureChatConnected: vi.fn(async () => {}),
  joinConversation: vi.fn(async () => {}),
  leaveConversation: vi.fn(async () => {}),
  notifyTyping: vi.fn(async () => true),
}));

function emit<K extends keyof ChatListener>(key: K, ...args: Parameters<NonNullable<ChatListener[K]>>) {
  for (const listener of [...listeners]) {
    const handler = listener[key] as ((...params: Parameters<NonNullable<ChatListener[K]>>) => void) | undefined;
    handler?.(...args);
  }
}

function saved(body: { clientMessageId: string; text: string; bookingId?: string | null }, seq: number): ThreadMessage {
  return {
    id: `srv-${body.clientMessageId}`,
    conversationId: 'conv-1',
    seq,
    clientMessageId: body.clientMessageId,
    bookingId: body.bookingId ?? null,
    senderId: 'client-1',
    senderName: 'Тест Клиент',
    senderRole: 'client',
    text: body.text,
    kind: 'Human',
    createdAt: '2026-04-03T10:00:00Z',
    delivery: 'sent',
  };
}

function details(patch: Partial<ConversationDetails> = {}): ConversationDetails {
  return {
    id: 'conv-1',
    clientId: 'client-1',
    clientName: 'Тест Клиент',
    exists: true,
    header: { title: 'Турагентство', managerId: 'manager-1', managerName: 'Тест Менеджер' },
    bookings: [],
    clientReadSeq: 0,
    agencyReadSeq: 0,
    unreadCount: 0,
    ...patch,
  };
}

const clientViewer: Viewer = { id: 'client-1', name: 'Тест Клиент', role: 'client' };
const managerViewer: Viewer = { id: 'manager-1', name: 'Тест Менеджер', role: 'manager' };

function renderPane(extra: Partial<Parameters<typeof ConversationPane>[0]> = {}) {
  return render(
    <MemoryRouter>
      <ConversationPane
        details={details()}
        viewer={clientViewer}
        filter={{ kind: 'all' }}
        emptyTitle="Турагентство"
        emptyText="Напишите в турагентство — менеджер ответит в этом диалоге."
        send={(input) => sendMyMessage(input)}
        now={NOW}
        timeZone="UTC"
        {...extra}
      />
    </MemoryRouter>,
  );
}

function signIn(role: 'client' | 'manager') {
  useAuthStore.setState({
    user: {
      id: role === 'client' ? 'client-1' : 'manager-1',
      email: '',
      firstName: 'Тест',
      lastName: role === 'client' ? 'Клиент' : 'Менеджер',
      phone: '',
      role,
      createdAt: '2026-01-01T00:00:00Z',
    },
    isAuthenticated: true,
    isLoading: false,
  });
}

function setWide(wide: boolean) {
  Object.defineProperty(window, 'matchMedia', {
    configurable: true,
    writable: true,
    value: (query: string) => ({
      matches: wide,
      media: query,
      addEventListener: () => {},
      removeEventListener: () => {},
      dispatchEvent: () => false,
    }),
  });
}

async function typeAndSend(text: string) {
  const field = await screen.findByPlaceholderText('Введите сообщение...');
  fireEvent.change(field, { target: { value: text } });
  fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
}

beforeEach(() => {
  listeners.splice(0, listeners.length);
  vi.clearAllMocks();
  setWide(true);
  signIn('client');
  vi.mocked(getConversationMessages).mockResolvedValue({ messages: [], hasMoreBefore: false, hasMoreAfter: false });
  vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 1));
  vi.mocked(getMyConversation).mockResolvedValue(details({ exists: false, id: null, header: { title: 'Турагентство', managerId: null, managerName: null } }));
  vi.mocked(getUnread).mockResolvedValue({ kind: 'staff', count: 0, mine: 2, all: 3, total: 5 });
});

describe('сценарии переписки', () => {
  it('1. два одинаковых текста остаются двумя, эхо сводится по clientMessageId', async () => {
    const sent: ThreadMessage[] = [];
    vi.mocked(sendMyMessage).mockImplementation(async (body) => {
      const message = saved(body, sent.length + 1);
      sent.push(message);
      return message;
    });
    renderPane();
    await typeAndSend('Привет');
    await typeAndSend('Привет');

    expect(await screen.findAllByText('Привет')).toHaveLength(2);
    const ids = vi.mocked(sendMyMessage).mock.calls.map((call) => call[0].clientMessageId);
    expect(new Set(ids).size).toBe(2);

    emit('onMessage', 'conv-1', sent[0]);
    expect(screen.getAllByText('Привет')).toHaveLength(2);
  });

  it('2. статусы отправки, ошибки и повтора', async () => {
    let resolveSend: ((message: ThreadMessage) => void) | null = null;
    vi.mocked(sendMyMessage).mockImplementation(
      (body) =>
        new Promise<ThreadMessage>((resolve) => {
          resolveSend = () => resolve(saved(body, 1));
        }),
    );
    renderPane();
    await typeAndSend('Жду');
    expect(await screen.findByText('отправляется')).toBeInTheDocument();

    await act(async () => {
      resolveSend?.(saved({ clientMessageId: vi.mocked(sendMyMessage).mock.calls[0][0].clientMessageId, text: 'Жду' }, 1));
    });
    expect(await screen.findByText('отправлено')).toBeInTheDocument();

    emit('onRead', 'conv-1', 'agency', 1);
    expect(await screen.findByText('прочитано')).toBeInTheDocument();
    expect(screen.getByText('прочитано')).toHaveAttribute('title', 'Прочитано агентством');

    vi.mocked(sendMyMessage).mockRejectedValueOnce(new Error('network'));
    await typeAndSend('Сбой');
    expect(await screen.findByText('не отправлено')).toBeInTheDocument();
    const failedId = vi.mocked(sendMyMessage).mock.calls.at(-1)?.[0].clientMessageId;
    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 2));
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    await waitFor(() => expect(vi.mocked(sendMyMessage).mock.calls.at(-1)?.[0].clientMessageId).toBe(failedId));
  });

  it('2б. без ответа за 15 секунд сообщение помечается как не отправленное', async () => {
    vi.mocked(sendMyMessage).mockImplementation(() => new Promise<ThreadMessage>(() => {}));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    vi.useFakeTimers();
    vi.setSystemTime(NOW);
    fireEvent.change(screen.getByPlaceholderText('Введите сообщение...'), { target: { value: 'Тишина' } });
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await act(async () => {
      await vi.advanceTimersByTimeAsync(15_000);
    });
    expect(screen.getByText('не отправлено')).toBeInTheDocument();
    vi.useRealTimers();
  });

  it('3. вкладки менеджера и значки непрочитанного', async () => {
    signIn('manager');
    vi.mocked(getConversation).mockImplementation(async (id) => details({ id }));
    vi.mocked(listConversations).mockImplementation(async (tab) => ({
      items: [
        {
          id: tab === 'all' ? 'conv-all' : 'conv-mine',
          clientId: 'client-1',
          clientName: tab === 'all' ? 'Общий клиент' : 'Мой клиент',
          lastMessageText: 'последнее',
          lastMessageAt: '2026-04-03T10:00:00Z',
          unreadCount: 1,
          managerId: 'manager-2',
          managerName: 'Тест Менеджер',
        },
      ],
      nextCursor: tab === 'all' ? 'next-1' : null,
    }));
    render(
      <MemoryRouter initialEntries={['/manager/messages']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );

    expect(await screen.findByRole('tab', { name: /Мои/ })).toHaveTextContent('2');
    expect(screen.getByRole('tab', { name: /Общие/ })).toHaveTextContent('3');
    expect(await screen.findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('tab', { name: /Общие/ }));
    expect(await screen.findByText('Менеджер: Тест Менеджер')).toBeInTheDocument();
    expect(vi.mocked(listConversations)).toHaveBeenCalledWith('all');
    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    await waitFor(() => expect(vi.mocked(listConversations)).toHaveBeenCalledWith('all', 'next-1'));
  });

  it('4. клиент без чата видит приглашение, после первого сообщения входит в диалог', async () => {
    vi.mocked(getMyConversation).mockResolvedValue(
      details({
        id: null,
        exists: false,
        header: { title: 'Турагентство', managerId: null, managerName: null },
      }),
    );
    render(
      <MemoryRouter>
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );

    expect(await screen.findByText(/Напишите в турагентство/)).toBeInTheDocument();
    expect(screen.getAllByText('Турагентство').length).toBeGreaterThan(0);
    expect(screen.queryByText(/в сети/)).not.toBeInTheDocument();
    expect(screen.queryByText(/не в сети/)).not.toBeInTheDocument();

    emit('onPresence', 'agency', true, null);
    expect(await screen.findByText('в сети')).toBeInTheDocument();

    vi.mocked(sendMyMessage).mockImplementation(async (body) => {
      vi.mocked(getMyConversation).mockResolvedValue(details({ id: 'conv-born', exists: true }));
      return { ...saved(body, 1), conversationId: 'conv-born' };
    });
    await typeAndSend('Первое');
    await waitFor(() => expect(joinConversation).toHaveBeenCalledWith('conv-born'));
    expect(sendMyMessage).toHaveBeenCalled();
  });

  it('5. фильтр по заявке и карточка заявки открывают тот же диалог', async () => {
    const bookingId = 'booking-1';
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          id: 'm-book',
          conversationId: 'conv-1',
          seq: 1,
          clientMessageId: null,
          bookingId,
          senderId: 'manager-1',
          senderName: 'Тест Менеджер',
          senderRole: 'manager',
          text: 'По заявке',
          kind: 'Human',
          createdAt: '2026-04-02T10:00:00Z',
          delivery: 'sent',
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-04-01T00:00:00Z' }],
      }),
      onFilter: () => {},
    });
    expect(await screen.findByRole('button', { name: 'Все сообщения' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Заявка/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Без заявки' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Заявка/ })).toHaveAttribute('href', '/dashboard/bookings/booking-1');

    vi.mocked(getMyConversation).mockResolvedValue(details());
    const { unmount } = render(
      <MemoryRouter initialEntries={['/dashboard/bookings/booking-1']}>
        <BookingThread bookingId={bookingId} clientId="client-1" viewer={clientViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Сообщения по этой заявке')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Весь диалог' })).toHaveAttribute('href', '/dashboard/messages');
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ bookingId })),
    );
    unmount();

    signIn('manager');
    vi.mocked(getClientConversation).mockResolvedValue(details());
    render(
      <MemoryRouter initialEntries={['/manager/bookings/booking-1']}>
        <BookingThread bookingId={bookingId} clientId="client-1" viewer={managerViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByRole('link', { name: 'Весь диалог' })).toHaveAttribute(
      'href',
      '/manager/messages?chat=conv-1',
    );
    expect(sendToClient).not.toHaveBeenCalled();
  });

  it('6. лента показывает имена, склейку, дни, ранние сообщения и ссылку', async () => {
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.beforeSeq != null) {
        return {
          messages: [
            {
              id: 'older',
              conversationId: 'conv-1',
              seq: 1,
              clientMessageId: null,
              bookingId: null,
              senderId: 'manager-1',
              senderName: 'Тест Менеджер',
              senderRole: 'manager',
              text: 'Самое раннее',
              kind: 'Human',
              createdAt: '2026-04-01T09:00:00Z',
              delivery: 'sent',
            },
          ],
          hasMoreBefore: false,
          hasMoreAfter: false,
        };
      }
      return {
        messages: [
          {
            id: 'a1',
            conversationId: 'conv-1',
            seq: 2,
            clientMessageId: null,
            bookingId: null,
            senderId: 'manager-1',
            senderName: 'Тест Менеджер',
            senderRole: 'manager',
            text: 'Первая реплика',
            kind: 'Human',
            createdAt: '2026-04-02T09:00:00Z',
            delivery: 'sent',
          },
          {
            id: 'a2',
            conversationId: 'conv-1',
            seq: 3,
            clientMessageId: null,
            bookingId: null,
            senderId: 'manager-1',
            senderName: 'Тест Менеджер',
            senderRole: 'manager',
            text: 'Вторая реплика',
            kind: 'Human',
            createdAt: '2026-04-02T09:01:00Z',
            delivery: 'sent',
          },
          {
            id: 'b1',
            conversationId: 'conv-1',
            seq: 4,
            clientMessageId: null,
            bookingId: null,
            senderId: 'client-1',
            senderName: 'Тест Клиент',
            senderRole: 'client',
            text: 'Смотрите https://example.com/tour. <b>жирный</b>',
            kind: 'Human',
            createdAt: '2026-04-03T09:00:00Z',
            delivery: 'sent',
          },
        ],
        hasMoreBefore: true,
        hasMoreAfter: false,
      };
    });
    renderPane();
    const list = await screen.findByTestId('chat-message-list');
    expect(within(list).getAllByText('Тест Менеджер')).toHaveLength(1);
    expect(within(list).getByText('Вчера')).toBeInTheDocument();
    expect(within(list).getByText('Сегодня')).toBeInTheDocument();
    const link = within(list).getByRole('link', { name: 'https://example.com/tour' });
    expect(link).toHaveAttribute('target', '_blank');
    expect(link).toHaveAttribute('rel', 'noopener noreferrer');
    expect(list).toHaveTextContent('Смотрите https://example.com/tour. <b>жирный</b>');
    expect(list.querySelector('b')).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: 'Раньше' }));
    expect(await screen.findByText('Самое раннее')).toBeInTheDocument();
    expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ beforeSeq: 2 }));
  });

  it('7. граница новых сообщений и отметка прочтения', async () => {
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          id: 'old',
          conversationId: 'conv-1',
          seq: 1,
          clientMessageId: null,
          bookingId: null,
          senderId: 'manager-1',
          senderName: 'Тест Менеджер',
          senderRole: 'manager',
          text: 'Уже видели',
          kind: 'Human',
          createdAt: '2026-04-02T09:00:00Z',
          delivery: 'sent',
        },
        {
          id: 'fresh',
          conversationId: 'conv-1',
          seq: 2,
          clientMessageId: null,
          bookingId: null,
          senderId: 'manager-1',
          senderName: 'Тест Менеджер',
          senderRole: 'manager',
          text: 'Новое',
          kind: 'Human',
          createdAt: '2026-04-03T09:00:00Z',
          delivery: 'sent',
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    renderPane({ details: details({ clientReadSeq: 1, agencyReadSeq: 0 }) });
    const list = await screen.findByTestId('chat-message-list');
    const boundary = within(list).getByText('Новые сообщения');
    expect(boundary.compareDocumentPosition(within(list).getByText('Новое')) & Node.DOCUMENT_POSITION_FOLLOWING).not.toBe(0);
    await waitFor(() => expect(markConversationRead).toHaveBeenCalledWith('conv-1', 2));
  });

  it('8. после обрыва догружает сообщения новее последнего номера', async () => {
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          id: 'known',
          conversationId: 'conv-1',
          seq: 7,
          clientMessageId: null,
          bookingId: null,
          senderId: 'manager-1',
          senderName: 'Тест Менеджер',
          senderRole: 'manager',
          text: 'Уже в ленте',
          kind: 'Human',
          createdAt: '2026-04-03T09:00:00Z',
          delivery: 'sent',
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    renderPane();
    await screen.findByText('Уже в ленте');
    vi.mocked(getConversationMessages).mockClear();
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.afterSeq === 8) {
        return {
          messages: [
            {
              id: 'later',
              conversationId: 'conv-1',
              seq: 9,
              clientMessageId: null,
              bookingId: null,
              senderId: 'manager-1',
              senderName: 'Тест Менеджер',
              senderRole: 'manager',
              text: 'Догон дальше',
              kind: 'Human',
              createdAt: '2026-04-03T11:01:00Z',
              delivery: 'sent',
            },
          ],
          hasMoreBefore: false,
          hasMoreAfter: false,
        };
      }
      return {
        messages: [
          {
            id: 'late',
            conversationId: 'conv-1',
            seq: 8,
            clientMessageId: null,
            bookingId: null,
            senderId: 'manager-1',
            senderName: 'Тест Менеджер',
            senderRole: 'manager',
            text: 'Догон',
            kind: 'Human',
            createdAt: '2026-04-03T11:00:00Z',
            delivery: 'sent',
          },
        ],
        hasMoreBefore: false,
        hasMoreAfter: true,
      };
    });
    act(() => emit('onReconnected'));
    expect(await screen.findByText('Догон')).toBeInTheDocument();
    expect(await screen.findByText('Догон дальше')).toBeInTheDocument();
    expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ afterSeq: 7 }));
    expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ afterSeq: 8 }));
  });

  it('9. набор текста уходит не чаще раза в 3 секунды и гаснет через 5 секунд', async () => {
    renderPane();
    const field = await screen.findByPlaceholderText('Введите сообщение...');
    vi.useFakeTimers();
    vi.setSystemTime(NOW);
    fireEvent.change(field, { target: { value: 'а' } });
    fireEvent.change(field, { target: { value: 'аб' } });
    expect(notifyTyping).toHaveBeenCalledTimes(1);

    act(() => {
      vi.advanceTimersByTime(2000);
    });
    fireEvent.change(field, { target: { value: 'абв' } });
    expect(notifyTyping).toHaveBeenCalledTimes(1);

    act(() => {
      vi.advanceTimersByTime(1000);
    });
    fireEvent.change(field, { target: { value: 'абвг' } });
    expect(notifyTyping).toHaveBeenCalledTimes(2);

    act(() => emit('onTyping', 'conv-1', 'agency', 'Тест Менеджер'));
    expect(screen.getByText(/печатает…/)).toBeInTheDocument();
    act(() => {
      vi.advanceTimersByTime(5000);
    });
    expect(screen.queryByText(/печатает…/)).not.toBeInTheDocument();
    vi.useRealTimers();
  });

  it('10. на телефоне два экрана, без скрепки и поиска', async () => {
    setWide(false);
    vi.mocked(getMyConversation).mockResolvedValue(
      details({ header: { title: 'Турагентство', managerId: null, managerName: null } }),
    );
    render(
      <MemoryRouter>
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );

    const list = await screen.findByLabelText('Список чатов');
    expect(within(list).getByRole('button', { name: /Турагентство/ })).toBeInTheDocument();
    expect(screen.queryByLabelText('Диалог')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /прикрепить/i })).not.toBeInTheDocument();
    expect(screen.queryByRole('searchbox')).not.toBeInTheDocument();
    expect(screen.queryByText('Появится позже')).not.toBeInTheDocument();

    fireEvent.click(within(list).getByRole('button', { name: /Турагентство/ }));
    expect(await screen.findByLabelText('Диалог')).toBeInTheDocument();
    expect(screen.queryByLabelText('Список чатов')).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Назад к списку чатов' }));
    expect(await screen.findByLabelText('Список чатов')).toBeInTheDocument();
    expect(screen.queryByLabelText('Диалог')).not.toBeInTheDocument();
  });

  it('смена вкладки открывает первую строку нового списка и сбрасывает фильтр', async () => {
    signIn('manager');
    let releaseAll: ((page: { items: { id: string; clientId: string; clientName: string; lastMessageText: string; lastMessageAt: string; unreadCount: number; managerId: string; managerName: string }[]; nextCursor: null }) => void) | null = null;
    vi.mocked(listConversations).mockImplementation(async (tab) => {
      if (tab === 'all') {
        return new Promise((resolve) => {
          releaseAll = resolve;
        });
      }
      return {
        items: [
          {
            id: 'conv-mine',
            clientId: 'client-1',
            clientName: 'Мой клиент',
            lastMessageText: 'моё',
            lastMessageAt: '2026-04-03T10:00:00Z',
            unreadCount: 0,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: null,
      };
    });
    vi.mocked(getConversation).mockImplementation(async (id) =>
      details({
        id,
        clientName: id === 'conv-all' ? 'Общий клиент' : 'Мой клиент',
        bookings: [
          {
            id: 'booking-1',
            status: 'in_progress',
            assignedManagerId: 'manager-1',
            createdAt: '2026-04-01T00:00:00Z',
          },
        ],
      }),
    );
    render(
      <MemoryRouter initialEntries={['/manager/messages']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );

    expect(await screen.findByRole('button', { name: /Заявка/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Заявка/ }));
    expect(screen.getByRole('button', { name: /Заявка/ })).toHaveAttribute('aria-pressed', 'true');

    fireEvent.click(screen.getByRole('tab', { name: /Общие/ }));
    await act(async () => {
      await Promise.resolve();
    });
    expect(vi.mocked(getConversation).mock.calls.filter((call) => call[0] === 'conv-mine').length).toBe(1);

    await act(async () => {
      releaseAll?.({
        items: [
          {
            id: 'conv-all',
            clientId: 'client-2',
            clientName: 'Общий клиент',
            lastMessageText: 'общее',
            lastMessageAt: '2026-04-03T11:00:00Z',
            unreadCount: 0,
            managerId: 'manager-2',
            managerName: 'Другой менеджер',
          },
        ],
        nextCursor: null,
      });
    });
    expect(await screen.findAllByText('Общий клиент')).toHaveLength(2);
    await waitFor(() => expect(getConversation).toHaveBeenCalledWith('conv-all'));
    expect(screen.getByRole('button', { name: 'Все сообщения' })).toHaveAttribute('aria-pressed', 'true');
  });

  it('возврат по истории сразу убирает чаты предыдущей вкладки', async () => {
    signIn('manager');
    let releaseAll: ((page: {
      items: {
        id: string;
        clientId: string;
        clientName: string;
        lastMessageText: string;
        lastMessageAt: string;
        unreadCount: number;
        managerId: string;
        managerName: string;
      }[];
      nextCursor: null;
    }) => void) | null = null;
    vi.mocked(listConversations).mockImplementation(async (tab) => {
      if (tab === 'all') {
        return new Promise((resolve) => {
          releaseAll = resolve;
        });
      }
      return {
        items: [
          {
            id: 'conv-mine',
            clientId: 'client-1',
            clientName: 'Мой клиент',
            lastMessageText: 'моё',
            lastMessageAt: '2026-04-03T10:00:00Z',
            unreadCount: 0,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: 'page-2',
      };
    });
    function HistoryTab() {
      const [, setParams] = useSearchParams();
      return (
        <button
          type="button"
          onClick={() =>
            setParams((prev) => {
              const next = new URLSearchParams(prev);
              next.set('tab', 'all');
              return next;
            })
          }
        >
          История: общие
        </button>
      );
    }
    render(
      <MemoryRouter initialEntries={['/manager/messages?tab=mine']}>
        <HistoryTab />
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );

    expect(await screen.findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Показать ещё' })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'История: общие' }));
    const list = screen.getByLabelText('Список чатов');
    expect(within(list).queryByRole('button', { name: /Мой клиент/ })).not.toBeInTheDocument();
    expect(within(list).queryByRole('button', { name: 'Показать ещё' })).not.toBeInTheDocument();

    await act(async () => {
      releaseAll?.({
        items: [
          {
            id: 'conv-all',
            clientId: 'client-2',
            clientName: 'Общий клиент',
            lastMessageText: 'общее',
            lastMessageAt: '2026-04-03T11:00:00Z',
            unreadCount: 0,
            managerId: 'manager-2',
            managerName: 'Другой менеджер',
          },
        ],
        nextCursor: null,
      });
    });
    expect(await within(screen.getByLabelText('Список чатов')).findByRole('button', { name: /Общий клиент/ })).toBeInTheDocument();
  });

  it('«Показать ещё» дописывает следующую страницу той же вкладки', async () => {
    signIn('manager');
    vi.mocked(listConversations).mockImplementation(async (_tab, cursor) => ({
      items: [
        cursor
          ? {
              id: 'conv-more',
              clientId: 'client-2',
              clientName: 'Следующий клиент',
              lastMessageText: 'ещё',
              lastMessageAt: '2026-04-03T09:00:00Z',
              unreadCount: 0,
              managerId: 'manager-1',
              managerName: 'Тест Менеджер',
            }
          : {
              id: 'conv-mine',
              clientId: 'client-1',
              clientName: 'Мой клиент',
              lastMessageText: 'моё',
              lastMessageAt: '2026-04-03T10:00:00Z',
              unreadCount: 0,
              managerId: 'manager-1',
              managerName: 'Тест Менеджер',
            },
      ],
      nextCursor: cursor ? null : 'page-2',
    }));
    render(
      <MemoryRouter initialEntries={['/manager/messages?tab=mine']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    const list = await screen.findByLabelText('Список чатов');
    expect(await within(list).findByRole('button', { name: /Следующий клиент/ })).toBeInTheDocument();
    expect(within(list).getByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    expect(within(list).queryByRole('button', { name: 'Показать ещё' })).not.toBeInTheDocument();
  });

  it('поздний ответ «Показать ещё» не попадает в уже заменённый список', async () => {
    signIn('manager');
    let releaseMore: ((page: {
      items: {
        id: string;
        clientId: string;
        clientName: string;
        lastMessageText: string;
        lastMessageAt: string;
        unreadCount: number;
        managerId: string;
        managerName: string;
      }[];
      nextCursor: string | null;
    }) => void) | null = null;
    let releaseAll: ((page: {
      items: {
        id: string;
        clientId: string;
        clientName: string;
        lastMessageText: string;
        lastMessageAt: string;
        unreadCount: number;
        managerId: string;
        managerName: string;
      }[];
      nextCursor: null;
    }) => void) | null = null;
    vi.mocked(listConversations).mockImplementation(async (tab, cursor) => {
      if (cursor) {
        return new Promise((resolve) => {
          releaseMore = resolve;
        });
      }
      if (tab === 'all') {
        return new Promise((resolve) => {
          releaseAll = resolve;
        });
      }
      return {
        items: [
          {
            id: 'conv-mine',
            clientId: 'client-1',
            clientName: 'Мой клиент',
            lastMessageText: 'моё',
            lastMessageAt: '2026-04-03T10:00:00Z',
            unreadCount: 0,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: 'page-2',
      };
    });
    render(
      <MemoryRouter initialEntries={['/manager/messages?tab=mine']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    fireEvent.click(screen.getByRole('tab', { name: /Общие/ }));

    await act(async () => {
      releaseAll?.({
        items: [
          {
            id: 'conv-all',
            clientId: 'client-2',
            clientName: 'Общий клиент',
            lastMessageText: 'общее',
            lastMessageAt: '2026-04-03T11:00:00Z',
            unreadCount: 0,
            managerId: 'manager-2',
            managerName: 'Другой менеджер',
          },
        ],
        nextCursor: null,
      });
    });
    expect(await screen.findByRole('button', { name: /Общий клиент/ })).toBeInTheDocument();

    await act(async () => {
      releaseMore?.({
        items: [
          {
            id: 'conv-stale',
            clientId: 'client-3',
            clientName: 'Чужой клиент',
            lastMessageText: 'чужое',
            lastMessageAt: '2026-04-03T08:00:00Z',
            unreadCount: 0,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: 'page-3',
      });
    });

    const list = screen.getByLabelText('Список чатов');
    expect(within(list).queryByRole('button', { name: /Чужой клиент/ })).not.toBeInTheDocument();
    expect(within(list).queryByRole('button', { name: 'Показать ещё' })).not.toBeInTheDocument();
    expect(within(list).getByRole('button', { name: /Общий клиент/ })).toBeInTheDocument();
  });

  it('после «Показать ещё» живое сообщение оставляет вторую страницу', async () => {
    signIn('manager');
    let releaseReload: ((page: { items: { id: string; clientId: string; clientName: string; lastMessageText: string; lastMessageAt: string; unreadCount: number; managerId: string; managerName: string }[]; nextCursor: null }) => void) | null = null;
    let opened = false;
    vi.mocked(listConversations).mockImplementation(async (_tab, cursor) => {
      if (cursor) {
        return {
          items: [
            {
              id: 'conv-more',
              clientId: 'client-2',
              clientName: 'Вторая страница',
              lastMessageText: 'дальше',
              lastMessageAt: '2026-04-03T08:00:00Z',
              unreadCount: 0,
              managerId: 'manager-1',
              managerName: 'Тест Менеджер',
            },
          ],
          nextCursor: 'page-3',
        };
      }
      if (opened) {
        return new Promise((resolve) => {
          releaseReload = resolve;
        });
      }
      opened = true;
      return {
        items: [
          {
            id: 'conv-mine',
            clientId: 'client-1',
            clientName: 'Мой клиент',
            lastMessageText: 'моё',
            lastMessageAt: '2026-04-03T10:00:00Z',
            unreadCount: 0,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: 'page-2',
      };
    });
    render(
      <MemoryRouter initialEntries={['/manager/messages?tab=mine']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await screen.findByRole('button', { name: /Вторая страница/ })).toBeInTheDocument();
    const calls = vi.mocked(listConversations).mock.calls.length;
    act(() => {
      emit('onMessage', 'conv-1', {
        id: 'live',
        conversationId: 'conv-1',
        seq: 1,
        clientMessageId: null,
        bookingId: null,
        senderId: 'client-1',
        senderName: 'Мой клиент',
        senderRole: 'client',
        text: 'живое',
        kind: 'Human',
        createdAt: '2026-04-03T12:00:00Z',
        delivery: 'sent',
      });
      emit('onMessage', 'conv-1', {
        id: 'live-2',
        conversationId: 'conv-1',
        seq: 2,
        clientMessageId: null,
        bookingId: null,
        senderId: 'client-1',
        senderName: 'Мой клиент',
        senderRole: 'client',
        text: 'ещё живое',
        kind: 'Human',
        createdAt: '2026-04-03T12:01:00Z',
        delivery: 'sent',
      });
    });
    await waitFor(() => expect(vi.mocked(listConversations).mock.calls.length).toBe(calls + 1));
    await act(async () => {
      releaseReload?.({
        items: [
          {
            id: 'conv-mine',
            clientId: 'client-1',
            clientName: 'Мой клиент',
            lastMessageText: 'свежее',
            lastMessageAt: '2026-04-03T12:01:00Z',
            unreadCount: 1,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: null,
      });
    });
    const list = screen.getByLabelText('Список чатов');
    expect(within(list).getByRole('button', { name: /Вторая страница/ })).toBeInTheDocument();
    expect(within(list).getByRole('button', { name: /свежее/ })).toBeInTheDocument();
    expect(within(list).getByRole('button', { name: 'Показать ещё' })).toBeInTheDocument();
    expect(vi.mocked(listConversations).mock.calls.length).toBe(calls + 1);
  });

  it('«Показать ещё» во время обновления не подменяет курсор новой страницы', async () => {
    signIn('manager');
    let releaseMore: ((page: { items: { id: string; clientId: string; clientName: string; lastMessageText: string; lastMessageAt: string; unreadCount: number; managerId: string; managerName: string }[]; nextCursor: string }) => void) | null = null;
    let releaseReload: ((page: { items: { id: string; clientId: string; clientName: string; lastMessageText: string; lastMessageAt: string; unreadCount: number; managerId: string; managerName: string }[]; nextCursor: string }) => void) | null = null;
    let opened = false;
    vi.mocked(listConversations).mockImplementation(async (_tab, cursor) => {
      if (cursor) {
        return new Promise((resolve) => {
          releaseMore = resolve;
        });
      }
      if (opened) {
        return new Promise((resolve) => {
          releaseReload = resolve;
        });
      }
      opened = true;
      return {
        items: [
          {
            id: 'conv-mine',
            clientId: 'client-1',
            clientName: 'Мой клиент',
            lastMessageText: 'моё',
            lastMessageAt: '2026-04-03T10:00:00Z',
            unreadCount: 0,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: 'page-2',
      };
    });
    render(
      <MemoryRouter initialEntries={['/manager/messages?tab=mine']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    act(() => emit('onConversation', 'conv-1'));
    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    await waitFor(() => expect(releaseReload).toBeTruthy());

    await act(async () => {
      releaseReload?.({
        items: [
          {
            id: 'conv-fresh',
            clientId: 'client-4',
            clientName: 'Свежий клиент',
            lastMessageText: 'свежее',
            lastMessageAt: '2026-04-03T12:00:00Z',
            unreadCount: 0,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: 'page-fresh',
      });
    });
    expect(await screen.findByRole('button', { name: /Свежий клиент/ })).toBeInTheDocument();

    await act(async () => {
      releaseMore?.({
        items: [
          {
            id: 'conv-stale',
            clientId: 'client-3',
            clientName: 'Чужой клиент',
            lastMessageText: 'чужое',
            lastMessageAt: '2026-04-03T08:00:00Z',
            unreadCount: 0,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: 'page-3',
      });
    });
    expect(screen.queryByRole('button', { name: /Чужой клиент/ })).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    await waitFor(() => expect(listConversations).toHaveBeenCalledWith('mine', 'page-fresh'));
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[1] === 'page-3')).toBe(false);
  });

  it('ошибка «Показать ещё» предлагает повтор', async () => {
    signIn('manager');
    let moreCalls = 0;
    vi.mocked(listConversations).mockImplementation(async (_tab, cursor) => {
      if (cursor) {
        moreCalls += 1;
        if (moreCalls === 1) throw new Error('network');
        return {
          items: [
            {
              id: 'conv-more',
              clientId: 'client-2',
              clientName: 'Вторая страница',
              lastMessageText: 'дальше',
              lastMessageAt: '2026-04-03T08:00:00Z',
              unreadCount: 0,
              managerId: 'manager-1',
              managerName: 'Тест Менеджер',
            },
          ],
          nextCursor: null,
        };
      }
      return {
        items: [
          {
            id: 'conv-mine',
            clientId: 'client-1',
            clientName: 'Мой клиент',
            lastMessageText: 'моё',
            lastMessageAt: '2026-04-03T10:00:00Z',
            unreadCount: 0,
            managerId: 'manager-1',
            managerName: 'Тест Менеджер',
          },
        ],
        nextCursor: 'page-2',
      };
    });
    render(
      <MemoryRouter initialEntries={['/manager/messages?tab=mine']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await screen.findByRole('button', { name: 'Повторить' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Вторая страница/ })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByRole('button', { name: /Вторая страница/ })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Повторить' })).not.toBeInTheDocument();
  });

  it('диалог по адресу открывается, даже если его нет на первой странице', async () => {
    signIn('manager');
    vi.mocked(listConversations).mockResolvedValue({
      items: [
        {
          id: 'conv-mine',
          clientId: 'client-1',
          clientName: 'Мой клиент',
          lastMessageText: 'моё',
          lastMessageAt: '2026-04-03T10:00:00Z',
          unreadCount: 0,
          managerId: 'manager-1',
          managerName: 'Тест Менеджер',
        },
      ],
      nextCursor: null,
    });
    vi.mocked(getConversation).mockImplementation(async (id) =>
      details({ id, clientName: id === 'conv-deep' ? 'Дальний клиент' : 'Мой клиент' }),
    );
    render(
      <MemoryRouter initialEntries={['/manager/messages?chat=conv-deep']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );

    expect(await screen.findByText('Дальний клиент')).toBeInTheDocument();
    expect(getConversation).toHaveBeenCalledWith('conv-deep');
    expect(vi.mocked(getConversation).mock.calls.some((call) => call[0] === 'conv-mine')).toBe(false);
  });

  it('ошибка открытия диалога повторяет запрос', async () => {
    signIn('manager');
    vi.mocked(listConversations).mockResolvedValue({ items: [], nextCursor: null });
    vi.mocked(getConversation).mockRejectedValueOnce(new Error('network'));
    render(
      <MemoryRouter initialEntries={['/manager/messages?chat=conv-deep']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Не удалось открыть диалог')).toBeInTheDocument();
    vi.mocked(getConversation).mockResolvedValue(details({ id: 'conv-deep', clientName: 'Дальний клиент' }));
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('Дальний клиент')).toBeInTheDocument();
  });

  it('входящее в открытом диалоге отмечается прочитанным', async () => {
    vi.mocked(getConversationMessages).mockResolvedValue({ messages: [], hasMoreBefore: false, hasMoreAfter: false });
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    vi.mocked(markConversationRead).mockClear();
    act(() =>
      emit('onMessage', 'conv-1', {
        id: 'fresh-in',
        conversationId: 'conv-1',
        seq: 4,
        clientMessageId: null,
        bookingId: null,
        senderId: 'manager-1',
        senderName: 'Тест Менеджер',
        senderRole: 'manager',
        text: 'Свежее',
        kind: 'Human',
        createdAt: '2026-04-03T12:00:00Z',
        delivery: 'sent',
      }),
    );
    expect(await screen.findByText('Свежее')).toBeInTheDocument();
    await waitFor(() => expect(markConversationRead).toHaveBeenCalledWith('conv-1', 4));
  });

  it('ошибка ленты повторяет загрузку', async () => {
    vi.mocked(getConversationMessages).mockRejectedValueOnce(new Error('network'));
    renderPane();
    expect(await screen.findByText('Не удалось загрузить переписку')).toBeInTheDocument();
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          id: 'again',
          conversationId: 'conv-1',
          seq: 1,
          clientMessageId: null,
          bookingId: null,
          senderId: 'manager-1',
          senderName: 'Тест Менеджер',
          senderRole: 'manager',
          text: 'После повтора',
          kind: 'Human',
          createdAt: '2026-04-03T09:00:00Z',
          delivery: 'sent',
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText('После повтора')).toBeInTheDocument();
  });

  it('чужое сообщение не попадает в фильтр заявки и не отмечается прочитанным', async () => {
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          id: 'own-booking',
          conversationId: 'conv-1',
          seq: 2,
          clientMessageId: null,
          bookingId: 'booking-1',
          senderId: 'manager-1',
          senderName: 'Тест Менеджер',
          senderRole: 'manager',
          text: 'По заявке',
          kind: 'Human',
          createdAt: '2026-04-03T09:00:00Z',
          delivery: 'sent',
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    renderPane({
      filter: { kind: 'booking', bookingId: 'booking-1' },
      details: details({ clientReadSeq: 0 }),
    });
    expect(await screen.findByText('По заявке')).toBeInTheDocument();
    expect(markConversationRead).not.toHaveBeenCalled();

    act(() =>
      emit('onMessage', 'conv-1', {
        id: 'other-booking',
        conversationId: 'conv-1',
        seq: 5,
        clientMessageId: null,
        bookingId: 'booking-2',
        senderId: 'manager-1',
        senderName: 'Тест Менеджер',
        senderRole: 'manager',
        text: 'Другая заявка',
        kind: 'Human',
        createdAt: '2026-04-03T12:00:00Z',
        delivery: 'sent',
      }),
    );
    expect(screen.queryByText('Другая заявка')).not.toBeInTheDocument();
    expect(markConversationRead).not.toHaveBeenCalled();
  });

  it('подгруженные ранние сообщения остаются при смене курсора прочтения', async () => {
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.beforeSeq != null) {
        return {
          messages: [
            {
              id: 'early',
              conversationId: 'conv-1',
              seq: 1,
              clientMessageId: null,
              bookingId: null,
              senderId: 'manager-1',
              senderName: 'Тест Менеджер',
              senderRole: 'manager',
              text: 'Раннее',
              kind: 'Human',
              createdAt: '2026-04-01T09:00:00Z',
              delivery: 'sent',
            },
          ],
          hasMoreBefore: false,
          hasMoreAfter: false,
        };
      }
      return {
        messages: [
          {
            id: 'late',
            conversationId: 'conv-1',
            seq: 4,
            clientMessageId: null,
            bookingId: null,
            senderId: 'manager-1',
            senderName: 'Тест Менеджер',
            senderRole: 'manager',
            text: 'Позднее',
            kind: 'Human',
            createdAt: '2026-04-03T09:00:00Z',
            delivery: 'sent',
          },
        ],
        hasMoreBefore: true,
        hasMoreAfter: false,
      };
    });
    const view = renderPane({ details: details({ clientReadSeq: 0 }) });
    expect(await screen.findByText('Позднее')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Раньше' }));
    expect(await screen.findByText('Раннее')).toBeInTheDocument();
    const calls = vi.mocked(getConversationMessages).mock.calls.length;

    view.rerender(
      <MemoryRouter>
        <ConversationPane
          details={details({ clientReadSeq: 4 })}
          viewer={clientViewer}
          filter={{ kind: 'all' }}
          emptyTitle="Турагентство"
          emptyText="Напишите в турагентство — менеджер ответит в этом диалоге."
          send={(input) => sendMyMessage(input)}
          now={NOW}
          timeZone="UTC"
        />
      </MemoryRouter>,
    );

    expect(screen.getByText('Раннее')).toBeInTheDocument();
    expect(screen.getByText('Позднее')).toBeInTheDocument();
    expect(vi.mocked(getConversationMessages).mock.calls.length).toBe(calls);
  });

  it('повтор после ошибки списка снимает ошибку', async () => {
    vi.mocked(getMyConversation).mockRejectedValueOnce(new Error('network'));
    render(
      <MemoryRouter>
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Не удалось загрузить сообщения')).toBeInTheDocument();
    vi.mocked(getMyConversation).mockResolvedValue(
      details({ header: { title: 'Турагентство', managerId: null, managerName: null } }),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByText(/Напишите в турагентство/)).toBeInTheDocument();
    expect(screen.queryByText('Не удалось загрузить сообщения')).not.toBeInTheDocument();
  });

  it('ТК-28 карточка приходит по хабу один раз и догружается после обрыва', async () => {
    const bookingId = '11111111-2222-3333-4444-555555555555';
    const card: ThreadMessage = {
      id: 'card-live',
      conversationId: 'conv-1',
      seq: 2,
      clientMessageId: null,
      bookingId,
      senderId: '00000000-0000-0000-0000-000000000001',
      senderName: 'Турагентство',
      senderRole: 'system',
      text: 'Создана заявка: Анталья, 7 ночей',
      kind: 'System',
      createdAt: '2026-03-02T09:00:00.000Z',
      delivery: 'sent',
      event: {
        type: 'BookingCreated',
        data: { tourTitle: 'Анталья, 7 ночей', durationDays: 1, createdAt: '2026-03-02T09:00:00.000Z' },
      },
    };
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    renderPane({ details: details({ clientReadSeq: 0, agencyReadSeq: 0, unreadCount: 0 }) });
    await screen.findByText(/Напишите в турагентство/);
    act(() => emit('onMessage', 'conv-1', card));
    act(() => emit('onMessage', 'conv-1', card));
    expect(await screen.findAllByTestId('booking-event-card')).toHaveLength(1);
    expect(screen.getByText('1 день')).toBeInTheDocument();

    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.afterSeq === 2) {
        return { messages: [], hasMoreBefore: false, hasMoreAfter: false };
      }
      return { messages: [card], hasMoreBefore: false, hasMoreAfter: false };
    });
    act(() => emit('onReconnected'));
    expect(await screen.findAllByTestId('booking-event-card')).toHaveLength(1);
    expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ afterSeq: 2 }));
  });

  it('ТК-29 фильтр по заявке оставляет карточку, «без заявки» её скрывает', async () => {
    const bookingId = 'booking-card';
    const card: ThreadMessage = {
      id: 'card-filter',
      conversationId: 'conv-1',
      seq: 1,
      clientMessageId: null,
      bookingId,
      senderId: '00000000-0000-0000-0000-000000000001',
      senderName: 'Турагентство',
      senderRole: 'system',
      text: 'Создана заявка: Анталья, 7 ночей',
      kind: 'System',
      createdAt: '2026-03-02T09:00:00.000Z',
      delivery: 'sent',
      event: {
        type: 'BookingCreated',
        data: { tourTitle: 'Анталья, 7 ночей', durationDays: 2, createdAt: '2026-03-02T09:00:00.000Z' },
      },
    };
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.withoutBooking) return { messages: [], hasMoreBefore: false, hasMoreAfter: false };
      return { messages: [card], hasMoreBefore: false, hasMoreAfter: false };
    });
    function FilterHarness() {
      const [filter, setFilter] = useState<
        { kind: 'all' } | { kind: 'booking'; bookingId: string } | { kind: 'none' }
      >({ kind: 'all' });
      return (
        <MemoryRouter>
          <ConversationPane
            details={details({
              bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-01T00:00:00Z' }],
            })}
            viewer={clientViewer}
            filter={filter}
            onFilter={setFilter}
            emptyTitle="Турагентство"
            emptyText="Напишите в турагентство — менеджер ответит в этом диалоге."
            send={(input) => sendMyMessage(input)}
            now={NOW}
            timeZone="UTC"
          />
        </MemoryRouter>
      );
    }
    const view = render(<FilterHarness />);
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    expect(screen.getByText('2 дня')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Заявка/ }));
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ bookingId })),
    );
    expect(screen.getByTestId('booking-event-card')).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Без заявки' }));
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ withoutBooking: true })),
    );
    await waitFor(() => expect(screen.queryByTestId('booking-event-card')).not.toBeInTheDocument());
    view.unmount();

    vi.mocked(getMyConversation).mockResolvedValue(
      details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-01T00:00:00Z' }],
      }),
    );
    const { unmount } = render(
      <MemoryRouter>
        <BookingThread bookingId={bookingId} clientId="client-1" viewer={clientViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Сообщения по этой заявке')).toBeInTheDocument();
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    unmount();
  });

  it('ТК-30 системная карточка не считается непрочитанной и не рисует границу', async () => {
    const card: ThreadMessage = {
      id: 'card-unread',
      conversationId: 'conv-1',
      seq: 1,
      clientMessageId: null,
      bookingId: 'booking-unread',
      senderId: '00000000-0000-0000-0000-000000000001',
      senderName: 'Турагентство',
      senderRole: 'system',
      text: 'Создана заявка: Анталья, 7 ночей',
      kind: 'System',
      createdAt: '2026-03-02T09:00:00.000Z',
      delivery: 'sent',
      event: {
        type: 'BookingCreated',
        data: { tourTitle: 'Анталья, 7 ночей', durationDays: 5, createdAt: '2026-03-02T09:00:00.000Z' },
      },
    };
    vi.mocked(getUnread).mockResolvedValue({ kind: 'client', count: 0, mine: 0, all: 0, total: 0 });
    vi.mocked(getMyConversation).mockResolvedValue(details({ unreadCount: 0, clientReadSeq: 0, agencyReadSeq: 0 }));
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [card],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    render(
      <MemoryRouter>
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    expect(screen.queryByText('Новые сообщения')).not.toBeInTheDocument();
    expect(screen.queryByText(/Непрочитанных/)).not.toBeInTheDocument();
  });
});
