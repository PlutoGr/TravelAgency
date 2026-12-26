import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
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
  searchConversation,
  notifyTyping,
  sendMyMessage,
  sendConversationMessage,
  sendToClient,
  markConversationRead,
  type ChatListener,
} from '@/api/chat';
import {
  ChatUploadError,
  deleteChatAttachment,
  getMediaFileStatuses,
  uploadChatAttachment,
} from '@/api/chatAttachment';
import type { ConversationDetails, ThreadMessage } from '@/api/chatModel';
import { useAuthStore } from '@/store/authStore';
import BookingThread from './BookingThread';
import { resetComposerDraftsForTests } from '@/store/composerDraft';
import { compressChatPhoto } from '@/utils/compressChatPhoto';
import { convertHeicToJpeg, HEIC_PREPARE_ERROR } from '@/utils/convertHeicToJpeg';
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
  searchConversation: vi.fn(async () => ({ seqs: [], total: 0 })),
  isCanceled: (error: unknown) =>
    Boolean(error && typeof error === 'object' && 'code' in error && (error as { code?: string }).code === 'ERR_CANCELED'),
  getUnread: vi.fn(async () => ({ kind: 'staff', count: 0, mine: 2, all: 3, total: 5 })),
  disconnectChat: vi.fn(async () => {}),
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

vi.mock('@/utils/compressChatPhoto', async () => {
  const actual = await vi.importActual<typeof import('@/utils/compressChatPhoto')>('@/utils/compressChatPhoto');
  return {
    ...actual,
    compressChatPhoto: vi.fn(async (file: File) => ({ file, compressed: false })),
  };
});

vi.mock('@/utils/convertHeicToJpeg', async () => {
  const actual = await vi.importActual<typeof import('@/utils/convertHeicToJpeg')>('@/utils/convertHeicToJpeg');
  return {
    ...actual,
    convertHeicToJpeg: vi.fn(async (file: File) => {
      const name = file.name.replace(/\.(heic|heif)$/i, '') || 'photo';
      return new File([new Uint8Array([0xff, 0xd8, 0xff])], `${name}.jpg`, { type: 'image/jpeg' });
    }),
  };
});

vi.mock('@/api/chatAttachment', () => {
  class ChatUploadError extends Error {
    retry: boolean;
    canceled: boolean;

    constructor(message: string, retry = false, canceled = false) {
      super(message);
      this.name = 'ChatUploadError';
      this.retry = retry;
      this.canceled = canceled;
    }
  }
  return {
    ChatUploadError,
    uploadChatAttachment: vi.fn(),
    deleteChatAttachment: vi.fn(async () => {}),
    getMediaFileStatuses: vi.fn(async () => []),
  };
});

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
    attachments: [],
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
  Object.defineProperty(window, 'innerWidth', {
    configurable: true,
    writable: true,
    value: wide ? 1440 : 390,
  });
}

async function typeAndSend(text: string) {
  const field = await screen.findByPlaceholderText('Введите сообщение...');
  fireEvent.change(field, { target: { value: text } });
  fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
}

beforeEach(() => {
  listeners.splice(0, listeners.length);
  resetComposerDraftsForTests();
  vi.clearAllMocks();
  vi.mocked(compressChatPhoto).mockReset();
  vi.mocked(compressChatPhoto).mockImplementation(async (file: File) => ({ file, compressed: false }));
  vi.mocked(convertHeicToJpeg).mockReset();
  vi.mocked(convertHeicToJpeg).mockImplementation(async (file: File) => {
    const name = file.name.replace(/\.(heic|heif)$/i, '') || 'photo';
    return new File([new Uint8Array([0xff, 0xd8, 0xff])], `${name}.jpg`, { type: 'image/jpeg' });
  });
  vi.mocked(uploadChatAttachment).mockReset();
  vi.mocked(deleteChatAttachment).mockReset();
  vi.mocked(deleteChatAttachment).mockResolvedValue(undefined);
  vi.mocked(getMediaFileStatuses).mockReset();
  vi.mocked(getMediaFileStatuses).mockResolvedValue([]);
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
    expect(await screen.findByLabelText('отправляется')).toBeInTheDocument();

    await act(async () => {
      resolveSend?.(saved({ clientMessageId: vi.mocked(sendMyMessage).mock.calls[0][0].clientMessageId, text: 'Жду' }, 1));
    });
    expect(await screen.findByLabelText('отправлено')).toBeInTheDocument();

    emit('onRead', 'conv-1', 'agency', 1);
    expect(await screen.findByLabelText('прочитано')).toBeInTheDocument();
    expect(screen.getByLabelText('прочитано')).toHaveAttribute('title', 'Прочитано агентством');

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
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('tab', { name: /Общие/ }));
    expect(await screen.findByText('Менеджер: Тест Менеджер')).toBeInTheDocument();
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'all')).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    await waitFor(() =>
      expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'all' && call[1] === 'next-1')).toBe(true),
    );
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

    await waitFor(() => {
      emit('onPresence', 'agency', true, null);
      expect(screen.getByText('в сети')).toBeInTheDocument();
    });

    vi.mocked(sendMyMessage).mockImplementation(async (body) => {
      vi.mocked(getMyConversation).mockResolvedValue(details({ id: 'conv-born', exists: true }));
      return { ...saved(body, 1), conversationId: 'conv-born' };
    });
    await typeAndSend('Первое');
    await waitFor(() => expect(joinConversation).toHaveBeenCalledWith('conv-born'));
    expect(sendMyMessage).toHaveBeenCalled();
  });

  it('5. переход к заявке и карточка заявки открывают тот же диалог', async () => {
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
          attachments: [],
          createdAt: '2026-04-02T10:00:00Z',
          delivery: 'sent',
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-04-01T12:00:00Z' }],
      }),
    });
    expect(await screen.findByRole('button', { name: 'Перейти к заявке' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Все сообщения' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Без заявки' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Заявка/ })).toHaveAttribute('href', '/dashboard/bookings/booking-1');

    vi.mocked(getMyConversation).mockResolvedValue(details());
    const { unmount } = render(
      <MemoryRouter initialEntries={['/dashboard/bookings/booking-1']}>
        <BookingThread bookingId={bookingId} clientId="client-1" viewer={clientViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Сообщения по этой заявке')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Весь диалог' })).toHaveAttribute(
      'href',
      '/dashboard/messages?booking=booking-1',
    );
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
      '/manager/messages?chat=conv-1&booking=booking-1',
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
              attachments: [],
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
            attachments: [],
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
            attachments: [],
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
            attachments: [],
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
          attachments: [],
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
          attachments: [],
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
          attachments: [],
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
              attachments: [],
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
            attachments: [],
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

  it('смена вкладки открывает первую строку нового списка', async () => {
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
            createdAt: '2026-04-01T12:00:00Z',
          },
        ],
      }),
    );
    render(
      <MemoryRouter initialEntries={['/manager/messages']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );

    expect(await screen.findByRole('button', { name: 'Перейти к заявке' })).toBeInTheDocument();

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
    expect(screen.queryByRole('button', { name: 'Все сообщения' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Без заявки' })).not.toBeInTheDocument();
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

    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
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
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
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
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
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
    expect(await within(screen.getByLabelText('Список чатов')).findByRole('button', { name: /Общий клиент/ })).toBeInTheDocument();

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
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Вторая страница/ })).toBeInTheDocument();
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
        attachments: [],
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
        attachments: [],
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
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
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
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Свежий клиент/ })).toBeInTheDocument();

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
    expect(within(screen.getByLabelText('Список чатов')).queryByRole('button', { name: /Чужой клиент/ })).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    await waitFor(() =>
      expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'mine' && call[1] === 'page-fresh')).toBe(true),
    );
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
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Показать ещё' }));
    expect(await screen.findByRole('button', { name: 'Повторить' })).toBeInTheDocument();
    expect(within(screen.getByLabelText('Список чатов')).queryByRole('button', { name: /Вторая страница/ })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Вторая страница/ })).toBeInTheDocument();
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
        attachments: [],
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
          attachments: [],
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
          attachments: [],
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
        attachments: [],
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
              attachments: [],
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
            attachments: [],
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
      attachments: [],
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

  it('ТК-29 полный диалог не фильтрует карточку, карточка заявки по-прежнему фильтрует', async () => {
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
      attachments: [],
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
    const fullDialog = renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-01T12:00:00Z' }],
      }),
    });
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    expect(screen.getByText('2 дня')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Все сообщения' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Без заявки' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Перейти к заявке' })).toBeInTheDocument();
    for (const call of vi.mocked(getConversationMessages).mock.calls) {
      expect(call[1]?.bookingId).toBeUndefined();
      expect(call[1]?.withoutBooking).toBeUndefined();
    }
    fullDialog.unmount();

    vi.mocked(getMyConversation).mockResolvedValue(
      details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-01T12:00:00Z' }],
      }),
    );
    const { unmount } = render(
      <MemoryRouter>
        <BookingThread bookingId={bookingId} clientId="client-1" viewer={clientViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Сообщения по этой заявке')).toBeInTheDocument();
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ bookingId })),
    );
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
      attachments: [],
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

function threadMessage(patch: Partial<ThreadMessage> & Pick<ThreadMessage, 'id' | 'seq' | 'text'>): ThreadMessage {
  return {
    conversationId: 'conv-1',
    clientMessageId: null,
    bookingId: null,
    senderId: 'manager-1',
    senderName: 'Тест Менеджер',
    senderRole: 'manager',
    kind: 'Human',
    attachments: [],
    createdAt: '2026-04-02T10:00:00Z',
    delivery: 'sent',
    ...patch,
  };
}

function createdCard(bookingId: string, seq: number, id = `card-${bookingId}`): ThreadMessage {
  return threadMessage({
    id,
    seq,
    text: 'Создана заявка: Анталья',
    bookingId,
    senderId: '00000000-0000-0000-0000-000000000001',
    senderName: 'Турагентство',
    senderRole: 'system',
    kind: 'System',
    createdAt: '2026-03-02T09:00:00.000Z',
    event: {
      type: 'BookingCreated',
      data: { tourTitle: 'Анталья', durationDays: 7, createdAt: '2026-03-02T09:00:00.000Z' },
    },
  });
}

function expectUnfilteredFeed() {
  const calls = vi.mocked(getConversationMessages).mock.calls;
  expect(calls.length).toBeGreaterThan(0);
  for (const call of calls) {
    expect(call[1]?.bookingId).toBeUndefined();
    expect(call[1]?.withoutBooking).toBeUndefined();
  }
}

function BookingParam() {
  const [params] = useSearchParams();
  return <span data-testid="booking-param">{params.get('booking') ?? ''}</span>;
}

describe('переход к заявке', () => {
  const scrollIntoView = vi.fn();

  beforeEach(() => {
    scrollIntoView.mockReset();
    Element.prototype.scrollIntoView = scrollIntoView;
  });

  it('1. клиент, менеджер и администратор видят полную ленту без полосы фильтра', async () => {
    const message = threadMessage({ id: 'hello', seq: 3, text: 'Вся переписка' });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [message],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.mocked(getMyConversation).mockResolvedValue(details({ clientReadSeq: 0 }));
    const client = render(
      <MemoryRouter>
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Вся переписка')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Все сообщения' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Без заявки' })).not.toBeInTheDocument();
    expectUnfilteredFeed();
    await waitFor(() => expect(markConversationRead).toHaveBeenCalledWith('conv-1', 3));
    client.unmount();

    signIn('manager');
    vi.mocked(getConversationMessages).mockClear();
    vi.mocked(listConversations).mockResolvedValue({
      items: [
        {
          id: 'conv-1',
          clientId: 'client-1',
          clientName: 'Тест Клиент',
          lastMessageText: 'Вся переписка',
          lastMessageAt: '2026-04-03T10:00:00Z',
          unreadCount: 0,
          managerId: 'manager-1',
          managerName: 'Тест Менеджер',
        },
      ],
      nextCursor: null,
    });
    vi.mocked(getConversation).mockResolvedValue(details({ clientName: 'Тест Клиент', agencyReadSeq: 0 }));
    const manager = render(
      <MemoryRouter>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Вся переписка')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Все сообщения' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Без заявки' })).not.toBeInTheDocument();
    await waitFor(() => expect(getConversationMessages).toHaveBeenCalled());
    expectUnfilteredFeed();
    manager.unmount();

    useAuthStore.setState({
      user: {
        id: 'admin-1',
        email: '',
        firstName: 'Тест',
        lastName: 'Администратор',
        phone: '',
        role: 'admin',
        createdAt: '2026-01-01T00:00:00Z',
      },
      isAuthenticated: true,
      isLoading: false,
    });
    vi.mocked(getConversationMessages).mockClear();
    vi.mocked(getUnread).mockResolvedValue({ kind: 'staff', count: 0, mine: 0, all: 0, total: 0 });
    render(
      <MemoryRouter>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Вся переписка')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Все сообщения' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Без заявки' })).not.toBeInTheDocument();
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'all')).toBe(true);
    await waitFor(() => expect(getConversationMessages).toHaveBeenCalled());
    expectUnfilteredFeed();
  });

  it('2. список показывает заявки нового сверху, без заявок его нет', async () => {
    vi.mocked(getConversationMessages).mockResolvedValue({ messages: [], hasMoreBefore: false, hasMoreAfter: false });
    const withBookings = renderPane({
      details: details({
        bookings: [
          { id: 'old', status: 'New', assignedManagerId: null, createdAt: '2026-03-01T12:00:00Z' },
          { id: 'new', status: 'InProgress', assignedManagerId: null, createdAt: '2026-04-02T12:00:00Z' },
        ],
      }),
    });
    fireEvent.click(await screen.findByRole('button', { name: 'Перейти к заявке' }));
    const options = screen.getAllByRole('option');
    expect(options).toHaveLength(2);
    expect(options[0]).toHaveTextContent('2 апреля 2026');
    expect(options[0]).toHaveTextContent('В работе');
    expect(options[1]).toHaveTextContent('1 марта 2026');
    expect(options[1]).toHaveTextContent('Новая');
    expect(screen.getByRole('listbox', { name: 'Заявки клиента' })).toBeInTheDocument();
    withBookings.unmount();

    renderPane();
    expect(screen.queryByRole('button', { name: 'Перейти к заявке' })).not.toBeInTheDocument();
  });

  it('3. загруженная карточка прокручивается и подсвечивается без фильтра', async () => {
    const bookingId = 'booking-live';
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [createdCard(bookingId, 4), threadMessage({ id: 'later', seq: 5, text: 'После карточки' })],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'Confirmed', assignedManagerId: null, createdAt: '2026-03-02T12:00:00Z' }],
      }),
    });
    expect(await screen.findByText('После карточки')).toBeInTheDocument();
    const callsBefore = vi.mocked(getConversationMessages).mock.calls.length;
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    fireEvent.click(screen.getByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /2 марта 2026/ }));
    await act(async () => {
      await Promise.resolve();
      await Promise.resolve();
    });
    const card = screen.getByTestId('booking-event-card');
    expect(card.parentElement).toHaveAttribute('data-highlighted', 'true');
    expect(scrollIntoView).toHaveBeenCalled();
    const target = scrollIntoView.mock.instances.find(
      (node) => node instanceof Element && node.getAttribute('data-message-id') === 'card-booking-live',
    );
    expect(target).toBeTruthy();
    expect(vi.mocked(getConversationMessages).mock.calls.length).toBe(callsBefore);
    expectUnfilteredFeed();

    act(() => {
      vi.advanceTimersByTime(2499);
    });
    expect(card.parentElement).toHaveAttribute('data-highlighted', 'true');
    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(card.parentElement).not.toHaveAttribute('data-highlighted');
    vi.useRealTimers();
  });

  it('4. карточка выше ленты догружается страницами, позиция не прыгает', async () => {
    const bookingId = 'booking-old';
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.beforeSeq === 10) {
        return {
          messages: [threadMessage({ id: 'mid', seq: 6, text: 'Середина' })],
          hasMoreBefore: true,
          hasMoreAfter: false,
        };
      }
      if (query?.beforeSeq === 6) {
        return {
          messages: [createdCard(bookingId, 2)],
          hasMoreBefore: false,
          hasMoreAfter: false,
        };
      }
      return {
        messages: [threadMessage({ id: 'tail', seq: 10, text: 'Хвост' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      };
    });
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-02-01T12:00:00Z' }],
      }),
    });
    expect(await screen.findByText('Хвост')).toBeInTheDocument();
    const list = screen.getByTestId('chat-message-list');
    let top = 40;
    Object.defineProperty(list, 'scrollTop', {
      configurable: true,
      get: () => top,
      set: (value: number) => {
        top = value;
      },
    });
    Object.defineProperty(list, 'clientHeight', { configurable: true, get: () => 120 });
    Object.defineProperty(list, 'scrollHeight', {
      configurable: true,
      get: () => 200 + list.querySelectorAll('[data-message-id]').length * 100,
    });

    fireEvent.click(screen.getByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /1 февраля 2026/ }));
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    expect(screen.getByText('Середина')).toBeInTheDocument();
    expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ beforeSeq: 10 }));
    expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ beforeSeq: 6 }));
    expect(screen.getByTestId('booking-event-card').parentElement).toHaveAttribute('data-highlighted', 'true');
    expect(top).toBe(240);
    expect(
      scrollIntoView.mock.instances.some(
        (node) => node instanceof Element && node.getAttribute('data-message-id') === 'card-booking-old',
      ),
    ).toBe(true);
  });

  it('5. без карточки переход к самому раннему сообщению заявки', async () => {
    const bookingId = 'booking-plain';
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.beforeSeq != null) {
        return {
          messages: [threadMessage({ id: 'first-booking', seq: 2, text: 'Первое по заявке', bookingId })],
          hasMoreBefore: false,
          hasMoreAfter: false,
        };
      }
      return {
        messages: [threadMessage({ id: 'later-booking', seq: 8, text: 'Позже по заявке', bookingId })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      };
    });
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'Closed', assignedManagerId: null, createdAt: '2026-01-15T12:00:00Z' }],
      }),
    });
    expect(await screen.findByText('Позже по заявке')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /15 января 2026/ }));
    expect(await screen.findByText('Первое по заявке')).toBeInTheDocument();
    const early = screen.getByText('Первое по заявке').closest('[data-highlighted]');
    const late = screen.getByText('Позже по заявке').closest('[data-highlighted]');
    expect(early).toHaveAttribute('data-highlighted', 'true');
    expect(late).toBeNull();
    expect(
      scrollIntoView.mock.instances.some(
        (node) => node instanceof Element && node.getAttribute('data-message-id') === 'first-booking',
      ),
    ).toBe(true);
  });

  it('6. без карточки и сообщений диалог остаётся на месте', async () => {
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [threadMessage({ id: 'stay', seq: 3, text: 'Обычное сообщение' })],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    renderPane({
      details: details({
        bookings: [{ id: 'missing', status: 'Cancelled', assignedManagerId: null, createdAt: '2026-01-20T12:00:00Z' }],
      }),
    });
    expect(await screen.findByText('Обычное сообщение')).toBeInTheDocument();
    const list = screen.getByTestId('chat-message-list');
    let top = 40;
    Object.defineProperty(list, 'scrollTop', {
      configurable: true,
      get: () => top,
      set: (value: number) => {
        top = value;
      },
    });
    scrollIntoView.mockClear();
    fireEvent.click(screen.getByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /20 января 2026/ }));
    expect(await screen.findByRole('status')).toHaveTextContent('Начало этой заявки в переписке не найдено');
    expect(top).toBe(40);
    expect(scrollIntoView).not.toHaveBeenCalled();
    expect(screen.getByText('Обычное сообщение')).toBeInTheDocument();
  });

  it('7. после перехода новые сообщения, догон, «Раньше» и статусы без дублей', async () => {
    const bookingId = 'booking-tail';
    const card = createdCard(bookingId, 2);
    const unread = threadMessage({ id: 'unread', seq: 4, text: 'Непрочитанное' });
    const fresh = threadMessage({ id: 'fresh-tail', seq: 6, text: 'Свежее после перехода' });
    const caught = threadMessage({ id: 'caught-tail', seq: 7, text: 'Догон после перехода' });
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.beforeSeq != null) {
        return {
          messages: [threadMessage({ id: 'older-tail', seq: 1, text: 'Ещё раньше', createdAt: '2026-03-01T10:00:00Z' })],
          hasMoreBefore: false,
          hasMoreAfter: false,
        };
      }
      if (query?.afterSeq != null) {
        return { messages: [fresh, caught], hasMoreBefore: false, hasMoreAfter: false };
      }
      return { messages: [card, unread], hasMoreBefore: true, hasMoreAfter: false };
    });
    renderPane({
      details: details({
        clientReadSeq: 0,
        bookings: [{ id: bookingId, status: 'New', assignedManagerId: null, createdAt: '2026-03-02T12:00:00Z' }],
      }),
    });
    expect(await screen.findByText('Новые сообщения')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /2 марта 2026/ }));
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    expect(screen.getByText('Новые сообщения')).toBeInTheDocument();

    act(() => emit('onMessage', 'conv-1', fresh));
    act(() => emit('onMessage', 'conv-1', fresh));
    expect(screen.getAllByText('Свежее после перехода')).toHaveLength(1);

    act(() => emit('onReconnected'));
    expect(await screen.findByText('Догон после перехода')).toBeInTheDocument();
    expect(screen.getAllByText('Свежее после перехода')).toHaveLength(1);
    expect(screen.getAllByText('Догон после перехода')).toHaveLength(1);
    expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ afterSeq: 6 }));

    fireEvent.click(screen.getByRole('button', { name: 'Раньше' }));
    expect(await screen.findByText('Ещё раньше')).toBeInTheDocument();
    expect(screen.getAllByText('Ещё раньше')).toHaveLength(1);

    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved({ ...body, bookingId: null }, 8));
    await typeAndSend('После перехода');
    expect(await screen.findByLabelText('отправлено')).toBeInTheDocument();
    expect(screen.getAllByText('После перехода')).toHaveLength(1);
  });

  it('8. «Весь диалог» открывает полный диалог, прокрученный к заявке', async () => {
    const bookingId = 'booking-link';
    vi.mocked(getMyConversation).mockResolvedValue(
      details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-02T12:00:00Z' }],
      }),
    );
    vi.mocked(getClientConversation).mockResolvedValue(
      details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-02T12:00:00Z' }],
      }),
    );
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [createdCard(bookingId, 2)],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });

    const clientCard = render(
      <MemoryRouter initialEntries={['/dashboard/bookings/booking-link']}>
        <BookingThread bookingId={bookingId} clientId="client-1" viewer={clientViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Сообщения по этой заявке')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Весь диалог' })).toHaveAttribute(
      'href',
      '/dashboard/messages?booking=booking-link',
    );
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ bookingId })),
    );
    clientCard.unmount();

    signIn('manager');
    const managerCard = render(
      <MemoryRouter initialEntries={['/manager/bookings/booking-link']}>
        <BookingThread bookingId={bookingId} clientId="client-1" viewer={managerViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByRole('link', { name: 'Весь диалог' })).toHaveAttribute(
      'href',
      '/manager/messages?chat=conv-1&booking=booking-link',
    );
    managerCard.unmount();

    const adminCard = render(
      <MemoryRouter initialEntries={['/admin/bookings/booking-link']}>
        <BookingThread
          bookingId={bookingId}
          clientId="client-1"
          viewer={{ id: 'admin-1', name: 'Тест Админ', role: 'admin' }}
        />
      </MemoryRouter>,
    );
    expect(await screen.findByRole('link', { name: 'Весь диалог' })).toHaveAttribute(
      'href',
      '/admin/messages?chat=conv-1&booking=booking-link',
    );
    adminCard.unmount();

    signIn('client');
    vi.mocked(getConversationMessages).mockClear();
    scrollIntoView.mockClear();
    render(
      <MemoryRouter initialEntries={[`/dashboard/messages?booking=${bookingId}`]}>
        <BookingParam />
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByTestId('booking-event-card').parentElement).toHaveAttribute('data-highlighted', 'true'));
    expectUnfilteredFeed();
    await waitFor(() => expect(screen.getByTestId('booking-param')).toHaveTextContent(''));
    expect(
      scrollIntoView.mock.instances.some(
        (node) => node instanceof Element && node.getAttribute('data-message-id') === 'card-booking-link',
      ),
    ).toBe(true);
  });

  it('9. на телефоне список под шапкой и переход такой же', async () => {
    setWide(false);
    const bookingId = 'booking-phone';
    vi.mocked(getMyConversation).mockResolvedValue(
      details({
        bookings: [{ id: bookingId, status: 'ProposalSent', assignedManagerId: null, createdAt: '2026-04-02T09:00:00Z' }],
      }),
    );
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [createdCard(bookingId, 2, 'card-phone')],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    render(
      <MemoryRouter>
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );
    fireEvent.click(await screen.findByRole('button', { name: /Тест Менеджер/ }));
    const jump = await screen.findByRole('button', { name: 'Перейти к заявке' });
    expect(jump).not.toHaveTextContent('Перейти к заявке');
    fireEvent.click(jump);
    const list = screen.getByRole('listbox', { name: 'Заявки клиента' });
    expect(list.className).toContain('top-full');
    const option = screen.getByRole('option', { name: /2 апреля 2026/ });
    expect(option).toHaveClass('min-h-11', 'flex');
    expect(option).toHaveTextContent('Предложение отправлено');
    fireEvent.click(option);
    expect(await screen.findByTestId('booking-event-card')).toBeInTheDocument();
    await waitFor(() =>
      expect(screen.getByTestId('booking-event-card').parentElement).toHaveAttribute('data-highlighted', 'true'),
    );
    expect(
      scrollIntoView.mock.instances.some(
        (node) => node instanceof Element && node.getAttribute('data-message-id') === 'card-phone',
      ),
    ).toBe(true);
  });

  it('выбор во время первой загрузки ждёт ленту и не сообщает, что начало не найдено', async () => {
    const bookingId = 'booking-wait';
    let release: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void = () => {};
    vi.mocked(getConversationMessages).mockImplementation(
      () =>
        new Promise((resolve) => {
          release = resolve;
        }),
    );
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'New', assignedManagerId: null, createdAt: '2026-03-02T12:00:00Z' }],
      }),
    });
    fireEvent.click(await screen.findByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /2 марта 2026/ }));
    expect(screen.queryByText('Начало этой заявки в переписке не найдено')).not.toBeInTheDocument();
    await act(async () => {
      release({
        messages: [createdCard(bookingId, 2), threadMessage({ id: 'after', seq: 3, text: 'Уже в диалоге' })],
        hasMoreBefore: false,
        hasMoreAfter: false,
      });
    });
    expect(await screen.findByText('Уже в диалоге')).toBeInTheDocument();
    await waitFor(() =>
      expect(screen.getByTestId('booking-event-card').parentElement).toHaveAttribute('data-highlighted', 'true'),
    );
    expect(screen.queryByText('Начало этой заявки в переписке не найдено')).not.toBeInTheDocument();
  });

  it('ошибка догрузки старой страницы не выдаёт загруженное сообщение за начало заявки', async () => {
    const bookingId = 'booking-gap';
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.beforeSeq != null) throw new Error('сеть');
      return {
        messages: [threadMessage({ id: 'later', seq: 8, text: 'Позже заявки', bookingId })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      };
    });
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-04-02T12:00:00Z' }],
      }),
    });
    expect(await screen.findByText('Позже заявки')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /2 апреля 2026/ }));
    expect(await screen.findByText('Начало этой заявки в переписке не найдено')).toBeInTheDocument();
    expect(screen.queryByRole('article')).not.toHaveAttribute('data-highlighted');
    expect(document.querySelector('[data-highlighted="true"]')).toBeNull();
  });

  it('ошибка загрузки на телефоне с параметром заявки остаётся в списке', async () => {
    setWide(false);
    vi.mocked(getMyConversation).mockRejectedValue(new Error('сеть'));
    render(
      <MemoryRouter initialEntries={['/dashboard/messages?booking=booking-1']}>
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Не удалось загрузить сообщения')).toBeInTheDocument();
    expect(screen.queryByText('Выберите диалог')).not.toBeInTheDocument();
  });

  it('другой чат не наследует параметр заявки', async () => {
    signIn('manager');
    vi.mocked(listConversations).mockResolvedValue({
      items: [
        {
          id: 'conv-1',
          clientId: 'client-1',
          clientName: 'Первый Клиент',
          lastMessageText: 'Первый',
          lastMessageAt: '2026-04-03T10:00:00Z',
          unreadCount: 0,
          managerId: 'manager-1',
          managerName: 'Тест Менеджер',
        },
        {
          id: 'conv-2',
          clientId: 'client-2',
          clientName: 'Второй Клиент',
          lastMessageText: 'Второй',
          lastMessageAt: '2026-04-02T10:00:00Z',
          unreadCount: 0,
          managerId: 'manager-1',
          managerName: 'Тест Менеджер',
        },
      ],
      nextCursor: null,
    });
    vi.mocked(getConversation).mockImplementation(async (id) =>
      details({ id, clientName: id === 'conv-1' ? 'Первый Клиент' : 'Второй Клиент' }),
    );
    render(
      <MemoryRouter initialEntries={['/manager/messages?chat=conv-1&booking=booking-1']}>
        <BookingParam />
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    const chats = await screen.findByLabelText('Список чатов');
    expect(await within(chats).findByRole('button', { name: /Второй Клиент/ })).toBeInTheDocument();
    fireEvent.click(within(chats).getByRole('button', { name: /Первый Клиент/ }));
    expect(screen.getByTestId('booking-param')).toHaveTextContent('booking-1');
    fireEvent.click(within(chats).getByRole('button', { name: /Второй Клиент/ }));
    await waitFor(() => expect(screen.getByTestId('booking-param')).toHaveTextContent(''));
  });

  it('«Раньше» и переход делят одну страницу и находят карточку', async () => {
    const pending: Array<(page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void> = [];
    const readyId = 'booking-ready';
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.beforeSeq == null) {
        return {
          messages: [threadMessage({ id: 'tail', seq: 20, text: 'Хвост ленты' })],
          hasMoreBefore: true,
          hasMoreAfter: false,
        };
      }
      return new Promise((resolve) => pending.push(resolve));
    });
    renderPane({
      details: details({
        bookings: [{ id: readyId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-01T12:00:00Z' }],
      }),
    });
    expect(await screen.findByText('Хвост ленты')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Раньше' }));
    await waitFor(() => expect(pending).toHaveLength(1));
    fireEvent.click(screen.getByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /1 марта 2026/ }));
    await act(async () => {
      await Promise.resolve();
    });
    expect(pending).toHaveLength(1);
    await act(async () => {
      pending[0]({
        messages: [createdCard(readyId, 5)],
        hasMoreBefore: false,
        hasMoreAfter: false,
      });
    });
    await waitFor(() =>
      expect(screen.getByTestId('booking-event-card').parentElement).toHaveAttribute('data-highlighted', 'true'),
    );
    expect(screen.queryByText('Начало этой заявки в переписке не найдено')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Загрузка…' })).not.toBeInTheDocument();
  });
});

const MAX_BYTES = 25 * 1024 * 1024;

function fileOf(name: string, size: number, type = 'text/plain'): File {
  const file = new File([new Uint8Array([1])], name, { type });
  Object.defineProperty(file, 'size', { value: size });
  return file;
}

function fileInput(): HTMLInputElement {
  const input = document.querySelector('input[data-attach="file"]');
  if (!(input instanceof HTMLInputElement)) throw new Error('нет поля файла');
  return input;
}

function expectDirectFilePicker() {
  const inputs = document.querySelectorAll('input[type="file"]');
  expect(inputs).toHaveLength(1);
  const input = fileInput();
  expect(input.multiple).toBe(true);
  expect(input.accept).toBe('');
  expect(document.querySelector('input[data-attach="photo"]')).toBeNull();
  expect(screen.queryByRole('menu', { name: 'Тип вложения' })).not.toBeInTheDocument();
  expect(screen.queryByRole('dialog', { name: 'Прикрепить' })).not.toBeInTheDocument();
  expect(screen.queryByRole('menuitem', { name: 'Фото / Галерея' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Галерея' })).not.toBeInTheDocument();
}

function dragFiles(target: Element, type: 'dragEnter' | 'drop', files: File[]) {
  fireEvent[type](target, { dataTransfer: { types: ['Files'], files } });
}

function pasteClipboard(
  target: Element,
  payload: { files?: File[]; text?: string; html?: string; rtf?: string; itemsOnly?: boolean },
) {
  const files = payload.files ?? [];
  const items = [
    ...(payload.text
      ? [{ kind: 'string' as const, type: 'text/plain', getAsFile: () => null }]
      : []),
    ...files.map((file) => ({
      kind: 'file' as const,
      type: file.type,
      getAsFile: () => file,
    })),
  ];
  return fireEvent.paste(target, {
    clipboardData: {
      files: payload.itemsOnly ? [] : files,
      items,
      types: [
        ...(files.length > 0 ? ['Files'] : []),
        ...(payload.text ? ['text/plain'] : []),
        ...(payload.html ? ['text/html'] : []),
        ...(payload.rtf ? ['text/rtf'] : []),
      ],
      getData: (type: string) => {
        if (type === 'text/plain' || type === 'text') return payload.text ?? '';
        if (type === 'text/html') return payload.html ?? '';
        if (type === 'text/rtf') return payload.rtf ?? '';
        return '';
      },
    },
  });
}

function domRect(top: number, bottom: number): DOMRect {
  return {
    x: 0,
    y: top,
    top,
    bottom,
    left: 0,
    right: 120,
    width: 120,
    height: Math.max(0, bottom - top),
    toJSON() {
      return {};
    },
  } as DOMRect;
}

describe('файлы в переписке', () => {
  it('скрепка сразу открывает выбор файла без меню типа вложения', async () => {
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const click = vi.spyOn(fileInput(), 'click').mockImplementation(() => {});
    fireEvent.click(screen.getByRole('button', { name: 'Прикрепить файл' }));
    expect(click).toHaveBeenCalledTimes(1);
    expectDirectFilePicker();
    click.mockRestore();
  });

  it('на телефоне скрепка сразу открывает выбор файла, после выбора открывается предпросмотр', async () => {
    Object.defineProperty(URL, 'createObjectURL', {
      configurable: true,
      writable: true,
      value: vi.fn(() => 'blob:chat-phone-preview'),
    });
    Object.defineProperty(URL, 'revokeObjectURL', {
      configurable: true,
      writable: true,
      value: vi.fn(),
    });
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-phone',
      fileName: 'море.jpg',
      contentType: 'image/jpeg',
      sizeBytes: 12,
    });
    setWide(false);
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const click = vi.spyOn(fileInput(), 'click').mockImplementation(() => {});
    fireEvent.click(screen.getByRole('button', { name: 'Прикрепить файл' }));
    expect(click).toHaveBeenCalledTimes(1);
    expectDirectFilePicker();
    click.mockRestore();

    await userEvent.upload(fileInput(), fileOf('море.jpg', 12, 'image/jpeg'));
    expect(await screen.findByRole('dialog', { name: 'Предпросмотр вложений' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Параметры отправки' })).toBeInTheDocument();
    expect(screen.getByLabelText('Подпись')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Параметры отправки' }));
    expect(screen.getByRole('menuitemradio', { name: 'Сжатое фото' })).toHaveAttribute('aria-checked', 'true');
    expect(screen.getByRole('menuitemradio', { name: 'Без сжатия' })).toBeInTheDocument();
  });

  it('отклоняет пустой файл и файл больше 25 МБ до загрузки', async () => {
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), [
      fileOf('пустой.txt', 0),
      fileOf('большой.mov', MAX_BYTES + 1, 'video/quicktime'),
    ]);

    expect(await screen.findByText('Пустой файл.')).toBeInTheDocument();
    expect(screen.getByText('Файл больше 25 МБ.')).toBeInTheDocument();
    expect(uploadChatAttachment).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeDisabled();
  });

  it('показывает загрузку, ошибку сервиса и повтор без нового сообщения', async () => {
    vi.mocked(uploadChatAttachment)
      .mockRejectedValueOnce(new ChatUploadError('Сервис файлов недоступен. Попробуйте ещё раз.', true))
      .mockResolvedValueOnce({ id: 'up-1', fileName: 'заметка.txt', contentType: 'text/plain', sizeBytes: 4 });
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), fileOf('заметка.txt', 4));

    expect(await screen.findByText('Сервис файлов недоступен. Попробуйте ещё раз.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Повторить загрузку заметка.txt' }));
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
    expect(uploadChatAttachment).toHaveBeenCalledTimes(2);
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[1]).toMatchObject({ clientId: null });
  });

  it('лимит файлов за час объясняется и даёт кнопку повтора без автоповтора', async () => {
    vi.mocked(uploadChatAttachment).mockRejectedValue(
      new ChatUploadError('Слишком много файлов за час. Попробуйте позже.', true),
    );
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), fileOf('ещё.txt', 4));

    expect(await screen.findByText('Слишком много файлов за час. Попробуйте позже.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Повторить загрузку ещё.txt' })).toBeInTheDocument();
    expect(uploadChatAttachment).toHaveBeenCalledTimes(1);
  });

  it('отправляет подпись и файлы одним сообщением и повторяет ту же отправку', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-1',
      fileName: 'заметка.txt',
      contentType: 'text/plain',
      sizeBytes: 4,
    });
    let release: (message: ThreadMessage) => void = () => {};
    vi.mocked(sendMyMessage).mockImplementation(
      (body) =>
        new Promise<ThreadMessage>((resolve) => {
          release = () =>
            resolve({
              ...saved(body, 1),
              attachments: (body.attachmentIds ?? []).map((id) => ({
                mediaId: id,
                fileName: 'заметка.txt',
                sizeBytes: 4,
                contentType: 'text/plain',
                kind: 'file' as const,
                scanStatus: 'pending' as const,
              })),
            });
        }),
    );
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), fileOf('заметка.txt', 4));
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'Подпись' } });
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeEnabled();
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    expect(await screen.findByLabelText('отправляется')).toBeInTheDocument();
    expect(screen.getByText('заметка.txt')).toBeInTheDocument();
    expect(screen.getByText('Подпись')).toBeInTheDocument();
    expect(vi.mocked(sendMyMessage).mock.calls.at(-1)?.[0]).toMatchObject({
      text: 'Подпись',
      attachmentIds: ['up-1'],
    });
    await act(async () => {
      release(saved({ clientMessageId: 'x', text: 'Подпись' }, 1));
    });
    expect(await screen.findByLabelText('отправлено')).toBeInTheDocument();
  });

  it('повтор неудачной отправки сохраняет файлы и clientMessageId', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-2',
      fileName: 'один.txt',
      contentType: 'text/plain',
      sizeBytes: 3,
    });
    vi.mocked(sendMyMessage).mockRejectedValueOnce(new Error('network'));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), fileOf('один.txt', 3));
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    expect(await screen.findByText('не отправлено')).toBeInTheDocument();
    expect(screen.getByText('один.txt')).toBeInTheDocument();
    const failed = vi.mocked(sendMyMessage).mock.calls.at(-1)?.[0];
    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 2));
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    await waitFor(() =>
      expect(vi.mocked(sendMyMessage).mock.calls.at(-1)?.[0]).toMatchObject({
        clientMessageId: failed?.clientMessageId,
        attachmentIds: ['up-2'],
        text: '',
      }),
    );
    expect(vi.mocked(sendMyMessage).mock.calls.map((call) => call[0].clientMessageId).filter((id) => id === failed?.clientMessageId)).toHaveLength(2);
  });

  it('больше 10 файлов уходят несколькими сообщениями по 10 с подписью только у первого', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `up-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    let seq = 0;
    vi.mocked(sendMyMessage).mockImplementation(async (body) => {
      seq += 1;
      return saved(body, seq);
    });
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`файл-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    expect(screen.queryByText(/Лишние не добавлены/)).not.toBeInTheDocument();
    expect(screen.queryByText('В одном сообщении не больше 10 файлов.')).not.toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'Пачка' } });
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    const first = vi.mocked(sendMyMessage).mock.calls[0]?.[0];
    const second = vi.mocked(sendMyMessage).mock.calls[1]?.[0];
    expect(first).toMatchObject({
      text: 'Пачка',
      attachmentIds: ['up-1', 'up-2', 'up-3', 'up-4', 'up-5', 'up-6', 'up-7', 'up-8', 'up-9', 'up-10'],
    });
    expect(first?.bookingId ?? null).toBeNull();
    expect(second).toMatchObject({
      text: '',
      attachmentIds: ['up-11'],
    });
    expect(second?.bookingId ?? null).toBeNull();
    expect(first?.clientMessageId).not.toBe(second?.clientMessageId);
  });

  it('сбой второго сообщения пачки не повторяет первое и возвращает остаток в черновик', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `up-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(sendMyMessage)
      .mockImplementationOnce(async (body) => saved(body, 1))
      .mockRejectedValueOnce(new Error('сеть'));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const picked = Array.from({ length: 21 }, (_, index) => fileOf(`файл-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(21);
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    expect(vi.mocked(sendMyMessage).mock.calls[0]?.[0].attachmentIds).toHaveLength(10);
    expect(vi.mocked(sendMyMessage).mock.calls[1]?.[0].attachmentIds).toEqual([
      'up-11',
      'up-12',
      'up-13',
      'up-14',
      'up-15',
      'up-16',
      'up-17',
      'up-18',
      'up-19',
      'up-20',
    ]);
    expect(screen.queryByText('не отправлено')).not.toBeInTheDocument();
    expect(await screen.findByText('файл-11.txt')).toBeInTheDocument();
    expect(screen.getByText('файл-21.txt')).toBeInTheDocument();
    expect(screen.getAllByText(/готов к отправке/)).toHaveLength(11);
    expect(screen.getByText('Не удалось отправить все файлы. Отправьте ещё раз.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeEnabled();
    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 3));
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(4));
    expect(vi.mocked(sendMyMessage).mock.calls[2]?.[0].attachmentIds).toEqual([
      'up-11',
      'up-12',
      'up-13',
      'up-14',
      'up-15',
      'up-16',
      'up-17',
      'up-18',
      'up-19',
      'up-20',
    ]);
    expect(vi.mocked(sendMyMessage).mock.calls[3]?.[0].attachmentIds).toEqual(['up-21']);
    expect(vi.mocked(sendMyMessage).mock.calls[2]?.[0].clientMessageId).toBe(
      vi.mocked(sendMyMessage).mock.calls[1]?.[0].clientMessageId,
    );
  });

  it('эхо сохранённого сообщения пачки не возвращает уже доставленные файлы в черновик', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `echo-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(sendMyMessage)
      .mockImplementationOnce(async (body) => saved(body, 1))
      .mockImplementationOnce(async (body) => {
        emit('onMessage', 'conv-1', saved(body, 2));
        throw new Error('сеть');
      });
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`эхо-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    expect(screen.queryByText('Не удалось отправить все файлы. Отправьте ещё раз.')).not.toBeInTheDocument();
    expect(screen.queryByText('эхо-11.txt')).not.toBeInTheDocument();
    expect(screen.queryByText(/готов к отправке/)).not.toBeInTheDocument();
  });

  it('правка черновика после сбоя пачки не повторяет старый clientMessageId', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `edit-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(sendMyMessage)
      .mockImplementationOnce(async (body) => saved(body, 1))
      .mockRejectedValueOnce(new Error('сеть'));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`правка-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    expect(await screen.findByText('правка-11.txt')).toBeInTheDocument();
    const failedId = vi.mocked(sendMyMessage).mock.calls[1]?.[0].clientMessageId;
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'Новая подпись' } });
    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 2));
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(3));
    expect(vi.mocked(sendMyMessage).mock.calls[2]?.[0]).toMatchObject({
      text: 'Новая подпись',
      attachmentIds: ['edit-11'],
    });
    expect(vi.mocked(sendMyMessage).mock.calls[2]?.[0].clientMessageId).not.toBe(failedId);
  });

  it('повтор пачки не прячет уже сохранённое сообщение после эха', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `hide-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(sendMyMessage)
      .mockImplementationOnce(async (body) => saved(body, 1))
      .mockRejectedValueOnce(new Error('сеть'));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`эхо-повтор-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    expect(await screen.findByText('эхо-повтор-11.txt')).toBeInTheDocument();
    const failed = vi.mocked(sendMyMessage).mock.calls[1]?.[0];
    await act(async () => {
      emit('onMessage', 'conv-1', {
        ...saved({ clientMessageId: failed?.clientMessageId ?? '', text: '' }, 2),
        attachments: [
          {
            mediaId: 'hide-11',
            fileName: 'эхо-повтор-11.txt',
            sizeBytes: 4,
            contentType: 'text/plain',
            kind: 'file',
            scanStatus: 'pending',
          },
        ],
      });
    });
    expect(await screen.findByText('эхо-повтор-11.txt')).toBeInTheDocument();
    expect(screen.getAllByText('эхо-повтор-11.txt')).toHaveLength(1);
    expect(screen.queryByText(/готов к отправке/)).not.toBeInTheDocument();
    expect(sendMyMessage).toHaveBeenCalledTimes(2);
    expect(screen.queryByText('не отправлено')).not.toBeInTheDocument();
    expect(screen.queryByText('Не удалось отправить все файлы. Отправьте ещё раз.')).not.toBeInTheDocument();
  });

  it('готовые файлы уходят при ошибке 429, а неудавшиеся остаются с повтором', async () => {
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      if (file.name === 'лимит.txt') {
        throw new ChatUploadError('Слишком много файлов за час. Попробуйте позже.', true);
      }
      return {
        id: `up-${file.name}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 1));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), [fileOf('готов.txt', 4), fileOf('лимит.txt', 4)]);
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
    expect(await screen.findByText('Слишком много файлов за час. Попробуйте позже.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Повторить загрузку лимит.txt' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeEnabled();
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() =>
      expect(vi.mocked(sendMyMessage).mock.calls.at(-1)?.[0]).toMatchObject({
        attachmentIds: ['up-готов.txt'],
      }),
    );
    expect(screen.getByText('лимит.txt')).toBeInTheDocument();
    expect(screen.getByText('Слишком много файлов за час. Попробуйте позже.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Повторить загрузку лимит.txt' })).toBeInTheDocument();
    expect(screen.queryByText('готов.txt')).not.toBeInTheDocument();
  });

  it('сообщение из одних файлов уходит без текста', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-1',
      fileName: 'только.pdf',
      contentType: 'application/pdf',
      sizeBytes: 9,
    });
    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 1));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), fileOf('только.pdf', 9, 'application/pdf'));
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeEnabled();
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() =>
      expect(vi.mocked(sendMyMessage).mock.calls.at(-1)?.[0]).toMatchObject({
        text: '',
        attachmentIds: ['up-1'],
      }),
    );
  });

  it('убирает готовый файл и просит удалить его, ошибка удаления не видна', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-1',
      fileName: 'договор.pdf',
      contentType: 'application/pdf',
      sizeBytes: 9,
    });
    vi.mocked(deleteChatAttachment).mockRejectedValue(new Error('нет'));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), fileOf('договор.pdf', 9, 'application/pdf'));
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Убрать договор.pdf' }));
    expect(screen.queryByText('договор.pdf')).not.toBeInTheDocument();
    expect(deleteChatAttachment).toHaveBeenCalledWith('up-1');
    expect(screen.queryByText('нет')).not.toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('убирает строку и обрывает ещё идущую загрузку', async () => {
    const signals: AbortSignal[] = [];
    const pending: Array<(error: ChatUploadError) => void> = [];
    vi.mocked(uploadChatAttachment).mockImplementation((_file, options) => {
      if (options?.signal) signals.push(options.signal);
      return new Promise((_resolve, reject) => {
        pending.push(reject);
      });
    });
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), [
      fileOf('черновик.txt', 4),
      fileOf('второй.txt', 4),
      fileOf('третий.txt', 4),
      fileOf('очередь.txt', 4),
    ]);
    expect(await screen.findAllByRole('progressbar')).toHaveLength(3);
    expect(screen.getByLabelText('Ожидает загрузки очередь.txt')).toBeInTheDocument();
    expect(screen.queryByRole('progressbar', { name: 'Загрузка очередь.txt' })).not.toBeInTheDocument();
    expect(uploadChatAttachment).toHaveBeenCalledTimes(3);
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeDisabled();

    await act(async () => {
      pending[0]?.(new ChatUploadError('Сервис файлов недоступен. Попробуйте ещё раз.', true));
    });
    expect(await screen.findByText('Сервис файлов недоступен. Попробуйте ещё раз.')).toBeInTheDocument();
    expect(uploadChatAttachment).toHaveBeenCalledTimes(4);
    expect(screen.queryByLabelText('Ожидает загрузки очередь.txt')).not.toBeInTheDocument();
    expect(screen.getByRole('progressbar', { name: 'Загрузка очередь.txt' })).toBeInTheDocument();

    await userEvent.upload(fileInput(), fileOf('ещё-очередь.txt', 4));
    expect(await screen.findByLabelText('Ожидает загрузки ещё-очередь.txt')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Убрать ещё-очередь.txt' }));
    expect(screen.queryByText('ещё-очередь.txt')).not.toBeInTheDocument();
    expect(uploadChatAttachment).toHaveBeenCalledTimes(4);
    expect(deleteChatAttachment).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Убрать второй.txt' }));
    expect(screen.queryByText('второй.txt')).not.toBeInTheDocument();
    expect(signals[1]?.aborted).toBe(true);
    expect(deleteChatAttachment).not.toHaveBeenCalled();
  });

  it('на компьютере подсвечивает перетаскивание и принимает файлы, на телефоне нет', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-1',
      fileName: 'с-диска.txt',
      contentType: 'text/plain',
      sizeBytes: 4,
    });
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    dragFiles(field, 'dragEnter', []);
    expect(screen.getByText('Отпустите файлы, чтобы прикрепить')).toBeInTheDocument();
    dragFiles(field, 'drop', [fileOf('с-диска.txt', 4)]);
    expect(await screen.findByText('с-диска.txt')).toBeInTheDocument();

    setWide(false);
    renderPane();
    const narrow = await screen.findAllByLabelText('Сообщение');
    dragFiles(narrow[1], 'dragEnter', [fileOf('мимо.txt', 4)]);
    dragFiles(narrow[1], 'drop', [fileOf('мимо.txt', 4)]);
    expect(screen.queryByText('Отпустите файлы, чтобы прикрепить')).not.toBeInTheDocument();
    expect(screen.queryByText('мимо.txt')).not.toBeInTheDocument();
  });

  it('черновик с файлом возвращается при смене диалога', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-1',
      fileName: 'черновик.txt',
      contentType: 'text/plain',
      sizeBytes: 4,
    });
    const view = renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'Не отправлено' } });
    await userEvent.upload(fileInput(), fileOf('черновик.txt', 4));
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();

    view.rerender(
      <MemoryRouter>
        <ConversationPane
          key="conv-2"
          details={details({ id: 'conv-2', clientId: 'client-2', clientName: 'Второй' })}
          viewer={clientViewer}
          filter={{ kind: 'all' }}
          emptyTitle="Пусто"
          emptyText="Напишите."
          send={(input) => sendMyMessage(input)}
          now={NOW}
          timeZone="UTC"
        />
      </MemoryRouter>,
    );
    expect(await screen.findByLabelText('Сообщение')).toHaveValue('');
    expect(screen.queryByText('черновик.txt')).not.toBeInTheDocument();

    view.rerender(
      <MemoryRouter>
        <ConversationPane
          key="conv-1"
          details={details()}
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
    expect(await screen.findByLabelText('Сообщение')).toHaveValue('Не отправлено');
    expect(screen.getByText('черновик.txt')).toBeInTheDocument();
  });

  it('менеджер передаёт clientId и шлёт файл из карточки заявки', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-9',
      fileName: 'ваучер.pdf',
      contentType: 'application/pdf',
      sizeBytes: 8,
    });
    vi.mocked(getClientConversation).mockResolvedValue(details());
    vi.mocked(sendConversationMessage).mockImplementation(async (_id, body) => saved(body, 4));
    signIn('manager');
    render(
      <MemoryRouter>
        <BookingThread bookingId="booking-1" clientId="client-1" viewer={managerViewer} />
      </MemoryRouter>,
    );
    await screen.findByText('Сообщения по этой заявке');
    await userEvent.upload(fileInput(), fileOf('ваучер.pdf', 8, 'application/pdf'));
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
    await waitFor(() =>
      expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[1]).toMatchObject({ clientId: 'client-1' }),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() =>
      expect(vi.mocked(sendConversationMessage).mock.calls.at(-1)?.[1]).toMatchObject({
        bookingId: 'booking-1',
        attachmentIds: ['up-9'],
        text: '',
      }),
    );
  });

  it('пачка из карточки заявки сохраняет bookingId у каждого сообщения', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `bk-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(getClientConversation).mockResolvedValue(details());
    let seq = 3;
    vi.mocked(sendConversationMessage).mockImplementation(async (_id, body) => {
      seq += 1;
      return saved(body, seq);
    });
    signIn('manager');
    render(
      <MemoryRouter>
        <BookingThread bookingId="booking-1" clientId="client-1" viewer={managerViewer} />
      </MemoryRouter>,
    );
    await screen.findByText('Сообщения по этой заявке');
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`заявка-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'К заявке' } });
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendConversationMessage).toHaveBeenCalledTimes(2));
    expect(vi.mocked(sendConversationMessage).mock.calls[0]?.[1]).toMatchObject({
      bookingId: 'booking-1',
      text: 'К заявке',
      attachmentIds: ['bk-1', 'bk-2', 'bk-3', 'bk-4', 'bk-5', 'bk-6', 'bk-7', 'bk-8', 'bk-9', 'bk-10'],
    });
    expect(vi.mocked(sendConversationMessage).mock.calls[1]?.[1]).toMatchObject({
      bookingId: 'booking-1',
      text: '',
      attachmentIds: ['bk-11'],
    });
  });

  it('сбой второго сообщения первой пачки в карточке заявки не дублирует файлы', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `born-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(getClientConversation).mockResolvedValue(details({ id: null, exists: false }));
    vi.mocked(sendToClient)
      .mockImplementationOnce(async (_clientId, body) => {
        vi.mocked(getClientConversation).mockResolvedValue(details({ id: 'conv-born', exists: true }));
        return { ...saved(body, 1), conversationId: 'conv-born' };
      })
      .mockRejectedValueOnce(new Error('сеть'));
    signIn('manager');
    render(
      <MemoryRouter>
        <BookingThread bookingId="booking-1" clientId="client-1" viewer={managerViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Сообщения по этой заявке')).toBeInTheDocument();
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`заявка-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'К заявке' } });
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendToClient).toHaveBeenCalledTimes(2));
    expect(vi.mocked(sendToClient).mock.calls[0]?.[1]).toMatchObject({
      bookingId: 'booking-1',
      text: 'К заявке',
      attachmentIds: ['born-1', 'born-2', 'born-3', 'born-4', 'born-5', 'born-6', 'born-7', 'born-8', 'born-9', 'born-10'],
    });
    expect(vi.mocked(sendToClient).mock.calls[1]?.[1]).toMatchObject({
      bookingId: 'booking-1',
      text: '',
      attachmentIds: ['born-11'],
    });
    expect(screen.queryByText('не отправлено')).not.toBeInTheDocument();
    expect(await screen.findByText('заявка-11.txt')).toBeInTheDocument();
    expect(screen.getAllByText('заявка-11.txt')).toHaveLength(1);
    expect(screen.getByText(/готов к отправке/)).toBeInTheDocument();
    expect(screen.getByText('Не удалось отправить все файлы. Отправьте ещё раз.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeEnabled();
    vi.mocked(sendConversationMessage).mockImplementation(async (_id, body) => ({
      ...saved(body, 2),
      conversationId: 'conv-born',
    }));
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(sendConversationMessage).toHaveBeenCalledTimes(1));
    expect(vi.mocked(sendConversationMessage).mock.calls[0]?.[1]).toMatchObject({
      bookingId: 'booking-1',
      text: '',
      attachmentIds: ['born-11'],
      clientMessageId: vi.mocked(sendToClient).mock.calls[1]?.[1].clientMessageId,
    });
    expect(sendToClient).toHaveBeenCalledTimes(2);
    expect(screen.queryByText('заявка-11.txt')).not.toBeInTheDocument();
  });

  it('эхо сохранённого куска первого диалога не возвращает файлы в черновик', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `born-echo-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(getClientConversation).mockResolvedValue(details({ id: null, exists: false }));
    vi.mocked(sendToClient)
      .mockImplementationOnce(async (_clientId, body) => {
        vi.mocked(getClientConversation).mockResolvedValue(details({ id: 'conv-born', exists: true }));
        return { ...saved(body, 1), conversationId: 'conv-born' };
      })
      .mockImplementationOnce(async (_clientId, body) => {
        emit('onMessage', 'conv-born', {
          ...saved(body, 2),
          conversationId: 'conv-born',
          bookingId: 'booking-1',
          attachments: (body.attachmentIds ?? []).map((id) => ({
            mediaId: id,
            fileName: 'заявка-эхо-11.txt',
            sizeBytes: 4,
            contentType: 'text/plain',
            kind: 'file' as const,
            scanStatus: 'pending' as const,
          })),
        });
        throw new Error('сеть');
      });
    signIn('manager');
    render(
      <MemoryRouter>
        <BookingThread bookingId="booking-1" clientId="client-1" viewer={managerViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Сообщения по этой заявке')).toBeInTheDocument();
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`заявка-эхо-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendToClient).toHaveBeenCalledTimes(2));
    expect(screen.queryByText('Не удалось отправить все файлы. Отправьте ещё раз.')).not.toBeInTheDocument();
    expect(screen.queryByText(/готов к отправке/)).not.toBeInTheDocument();
    expect(await screen.findByText('заявка-эхо-11.txt')).toBeInTheDocument();
    expect(screen.getAllByText('заявка-эхо-11.txt')).toHaveLength(1);
  });

  it('запоздалое эхо первого диалога рождает переписку и снимает сохранённые файлы', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `born-late-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(getClientConversation).mockResolvedValue(details({ id: null, exists: false }));
    vi.mocked(sendToClient).mockRejectedValueOnce(new Error('сеть'));
    signIn('manager');
    render(
      <MemoryRouter>
        <BookingThread bookingId="booking-1" clientId="client-1" viewer={managerViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Сообщения по этой заявке')).toBeInTheDocument();
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`заявка-поздно-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'К заявке' } });
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendToClient).toHaveBeenCalledTimes(1));
    expect(await screen.findByText('заявка-поздно-1.txt')).toBeInTheDocument();
    expect(screen.getByLabelText('Сообщение')).toHaveValue('К заявке');
    const failed = vi.mocked(sendToClient).mock.calls[0]?.[1];
    vi.mocked(getClientConversation).mockResolvedValue(details({ id: 'conv-born', exists: true }));
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: failed?.clientMessageId ?? '', text: 'К заявке', bookingId: 'booking-1' }, 1),
          conversationId: 'conv-born',
          senderId: 'manager-1',
          senderName: 'Тест Менеджер',
          senderRole: 'manager',
          attachments: (failed?.attachmentIds ?? []).map((id, index) => ({
            mediaId: id,
            fileName: `заявка-поздно-${index + 1}.txt`,
            sizeBytes: 4,
            contentType: 'text/plain',
            kind: 'file' as const,
            scanStatus: 'pending' as const,
          })),
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    await act(async () => {
      emit('onMessage', 'conv-born', {
        ...saved({ clientMessageId: failed?.clientMessageId ?? '', text: 'К заявке', bookingId: 'booking-1' }, 1),
        conversationId: 'conv-born',
        senderId: 'manager-1',
        senderName: 'Тест Менеджер',
        senderRole: 'manager',
        attachments: (failed?.attachmentIds ?? []).map((id, index) => ({
          mediaId: id,
          fileName: `заявка-поздно-${index + 1}.txt`,
          sizeBytes: 4,
          contentType: 'text/plain',
          kind: 'file' as const,
          scanStatus: 'pending' as const,
        })),
      });
    });
    expect(await screen.findByText('заявка-поздно-11.txt')).toBeInTheDocument();
    expect(screen.getAllByText(/готов к отправке/)).toHaveLength(1);
    expect(screen.getByLabelText('Сообщение')).toHaveValue('');
    vi.mocked(sendConversationMessage).mockImplementation(async (_id, body) => ({
      ...saved(body, 2),
      conversationId: 'conv-born',
    }));
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(sendConversationMessage).toHaveBeenCalledTimes(1));
    expect(vi.mocked(sendConversationMessage).mock.calls[0]?.[1]).toMatchObject({
      bookingId: 'booking-1',
      text: '',
      attachmentIds: ['born-late-11'],
    });
    expect(sendToClient).toHaveBeenCalledTimes(1);
  });

  it('запоздалое эхо первого куска снимает восстановленную подпись', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `caption-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(sendMyMessage).mockRejectedValueOnce(new Error('сеть'));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`подпись-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'Пачка' } });
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(1));
    expect(await screen.findByText('подпись-1.txt')).toBeInTheDocument();
    expect(screen.getByLabelText('Сообщение')).toHaveValue('Пачка');
    const failed = vi.mocked(sendMyMessage).mock.calls[0]?.[0];
    await act(async () => {
      emit('onMessage', 'conv-1', {
        ...saved({ clientMessageId: failed?.clientMessageId ?? '', text: 'Пачка' }, 1),
        attachments: (failed?.attachmentIds ?? []).map((id, index) => ({
          mediaId: id,
          fileName: `подпись-${index + 1}.txt`,
          sizeBytes: 4,
          contentType: 'text/plain',
          kind: 'file' as const,
          scanStatus: 'pending' as const,
        })),
      });
    });
    expect(await screen.findByText('подпись-11.txt')).toBeInTheDocument();
    expect(screen.getAllByText(/готов к отправке/)).toHaveLength(1);
    expect(screen.getByLabelText('Сообщение')).toHaveValue('');
    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 2));
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    expect(vi.mocked(sendMyMessage).mock.calls[1]?.[0]).toMatchObject({
      text: '',
      attachmentIds: ['caption-11'],
    });
  });

  it('догон после переподключения снимает уже сохранённые файлы из черновика', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `catch-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(sendMyMessage)
      .mockImplementationOnce(async (body) => saved(body, 1))
      .mockRejectedValueOnce(new Error('сеть'));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`догон-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    expect(await screen.findByText('догон-11.txt')).toBeInTheDocument();
    const failed = vi.mocked(sendMyMessage).mock.calls[1]?.[0];
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.afterSeq != null) {
        return {
          messages: [
            {
              ...saved({ clientMessageId: failed?.clientMessageId ?? '', text: '' }, 2),
              attachments: [
                {
                  mediaId: 'catch-11',
                  fileName: 'догон-11.txt',
                  sizeBytes: 4,
                  contentType: 'text/plain',
                  kind: 'file',
                  scanStatus: 'pending',
                },
              ],
            },
          ],
          hasMoreBefore: false,
          hasMoreAfter: false,
        };
      }
      return { messages: [], hasMoreBefore: false, hasMoreAfter: false };
    });
    act(() => emit('onReconnected'));
    await waitFor(() => expect(screen.queryByText(/готов к отправке/)).not.toBeInTheDocument());
    expect(screen.getByText('догон-11.txt')).toBeInTheDocument();
    expect(screen.queryByText('Не удалось отправить все файлы. Отправьте ещё раз.')).not.toBeInTheDocument();
  });

  it('эхо вне окна ленты снимает уже сохранённые файлы из черновика', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `window-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [threadMessage({ id: 'old-window', seq: 5, text: 'старое окно' })],
      hasMoreBefore: false,
      hasMoreAfter: true,
    });
    vi.mocked(sendMyMessage)
      .mockImplementationOnce(async (body) => saved(body, 6))
      .mockRejectedValueOnce(new Error('сеть'));
    renderPane();
    expect(await screen.findByText('старое окно')).toBeInTheDocument();
    const picked = Array.from({ length: 11 }, (_, index) => fileOf(`окно-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));

    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    expect(await screen.findByText('окно-11.txt')).toBeInTheDocument();
    const failed = vi.mocked(sendMyMessage).mock.calls[1]?.[0];
    await act(async () => {
      emit('onMessage', 'conv-1', {
        ...saved({ clientMessageId: failed?.clientMessageId ?? '', text: '' }, 20),
        attachments: [
          {
            mediaId: 'window-11',
            fileName: 'окно-11.txt',
            sizeBytes: 4,
            contentType: 'text/plain',
            kind: 'file',
            scanStatus: 'pending',
          },
        ],
      });
    });
    await waitFor(() => expect(screen.queryByText(/готов к отправке/)).not.toBeInTheDocument());
    expect(screen.queryByText('Не удалось отправить все файлы. Отправьте ещё раз.')).not.toBeInTheDocument();
  });

  it('первое сообщение из карточки заявки переносит неотправленный файл', async () => {
    vi.mocked(uploadChatAttachment).mockRejectedValue(
      new ChatUploadError('Сервис файлов недоступен. Попробуйте ещё раз.', true),
    );
    vi.mocked(getClientConversation).mockResolvedValue(details({ id: null, exists: false }));
    signIn('manager');
    render(
      <MemoryRouter>
        <BookingThread bookingId="booking-1" clientId="client-1" viewer={managerViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Сообщения по этой заявке')).toBeInTheDocument();
    await userEvent.upload(fileInput(), fileOf('черновик.txt', 4));
    expect(await screen.findByText(/Сервис файлов недоступен/)).toBeInTheDocument();
    vi.mocked(sendToClient).mockImplementation(async (_clientId, body) => {
      vi.mocked(getClientConversation).mockResolvedValue(details({ id: 'conv-born', exists: true }));
      return { ...saved(body, 1), conversationId: 'conv-born' };
    });
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'Первое' } });
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(sendToClient).toHaveBeenCalled());
    expect(screen.getByText('черновик.txt')).toBeInTheDocument();
    expect(screen.getByText(/Сервис файлов недоступен/)).toBeInTheDocument();
  });

  it('живое сообщение с файлом выглядит так же, как сообщение из ленты', async () => {
    const attachment = {
      mediaId: 'live-1',
      fileName: 'Отель.jpg',
      sizeBytes: 2400,
      contentType: 'image/jpeg',
      kind: 'image' as const,
      scanStatus: 'pending' as const,
    };
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [{ ...saved({ clientMessageId: 'feed', text: 'из ленты' }, 1), attachments: [attachment] }],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    renderPane();
    expect(await screen.findByText('Отель.jpg')).toBeInTheDocument();
    expect(screen.getByText(/Проверяется/)).toBeInTheDocument();

    await act(async () => {
      emit('onMessage', 'conv-1', {
        ...saved({ clientMessageId: 'live', text: '' }, 2),
        senderId: 'manager-1',
        senderRole: 'manager',
        attachments: [{ ...attachment, mediaId: 'live-2', fileName: 'Схема.pdf', kind: 'file', contentType: 'application/pdf' }],
      });
    });
    expect(await screen.findByText('Схема.pdf')).toBeInTheDocument();
    expect(screen.getAllByText(/Проверяется/)).toHaveLength(2);
  });

  it('опрашивает видимые вложения и останавливается, когда проверять нечего', async () => {
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia) return domRect(10, 40);
      if (this.dataset.testid === 'chat-message-list') return domRect(0, 400);
      return domRect(0, 0);
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: 'a', text: 'документы' }, 1),
          attachments: [
            {
              mediaId: 'media-1',
              fileName: 'Договор.pdf',
              sizeBytes: 2048,
              contentType: 'application/pdf',
              kind: 'file',
              scanStatus: 'pending',
            },
            {
              mediaId: 'media-2',
              fileName: 'Памятка.docx',
              sizeBytes: 1024,
              contentType: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
              kind: 'file',
              scanStatus: 'pending',
            },
          ],
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.mocked(getMediaFileStatuses).mockResolvedValue([
      { id: 'media-1', scanStatus: 'clean' },
      { id: 'media-2', scanStatus: 'blocked' },
    ]);
    vi.useFakeTimers();
    try {
    renderPane();
    await act(async () => {
      await Promise.resolve();
    });
    expect(screen.getByText('Договор.pdf')).toBeInTheDocument();
    await act(async () => {
      await vi.advanceTimersByTimeAsync(3000);
    });
    expect(getMediaFileStatuses).toHaveBeenCalledTimes(1);
    expect(vi.mocked(getMediaFileStatuses).mock.calls[0]?.[0]).toEqual(['media-1', 'media-2']);
    expect(screen.getByText('Проверен')).toBeInTheDocument();
    expect(screen.getByText(/Заблокирован/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Скачать Договор.pdf' })).toHaveAttribute('href', '/api/v1/media/media-1');
    expect(screen.queryByRole('link', { name: /Скачать/ })).toBe(screen.getByRole('link', { name: 'Скачать Договор.pdf' }));
    const calls = vi.mocked(getMediaFileStatuses).mock.calls.length;
    await act(async () => {
      await vi.advanceTimersByTimeAsync(3000);
    });
    expect(vi.mocked(getMediaFileStatuses).mock.calls.length).toBe(calls);
    } finally {
      vi.useRealTimers();
      rects.mockRestore();
    }
  });

  it('не спрашивает статус у вложения вне видимой части и после ухода', async () => {
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia) return domRect(500, 540);
      if (this.dataset.testid === 'chat-message-list') return domRect(0, 100);
      return domRect(0, 0);
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: 'a', text: 'выше' }, 1),
          attachments: [
            {
              mediaId: 'media-off',
              fileName: 'Архив.zip',
              sizeBytes: 30,
              contentType: 'application/zip',
              kind: 'file',
              scanStatus: 'pending',
            },
          ],
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.useFakeTimers();
    try {
      const view = renderPane();
      await act(async () => {
        await Promise.resolve();
      });
      expect(screen.getByText('Архив.zip')).toBeInTheDocument();
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(getMediaFileStatuses).not.toHaveBeenCalled();
      view.unmount();
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(getMediaFileStatuses).not.toHaveBeenCalled();
    } finally {
      vi.useRealTimers();
      rects.mockRestore();
    }
  });

  it('пустой статус при отказе Media опрашивается и не выглядит как удалённый файл', async () => {
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia) return domRect(10, 40);
      if (this.dataset.testid === 'chat-message-list') return domRect(0, 400);
      return domRect(0, 0);
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: 'empty', text: 'снимок' }, 1),
          attachments: [
            {
              mediaId: 'media-empty',
              fileName: 'Живое.jpg',
              sizeBytes: 80,
              contentType: 'image/jpeg',
              kind: 'image',
              scanStatus: 'unknown',
            },
          ],
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.mocked(getMediaFileStatuses).mockResolvedValue([{ id: 'media-empty', scanStatus: 'clean' }]);
    vi.useFakeTimers();
    try {
      renderPane();
      await act(async () => {
        await Promise.resolve();
      });
      expect(screen.getByText('Статус неизвестен')).toBeInTheDocument();
      expect(screen.queryByText('Файл недоступен')).not.toBeInTheDocument();
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(getMediaFileStatuses).toHaveBeenCalled();
      expect(screen.getByRole('button', { name: 'Открыть фото Живое.jpg' })).toBeInTheDocument();
    } finally {
      vi.useRealTimers();
      rects.mockRestore();
    }
  });

  it('повтор неизвестного статуса не останавливает последующую проверку', async () => {
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia) return domRect(10, 40);
      if (this.dataset.testid === 'chat-message-list') return domRect(0, 400);
      return domRect(0, 0);
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: 'unknown-retry', text: 'файл' }, 1),
          attachments: [
            {
              mediaId: 'media-unknown',
              fileName: 'Живой.pdf',
              sizeBytes: 20,
              contentType: 'application/pdf',
              kind: 'file',
              scanStatus: 'unknown',
            },
          ],
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.mocked(getMediaFileStatuses).mockResolvedValue([{ id: 'media-unknown', scanStatus: 'unknown' }]);
    vi.useFakeTimers();
    try {
      renderPane();
      await act(async () => {
        await Promise.resolve();
      });
      expect(screen.getByText('Статус неизвестен')).toBeInTheDocument();
      fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
      await act(async () => {
        await Promise.resolve();
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(120000);
      });
      vi.mocked(getMediaFileStatuses).mockResolvedValue([{ id: 'media-unknown', scanStatus: 'pending' }]);
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(screen.getByText(/Проверяется/)).toBeInTheDocument();
      expect(screen.queryByText('Проверка затянулась')).not.toBeInTheDocument();
    } finally {
      vi.useRealTimers();
      rects.mockRestore();
    }
  });

  it('ответ статуса применяется, даже если набор проверяемых файлов успел измениться', async () => {
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia) return domRect(10, 40);
      if (this.dataset.testid === 'chat-message-list') return domRect(0, 400);
      return domRect(0, 0);
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: 'keep', text: 'файл' }, 1),
          attachments: [
            {
              mediaId: 'media-keep',
              fileName: 'Первый.pdf',
              sizeBytes: 20,
              contentType: 'application/pdf',
              kind: 'file',
              scanStatus: 'pending',
            },
          ],
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    let release: ((value: { id: string; scanStatus: 'clean' }[]) => void) | undefined;
    vi.mocked(getMediaFileStatuses).mockImplementation(
      () =>
        new Promise((resolve) => {
          release = resolve;
        }),
    );
    vi.useFakeTimers();
    try {
      renderPane();
      await act(async () => {
        await Promise.resolve();
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(getMediaFileStatuses).toHaveBeenCalled();
      await act(async () => {
        emit('onMessage', 'conv-1', {
          ...saved({ clientMessageId: 'later', text: '' }, 2),
          senderId: 'manager-1',
          senderRole: 'manager',
          attachments: [
            {
              mediaId: 'media-later',
              fileName: 'Второй.pdf',
              sizeBytes: 10,
              contentType: 'application/pdf',
              kind: 'file',
              scanStatus: 'pending',
            },
          ],
        });
      });
      await act(async () => {
        release?.([{ id: 'media-keep', scanStatus: 'clean' }]);
        await Promise.resolve();
      });
      expect(screen.getByRole('link', { name: 'Скачать Первый.pdf' })).toBeInTheDocument();
    } finally {
      vi.useRealTimers();
      rects.mockRestore();
    }
  });

  it('поздний ответ опроса не возвращает уже проверенный файл в проверку', async () => {
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia) return domRect(10, 40);
      if (this.dataset.testid === 'chat-message-list') return domRect(0, 400);
      return domRect(0, 0);
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: 'late', text: 'файл' }, 1),
          attachments: [
            {
              mediaId: 'media-late',
              fileName: 'Поздний.pdf',
              sizeBytes: 20,
              contentType: 'application/pdf',
              kind: 'file',
              scanStatus: 'pending',
            },
          ],
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    let release: ((value: { id: string; scanStatus: 'pending' }[]) => void) | undefined;
    vi.mocked(getMediaFileStatuses)
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            release = resolve;
          }),
      )
      .mockResolvedValue([{ id: 'media-late', scanStatus: 'clean' }]);
    vi.useFakeTimers();
    try {
      renderPane();
      await act(async () => {
        await Promise.resolve();
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(getMediaFileStatuses).toHaveBeenCalledTimes(1);
      await act(async () => {
        await vi.advanceTimersByTimeAsync(120000);
      });
      fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
      await act(async () => {
        await Promise.resolve();
      });
      expect(screen.getByRole('link', { name: 'Скачать Поздний.pdf' })).toBeInTheDocument();
      await act(async () => {
        release?.([{ id: 'media-late', scanStatus: 'pending' }]);
        await Promise.resolve();
      });
      expect(screen.getByRole('link', { name: 'Скачать Поздний.pdf' })).toBeInTheDocument();
      expect(screen.queryByText(/Проверяется/)).not.toBeInTheDocument();
    } finally {
      vi.useRealTimers();
      rects.mockRestore();
    }
  });

  it('ответ повтора и запоздалый опрос в одном кадре не возвращают файл в проверку', async () => {
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia) return domRect(10, 40);
      if (this.dataset.testid === 'chat-message-list') return domRect(0, 400);
      return domRect(0, 0);
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: 'same-frame', text: 'файл' }, 1),
          attachments: [
            {
              mediaId: 'media-same-frame',
              fileName: 'Кадр.pdf',
              sizeBytes: 20,
              contentType: 'application/pdf',
              kind: 'file',
              scanStatus: 'pending',
            },
          ],
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    let release: ((value: { id: string; scanStatus: 'pending' }[]) => void) | undefined;
    vi.mocked(getMediaFileStatuses)
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            release = resolve;
          }),
      )
      .mockResolvedValue([{ id: 'media-same-frame', scanStatus: 'clean' }]);
    vi.useFakeTimers();
    try {
      renderPane();
      await act(async () => {
        await Promise.resolve();
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(getMediaFileStatuses).toHaveBeenCalledTimes(1);
      await act(async () => {
        await vi.advanceTimersByTimeAsync(120000);
      });
      fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
      await act(async () => {
        release?.([{ id: 'media-same-frame', scanStatus: 'pending' }]);
        await Promise.resolve();
        await Promise.resolve();
      });
      expect(screen.getByRole('link', { name: 'Скачать Кадр.pdf' })).toBeInTheDocument();
      expect(screen.queryByText(/Проверяется/)).not.toBeInTheDocument();
    } finally {
      vi.useRealTimers();
      rects.mockRestore();
    }
  });

  it('эхо с pending после проверки не глушит следующий опрос статуса', async () => {
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia) return domRect(10, 40);
      if (this.dataset.testid === 'chat-message-list') return domRect(0, 400);
      return domRect(0, 0);
    });
    const pendingFile = {
      ...saved({ clientMessageId: 'echo-scan', text: 'файл' }, 1),
      attachments: [
        {
          mediaId: 'media-echo-scan',
          fileName: 'Эхо.pdf',
          sizeBytes: 20,
          contentType: 'application/pdf',
          kind: 'file' as const,
          scanStatus: 'pending' as const,
        },
      ],
    };
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [pendingFile],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    let release: ((value: { id: string; scanStatus: 'clean' }[]) => void) | undefined;
    vi.mocked(getMediaFileStatuses)
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            release = resolve;
          }),
      )
      .mockResolvedValue([{ id: 'media-echo-scan', scanStatus: 'clean' }]);
    vi.useFakeTimers();
    try {
      renderPane();
      await act(async () => {
        await Promise.resolve();
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(getMediaFileStatuses).toHaveBeenCalledTimes(1);
      await act(async () => {
        release?.([{ id: 'media-echo-scan', scanStatus: 'clean' }]);
        await Promise.resolve();
        emit('onMessage', 'conv-1', pendingFile);
      });
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(screen.getByRole('link', { name: 'Скачать Эхо.pdf' })).toBeInTheDocument();
      expect(screen.queryByText(/Проверяется/)).not.toBeInTheDocument();
    } finally {
      vi.useRealTimers();
      rects.mockRestore();
    }
  });

  it('недоступное вложение не опрашивается и не крутит индикатор', async () => {
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: 'gone', text: 'снимок' }, 1),
          attachments: [
            {
              mediaId: 'media-gone',
              fileName: 'Старое.jpg',
              sizeBytes: 80,
              contentType: 'image/jpeg',
              kind: 'image',
              scanStatus: 'unavailable',
            },
          ],
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.useFakeTimers();
    try {
      renderPane();
      await act(async () => {
        await Promise.resolve();
      });
      expect(screen.getByText('Файл недоступен')).toBeInTheDocument();
      expect(screen.queryByText(/Проверяется/)).not.toBeInTheDocument();
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(getMediaFileStatuses).not.toHaveBeenCalled();
    } finally {
      vi.useRealTimers();
    }
  });

  it('после двух минут проверки показывает затянувшееся состояние и по повтору снова спрашивает статус', async () => {
    const rects = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockImplementation(function rectOf(this: HTMLElement) {
      if (this.dataset.pendingMedia) return domRect(10, 40);
      if (this.dataset.testid === 'chat-message-list') return domRect(0, 400);
      return domRect(0, 0);
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          ...saved({ clientMessageId: 'slow', text: 'файл' }, 1),
          attachments: [
            {
              mediaId: 'media-slow',
              fileName: 'Долгий.pdf',
              sizeBytes: 20,
              contentType: 'application/pdf',
              kind: 'file',
              scanStatus: 'pending',
            },
          ],
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.mocked(getMediaFileStatuses).mockResolvedValue([{ id: 'media-slow', scanStatus: 'pending' }]);
    vi.useFakeTimers();
    try {
      renderPane();
      await act(async () => {
        await Promise.resolve();
      });
      expect(screen.getByText(/Проверяется/)).toBeInTheDocument();
      await act(async () => {
        await vi.advanceTimersByTimeAsync(120000);
      });
      expect(screen.getByText('Проверка затянулась')).toBeInTheDocument();
      expect(screen.queryByText(/Проверяется/)).not.toBeInTheDocument();
      const calls = vi.mocked(getMediaFileStatuses).mock.calls.length;
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3000);
      });
      expect(vi.mocked(getMediaFileStatuses).mock.calls.length).toBe(calls);
      fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
      await act(async () => {
        await Promise.resolve();
      });
      expect(vi.mocked(getMediaFileStatuses).mock.calls.length).toBeGreaterThan(calls);
    } finally {
      vi.useRealTimers();
      rects.mockRestore();
    }
  });

  it('первое сообщение переносит неотправленный файл в новый диалог', async () => {
    vi.mocked(uploadChatAttachment).mockRejectedValue(
      new ChatUploadError('Сервис файлов недоступен. Попробуйте ещё раз.', true),
    );
    render(
      <MemoryRouter>
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );
    expect(await screen.findByText(/Напишите в турагентство/)).toBeInTheDocument();
    await userEvent.upload(fileInput(), fileOf('черновик.txt', 4));
    expect(await screen.findByText(/Сервис файлов недоступен/)).toBeInTheDocument();
    vi.mocked(sendMyMessage).mockImplementation(async (body) => {
      vi.mocked(getMyConversation).mockResolvedValue(details({ id: 'conv-born', exists: true }));
      return { ...saved(body, 1), conversationId: 'conv-born' };
    });
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'Первое' } });
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(joinConversation).toHaveBeenCalledWith('conv-born'));
    expect(screen.getByText('черновик.txt')).toBeInTheDocument();
    expect(screen.getByText(/Сервис файлов недоступен/)).toBeInTheDocument();
  });

  it('черновик остаётся, если диалог появился раньше ответа отправки', async () => {
    vi.mocked(uploadChatAttachment).mockRejectedValue(
      new ChatUploadError('Сервис файлов недоступен. Попробуйте ещё раз.', true),
    );
    let finish: (error: Error) => void = () => {};
    vi.mocked(sendMyMessage).mockImplementation(
      () =>
        new Promise((_resolve, reject) => {
          finish = reject;
        }),
    );
    render(
      <MemoryRouter>
        <MessagesSection audience="client" />
      </MemoryRouter>,
    );
    expect(await screen.findByText(/Напишите в турагентство/)).toBeInTheDocument();
    await userEvent.upload(fileInput(), fileOf('черновик.txt', 4));
    expect(await screen.findByText(/Сервис файлов недоступен/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'Первое' } });
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    fireEvent.change(screen.getByLabelText('Сообщение'), { target: { value: 'ещё в поле' } });
    vi.mocked(getMyConversation).mockResolvedValue(details({ id: 'conv-born', exists: true }));
    act(() => {
      emit('onConversation', 'conv-born');
    });
    await waitFor(() => expect(joinConversation).toHaveBeenCalledWith('conv-born'));
    expect(screen.getByLabelText('Сообщение')).toHaveValue('ещё в поле');
    expect(screen.getByText('черновик.txt')).toBeInTheDocument();
    finish(new Error('сеть'));
    await act(async () => {
      await Promise.resolve();
    });
    expect(screen.getByLabelText('Сообщение')).toHaveValue('ещё в поле');
    expect(screen.getByText('черновик.txt')).toBeInTheDocument();
  });

  it('конец сессии стирает несохранённый текст', async () => {
    renderPane();
    const field = await screen.findByPlaceholderText('Введите сообщение...');
    fireEvent.change(field, { target: { value: 'не отправлено' } });
    act(() => {
      useAuthStore.getState().markSessionExpired();
    });
    expect(screen.getByLabelText('Сообщение')).toHaveValue('');
  });

  it('поиск по списку фильтрует вкладку и открывает диалог с тем же запросом', async () => {
    signIn('manager');
    vi.mocked(getConversation).mockImplementation(async (id) => details({ id, clientName: 'Анна Тур' }));
    vi.mocked(listConversations).mockImplementation(async (_tab, _cursor, q) => ({
      items: q
        ? [
            {
              id: 'conv-found',
              clientId: 'client-2',
              clientName: 'Анна Тур',
              lastMessageText: 'последнее',
              lastMessageAt: '2026-04-03T10:00:00Z',
              unreadCount: 0,
              managerId: 'manager-1',
              managerName: 'Тест Менеджер',
            },
          ]
        : [
            {
              id: 'conv-found',
              clientId: 'client-2',
              clientName: 'Анна Тур',
              lastMessageText: 'последнее',
              lastMessageAt: '2026-04-03T10:00:00Z',
              unreadCount: 0,
              managerId: 'manager-1',
              managerName: 'Тест Менеджер',
            },
            {
              id: 'conv-other',
              clientId: 'client-3',
              clientName: 'Другой клиент',
              lastMessageText: 'привет',
              lastMessageAt: '2026-04-03T09:00:00Z',
              unreadCount: 0,
              managerId: 'manager-1',
              managerName: 'Тест Менеджер',
            },
          ],
      nextCursor: null,
    }));
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          id: 'm-tour',
          conversationId: 'conv-found',
          seq: 4,
          clientMessageId: null,
          bookingId: null,
          senderId: 'client-2',
          senderName: 'Анна Тур',
          senderRole: 'client',
          text: 'Хотим тур в мае',
          kind: 'Human',
          attachments: [],
          createdAt: '2026-04-03T10:00:00Z',
          delivery: 'sent',
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [4], total: 1 });

    render(
      <MemoryRouter initialEntries={['/manager/messages']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );

    const chats = await screen.findByLabelText('Список чатов');
    expect(await within(chats).findByRole('button', { name: /Другой клиент/ })).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Поиск по чатам и сообщениям'), { target: { value: 'тур' } });
    await waitFor(() =>
      expect(vi.mocked(listConversations).mock.calls.some((call) => call[2] === 'тур')).toBe(true),
    );
    expect(await within(chats).findByRole('button', { name: /Анна Тур/ })).toBeInTheDocument();
    expect(within(chats).queryByRole('button', { name: /Другой клиент/ })).not.toBeInTheDocument();

    fireEvent.click(within(chats).getByRole('button', { name: /Анна Тур/ }));
    expect(await screen.findByRole('textbox', { name: 'Поиск в диалоге' })).toHaveValue('тур');
    await waitFor(() => expect(searchConversation).toHaveBeenCalledWith('conv-found', 'тур', expect.anything()));
    expect(await screen.findByText('1 из 1')).toBeInTheDocument();
    expect(document.querySelector('mark')?.textContent).toBe('тур');

    fireEvent.change(screen.getByLabelText('Поиск по чатам и сообщениям'), { target: { value: 'виза' } });
    await waitFor(() =>
      expect(vi.mocked(listConversations).mock.calls.some((call) => call[2] === 'виза')).toBe(true),
    );
    expect(screen.getByRole('textbox', { name: 'Поиск в диалоге' })).toHaveValue('тур');
  });

  it('пустой поиск по списку показывает «Ничего не найдено», очистка возвращает список', async () => {
    signIn('manager');
    vi.mocked(listConversations).mockImplementation(async (_tab, _cursor, q) => ({
      items: q
        ? []
        : [
            {
              id: 'conv-1',
              clientId: 'client-1',
              clientName: 'Тест Клиент',
              lastMessageText: 'привет',
              lastMessageAt: '2026-04-03T10:00:00Z',
              unreadCount: 0,
              managerId: 'manager-1',
              managerName: 'Тест Менеджер',
            },
          ],
      nextCursor: null,
    }));
    vi.mocked(getConversation).mockResolvedValue(details());

    render(
      <MemoryRouter initialEntries={['/manager/messages']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Тест Клиент/ })).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Поиск по чатам и сообщениям'), { target: { value: 'неттакого' } });
    expect(await screen.findByText('Ничего не найдено')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Очистить поиск' }));
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Тест Клиент/ })).toBeInTheDocument();
    expect(screen.queryByText('Ничего не найдено')).not.toBeInTheDocument();
  });

  it('поиск в диалоге ходит по совпадениям, Escape закрывает и возвращает фокус', async () => {
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.aroundSeq === 1) {
        return {
          messages: [
            {
              id: 'm-old',
              conversationId: 'conv-1',
              seq: 1,
              clientMessageId: null,
              bookingId: null,
              senderId: 'manager-1',
              senderName: 'Тест Менеджер',
              senderRole: 'manager',
              text: 'старый паспорт',
              kind: 'Human',
              attachments: [],
              createdAt: '2026-04-02T10:00:00Z',
              delivery: 'sent',
            },
          ],
          hasMoreBefore: false,
          hasMoreAfter: true,
        };
      }
      return {
        messages: [
          {
            id: 'm-new',
            conversationId: 'conv-1',
            seq: 8,
            clientMessageId: null,
            bookingId: null,
            senderId: 'client-1',
            senderName: 'Тест Клиент',
            senderRole: 'client',
            text: 'новый паспорт',
            kind: 'Human',
            attachments: [
              {
                mediaId: 'file-1',
                fileName: 'паспорт.pdf',
                sizeBytes: 12,
                contentType: 'application/pdf',
                kind: 'file',
                scanStatus: 'clean',
              },
            ],
            createdAt: '2026-04-03T10:00:00Z',
            delivery: 'sent',
          },
        ],
        hasMoreBefore: true,
        hasMoreAfter: false,
      };
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1, 8], total: 2 });
    renderPane();
    await screen.findByText('новый паспорт');

    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    const field = await screen.findByRole('textbox', { name: 'Поиск в диалоге' });
    fireEvent.change(field, { target: { value: 'паспорт' } });
    expect(await screen.findByText('1 из 2')).toBeInTheDocument();
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));

    fireEvent.click(screen.getByRole('button', { name: 'Следующее совпадение' }));
    expect(await screen.findByText('2 из 2')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('паспорт.pdf'));

    fireEvent.keyDown(field, { key: 'Escape' });
    await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Поиск в диалоге' })).not.toBeInTheDocument());
    expect(screen.getByRole('button', { name: 'Поиск в диалоге' })).toHaveFocus();
    expect(document.querySelector('mark')).toBeNull();
  });

  it('поиск в карточке заявки передаёт bookingId', async () => {
    const bookingId = 'booking-1';
    vi.mocked(getMyConversation).mockResolvedValue(details());
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [
        {
          id: 'm-book',
          conversationId: 'conv-1',
          seq: 2,
          clientMessageId: null,
          bookingId,
          senderId: 'client-1',
          senderName: 'Тест Клиент',
          senderRole: 'client',
          text: 'по заявке виза',
          kind: 'Human',
          attachments: [],
          createdAt: '2026-04-03T10:00:00Z',
          delivery: 'sent',
        },
      ],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [2], total: 1 });
    render(
      <MemoryRouter>
        <BookingThread bookingId={bookingId} clientId="client-1" viewer={clientViewer} />
      </MemoryRouter>,
    );
    expect(await screen.findByText('по заявке виза')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'виза' } });
    await waitFor(() =>
      expect(searchConversation).toHaveBeenCalledWith(
        'conv-1',
        'виза',
        expect.objectContaining({ bookingId }),
      ),
    );
    expect(await screen.findByText('1 из 1')).toBeInTheDocument();
  });

  it('отправка из окна старого совпадения открывает свежую ленту без разрыва', async () => {
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.aroundSeq === 1) {
        return {
          messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
          hasMoreBefore: false,
          hasMoreAfter: true,
        };
      }
      return {
        messages: [
          threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' }),
          threadMessage({
            id: 'm-sent',
            seq: 9,
            text: 'ответ из поиска',
            senderId: 'client-1',
            senderName: 'Тест Клиент',
            senderRole: 'client',
          }),
        ],
        hasMoreBefore: true,
        hasMoreAfter: false,
      };
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 9));
    renderPane();
    expect(await screen.findByText('новый паспорт')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'паспорт' } });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));
    expect(screen.getByRole('button', { name: 'Позже' })).toBeInTheDocument();

    await typeAndSend('ответ из поиска');
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('новый паспорт'));
    expect(screen.getByTestId('chat-message-list').textContent).toContain('ответ из поиска');
    expect(screen.queryByRole('button', { name: 'Позже' })).not.toBeInTheDocument();
  });

  it('закрытие поиска отбрасывает поздний ответ aroundSeq', async () => {
    let releaseAround: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.aroundSeq === 1) {
        return new Promise((resolve) => {
          releaseAround = resolve;
        });
      }
      return Promise.resolve({
        messages: [threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane();
    expect(await screen.findByText('новый паспорт')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    const field = await screen.findByRole('textbox', { name: 'Поиск в диалоге' });
    fireEvent.change(field, { target: { value: 'паспорт' } });
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    fireEvent.keyDown(field, { key: 'Escape' });
    await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Поиск в диалоге' })).not.toBeInTheDocument());
    await act(async () => {
      releaseAround({
        messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
        hasMoreBefore: false,
        hasMoreAfter: true,
      });
    });
    expect(screen.getByTestId('chat-message-list').textContent).toContain('новый паспорт');
    expect(screen.getByTestId('chat-message-list').textContent).not.toContain('старый паспорт');
  });

  it('поздняя первая страница не подменяет окно aroundSeq', async () => {
    let releaseFirst: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.aroundSeq === 1) {
        return Promise.resolve({
          messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
          hasMoreBefore: false,
          hasMoreAfter: true,
        });
      }
      return new Promise((resolve) => {
        releaseFirst = resolve;
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane({ seedSearch: 'паспорт' });
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    await act(async () => {
      releaseFirst({
        messages: [threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));
    expect(screen.getByRole('button', { name: 'Позже' })).toBeInTheDocument();
    expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт');
    expect(screen.getByTestId('chat-message-list').textContent).not.toContain('новый паспорт');
    expect(screen.getByRole('button', { name: 'Позже' })).toBeInTheDocument();
  });

  it('поздняя страница «Позже» не сливается в новое окно поиска', async () => {
    let releaseNewer: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.aroundSeq === 1) {
        return Promise.resolve({
          messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
          hasMoreBefore: false,
          hasMoreAfter: true,
        });
      }
      if (query?.aroundSeq === 4) {
        return Promise.resolve({
          messages: [threadMessage({ id: 'm-mid', seq: 4, text: 'средний паспорт' })],
          hasMoreBefore: true,
          hasMoreAfter: true,
        });
      }
      if (query?.afterSeq === 1) {
        return new Promise((resolve) => {
          releaseNewer = resolve;
        });
      }
      return Promise.resolve({
        messages: [threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1, 4], total: 2 });
    renderPane();
    expect(await screen.findByText('новый паспорт')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'паспорт' } });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));
    fireEvent.click(screen.getByRole('button', { name: 'Позже' }));
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ afterSeq: 1 })),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Следующее совпадение' }));
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('средний паспорт'));
    await act(async () => {
      releaseNewer({
        messages: [threadMessage({ id: 'm-gap', seq: 2, text: 'пропущенный кусок' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    expect(screen.getByTestId('chat-message-list').textContent).toContain('средний паспорт');
    expect(screen.getByTestId('chat-message-list').textContent).not.toContain('пропущенный кусок');
    expect(screen.getByRole('button', { name: 'Позже' })).toBeInTheDocument();
  });

  it('правка поиска списка не открывает поиск уже открытого диалога', async () => {
    signIn('manager');
    vi.mocked(getConversation).mockResolvedValue(details());
    vi.mocked(listConversations).mockResolvedValue({
      items: [
        {
          id: 'conv-1',
          clientId: 'client-1',
          clientName: 'Тест Клиент',
          lastMessageText: 'привет',
          lastMessageAt: '2026-04-03T10:00:00Z',
          unreadCount: 0,
          managerId: 'manager-1',
          managerName: 'Тест Менеджер',
        },
      ],
      nextCursor: null,
    });
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [threadMessage({ id: 'm-hi', seq: 1, text: 'привет' })],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    render(
      <MemoryRouter initialEntries={['/manager/messages']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByRole('button', { name: 'Поиск в диалоге' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'свой' } });
    fireEvent.change(screen.getByLabelText('Поиск по чатам и сообщениям'), { target: { value: 'тур' } });
    await waitFor(() =>
      expect(vi.mocked(listConversations).mock.calls.some((call) => call[2] === 'тур')).toBe(true),
    );
    expect(screen.getByRole('textbox', { name: 'Поиск в диалоге' })).toHaveValue('свой');
  });

  it('повтор после ошибки перехода снова открывает совпадение', async () => {
    let aroundCalls = 0;
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.aroundSeq === 1) {
        aroundCalls += 1;
        if (aroundCalls === 1) throw new Error('сеть');
        return {
          messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
          hasMoreBefore: false,
          hasMoreAfter: true,
        };
      }
      return {
        messages: [threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      };
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane();
    expect(await screen.findByText('новый паспорт')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'паспорт' } });
    expect(await screen.findByRole('button', { name: 'Повторить' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));
    expect(aroundCalls).toBe(2);
  });

  it('успешный переход к следующему совпадению снимает ошибку поиска', async () => {
    vi.mocked(getConversationMessages).mockImplementation(async (_id, query) => {
      if (query?.aroundSeq === 1) throw new Error('сеть');
      if (query?.aroundSeq === 4) {
        return {
          messages: [threadMessage({ id: 'm-mid', seq: 4, text: 'средний паспорт' })],
          hasMoreBefore: true,
          hasMoreAfter: true,
        };
      }
      return {
        messages: [threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      };
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1, 4], total: 2 });
    renderPane();
    expect(await screen.findByText('новый паспорт')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'паспорт' } });
    expect(await screen.findByRole('button', { name: 'Повторить' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Следующее совпадение' }));
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('средний паспорт'));
    expect(screen.queryByRole('button', { name: 'Повторить' })).not.toBeInTheDocument();
    expect(await screen.findByText('2 из 2')).toBeInTheDocument();
  });

  it('поиск в диалоге не отменяет переход к заявке', async () => {
    const bookingId = 'booking-race';
    const settled = vi.fn();
    let releaseOlder: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    let releaseAround: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.beforeSeq != null) {
        return new Promise((resolve) => {
          releaseOlder = resolve;
        });
      }
      if (query?.aroundSeq === 1) {
        return new Promise((resolve) => {
          releaseAround = resolve;
        });
      }
      return Promise.resolve({
        messages: [threadMessage({ id: 'tail', seq: 20, text: 'Хвост ленты' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-01T12:00:00Z' }],
      }),
      jumpBookingId: bookingId,
      onJumpSettled: settled,
    });
    expect(await screen.findByText('Хвост ленты')).toBeInTheDocument();
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ beforeSeq: 20 })),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'паспорт' } });
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    await act(async () => {
      releaseOlder({
        messages: [createdCard(bookingId, 5)],
        hasMoreBefore: false,
        hasMoreAfter: false,
      });
    });
    await waitFor(() => expect(settled).toHaveBeenCalled());
    await act(async () => {
      releaseAround({
        messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
        hasMoreBefore: false,
        hasMoreAfter: true,
      });
    });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));
    expect(screen.queryByText('Начало этой заявки в переписке не найдено')).not.toBeInTheDocument();
  });

  it('ошибка aroundSeq не отбрасывает первую страницу ленты', async () => {
    let releaseFirst: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.aroundSeq === 1) return Promise.reject(new Error('сеть'));
      return new Promise((resolve) => {
        releaseFirst = resolve;
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane({ seedSearch: 'паспорт' });
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    expect(await screen.findByRole('button', { name: 'Повторить' })).toBeInTheDocument();
    await act(async () => {
      releaseFirst({
        messages: [threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('новый паспорт'));
  });

  it('правка запроса до ответа первой страницы не оставляет ленту пустой', async () => {
    let releaseFirst: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    let releaseAround: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.aroundSeq === 1) {
        return new Promise((resolve) => {
          releaseAround = resolve;
        });
      }
      return new Promise((resolve) => {
        releaseFirst = resolve;
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane({ seedSearch: 'паспорт' });
    const field = await screen.findByRole('textbox', { name: 'Поиск в диалоге' });
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    fireEvent.change(field, { target: { value: '' } });
    await act(async () => {
      releaseAround({
        messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
        hasMoreBefore: false,
        hasMoreAfter: true,
      });
      releaseFirst({
        messages: [threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('новый паспорт'));
    expect(screen.getByTestId('chat-message-list').textContent).not.toContain('старый паспорт');
  });

  it('поздний отказ первой страницы не прячет окно совпадения', async () => {
    let rejectFirst: (e: unknown) => void = () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.aroundSeq === 1) {
        return Promise.resolve({
          messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
          hasMoreBefore: false,
          hasMoreAfter: true,
        });
      }
      return new Promise((_resolve, reject) => {
        rejectFirst = reject;
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane({ seedSearch: 'паспорт' });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));
    await act(async () => {
      rejectFirst(new Error('сеть'));
    });
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(screen.queryByText('Не удалось загрузить переписку')).not.toBeInTheDocument();
    expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт');
  });

  it('окно поиска во время перехода к заявке не выдаёт заявку за ненайденную', async () => {
    const bookingId = 'booking-race';
    const settled = vi.fn();
    let releaseOlder: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void = () => {};
    let releaseAround: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void = () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.beforeSeq != null) {
        return new Promise((resolve) => {
          releaseOlder = resolve;
        });
      }
      if (query?.aroundSeq === 1) {
        return new Promise((resolve) => {
          releaseAround = resolve;
        });
      }
      return Promise.resolve({
        messages: [threadMessage({ id: 'tail', seq: 20, text: 'Хвост ленты' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-01T12:00:00Z' }],
      }),
      jumpBookingId: bookingId,
      onJumpSettled: settled,
    });
    expect(await screen.findByText('Хвост ленты')).toBeInTheDocument();
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ beforeSeq: 20 })),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'паспорт' } });
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    await act(async () => {
      releaseAround({
        messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
        hasMoreBefore: false,
        hasMoreAfter: true,
      });
    });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));
    await act(async () => {
      releaseOlder({
        messages: [createdCard(bookingId, 5)],
        hasMoreBefore: false,
        hasMoreAfter: false,
      });
    });
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(screen.queryByText('Начало этой заявки в переписке не найдено')).not.toBeInTheDocument();
    expect(settled).not.toHaveBeenCalled();
    expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт');
  });

  it('отменённый переход не снимает ошибку поиска', async () => {
    let aroundFour = 0;
    let plainLoads = 0;
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.aroundSeq === 1) {
        return Promise.resolve({
          messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
          hasMoreBefore: false,
          hasMoreAfter: true,
        });
      }
      if (query?.aroundSeq === 4) return Promise.reject(new Error('сеть'));
      if (query?.aroundSeq === 6) {
        aroundFour += 1;
        return new Promise((_resolve, reject) => {
          query.signal?.addEventListener('abort', () =>
            reject(Object.assign(new Error('отменено'), { code: 'ERR_CANCELED' })),
          );
        });
      }
      plainLoads += 1;
      const tail = threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' });
      if (plainLoads === 1) return Promise.resolve({ messages: [tail], hasMoreBefore: true, hasMoreAfter: false });
      return Promise.resolve({
        messages: [
          tail,
          threadMessage({
            id: 'm-sent',
            seq: 9,
            text: 'ответ из поиска',
            senderId: 'client-1',
            senderName: 'Тест Клиент',
            senderRole: 'client',
          }),
        ],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1, 4, 6], total: 3 });
    vi.mocked(sendMyMessage).mockImplementation(async (body) => saved(body, 9));
    renderPane();
    expect(await screen.findByText('новый паспорт')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'паспорт' } });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));
    fireEvent.click(screen.getByRole('button', { name: 'Следующее совпадение' }));
    expect(await screen.findByRole('button', { name: 'Повторить' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Следующее совпадение' }));
    await waitFor(() => expect(aroundFour).toBe(1));
    await typeAndSend('ответ из поиска');
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('ответ из поиска'));
    expect(screen.getByRole('button', { name: 'Повторить' })).toBeInTheDocument();
  });

  it('отказ первой страницы во время aroundSeq не прячет позднее совпадение', async () => {
    let rejectFirst: (e: unknown) => void = () => {};
    let releaseAround: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.aroundSeq === 1) {
        return new Promise((resolve) => {
          releaseAround = resolve;
        });
      }
      return new Promise((_resolve, reject) => {
        rejectFirst = reject;
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane({ seedSearch: 'паспорт' });
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    await act(async () => {
      rejectFirst(new Error('сеть'));
    });
    await act(async () => {
      releaseAround({
        messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
        hasMoreBefore: false,
        hasMoreAfter: true,
      });
    });
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(screen.queryByText('Не удалось загрузить переписку')).not.toBeInTheDocument();
    expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт');
  });

  it('прерванный переход из меню не мешает выбрать ту же заявку снова', async () => {
    const bookingId = 'booking-menu';
    const olderWaiters: ((page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void)[] = [];
    let releaseAround: (page: { messages: ThreadMessage[]; hasMoreBefore: boolean; hasMoreAfter: boolean }) => void =
      () => {};
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.beforeSeq != null) {
        return new Promise((resolve) => {
          olderWaiters.push(resolve);
        });
      }
      if (query?.aroundSeq === 1) {
        return new Promise((resolve) => {
          releaseAround = resolve;
        });
      }
      return Promise.resolve({
        messages: [threadMessage({ id: 'tail', seq: 20, text: 'Хвост ленты' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane({
      details: details({
        bookings: [{ id: bookingId, status: 'InProgress', assignedManagerId: null, createdAt: '2026-03-02T12:00:00Z' }],
      }),
    });
    expect(await screen.findByText('Хвост ленты')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /2 марта 2026/ }));
    await waitFor(() => expect(olderWaiters.length).toBe(1));
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    fireEvent.change(await screen.findByRole('textbox', { name: 'Поиск в диалоге' }), { target: { value: 'паспорт' } });
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    await act(async () => {
      releaseAround({
        messages: [threadMessage({ id: 'm-old', seq: 1, text: 'старый паспорт' })],
        hasMoreBefore: true,
        hasMoreAfter: true,
      });
    });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('старый паспорт'));
    await act(async () => {
      olderWaiters[0]({ messages: [threadMessage({ id: 'mid', seq: 10, text: 'Середина' })], hasMoreBefore: true, hasMoreAfter: false });
    });
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(screen.queryByText('Начало этой заявки в переписке не найдено')).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Закрыть поиск' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Перейти к заявке' }));
    fireEvent.click(screen.getByRole('option', { name: /2 марта 2026/ }));
    await waitFor(() => expect(olderWaiters.length).toBe(2));
    await act(async () => {
      olderWaiters[1]({ messages: [createdCard(bookingId, 0)], hasMoreBefore: false, hasMoreAfter: false });
    });
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('Создана заявка'));
  });

  it('очистка запроса после отказа первой страницы во время aroundSeq показывает ошибку загрузки', async () => {
    let rejectFirst: (e: unknown) => void = () => {};
    let plainCalls = 0;
    vi.mocked(getConversationMessages).mockImplementation((_id, query) => {
      if (query?.aroundSeq === 1) {
        return new Promise((_resolve, reject) => {
          query.signal?.addEventListener('abort', () =>
            reject(Object.assign(new Error('отменено'), { code: 'ERR_CANCELED' })),
          );
        });
      }
      plainCalls += 1;
      if (plainCalls === 1) {
        return new Promise((_resolve, reject) => {
          rejectFirst = reject;
        });
      }
      return Promise.resolve({
        messages: [threadMessage({ id: 'm-new', seq: 8, text: 'новый паспорт' })],
        hasMoreBefore: true,
        hasMoreAfter: false,
      });
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [1], total: 1 });
    renderPane({ seedSearch: 'паспорт' });
    const field = await screen.findByRole('textbox', { name: 'Поиск в диалоге' });
    await waitFor(() =>
      expect(getConversationMessages).toHaveBeenCalledWith('conv-1', expect.objectContaining({ aroundSeq: 1 })),
    );
    await act(async () => {
      rejectFirst(new Error('сеть'));
    });
    fireEvent.change(field, { target: { value: '' } });
    expect(await screen.findByText('Не удалось загрузить переписку')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Повторить' }));
    await waitFor(() => expect(screen.getByTestId('chat-message-list').textContent).toContain('новый паспорт'));
  });
  it('повторный ввод того же запроса после очистки снова выполняет поиск в диалоге', async () => {
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [threadMessage({ id: 'm-var', seq: 3, text: 'нужен вариант тура' })],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [3], total: 1 });
    renderPane();
    await screen.findByText('нужен вариант тура');
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    const field = await screen.findByRole('textbox', { name: 'Поиск в диалоге' });
    fireEvent.change(field, { target: { value: 'вариант' } });
    expect(await screen.findByText('1 из 1')).toBeInTheDocument();
    const callsBefore = vi.mocked(searchConversation).mock.calls.length;
    fireEvent.change(field, { target: { value: '' } });
    fireEvent.change(field, { target: { value: 'вариант' } });
    await waitFor(() => expect(vi.mocked(searchConversation).mock.calls.length).toBeGreaterThan(callsBefore));
    expect(await screen.findByText('1 из 1')).toBeInTheDocument();
    expect(screen.queryByText('Идёт поиск')).not.toBeInTheDocument();
  });

  it('возврат к прежнему запросу до задержки снова выполняет поиск в диалоге', async () => {
    vi.mocked(getConversationMessages).mockResolvedValue({
      messages: [threadMessage({ id: 'm-var', seq: 3, text: 'нужен вариант тура' })],
      hasMoreBefore: false,
      hasMoreAfter: false,
    });
    vi.mocked(searchConversation).mockResolvedValue({ seqs: [3], total: 1 });
    renderPane();
    await screen.findByText('нужен вариант тура');
    fireEvent.click(screen.getByRole('button', { name: 'Поиск в диалоге' }));
    const field = await screen.findByRole('textbox', { name: 'Поиск в диалоге' });
    fireEvent.change(field, { target: { value: 'вариант' } });
    expect(await screen.findByText('1 из 1')).toBeInTheDocument();
    const callsBefore = vi.mocked(searchConversation).mock.calls.length;
    fireEvent.change(field, { target: { value: 'варианты' } });
    fireEvent.change(field, { target: { value: 'вариант' } });
    await waitFor(() => expect(vi.mocked(searchConversation).mock.calls.length).toBeGreaterThan(callsBefore));
    expect(await screen.findByText('1 из 1')).toBeInTheDocument();
    expect(screen.queryByText('Идёт поиск')).not.toBeInTheDocument();
  });
  const listRow = (id: string, clientName: string) => ({
    id,
    clientId: 'client-' + id,
    clientName,
    lastMessageText: 'привет',
    lastMessageAt: '2026-04-03T10:00:00Z',
    unreadCount: 0,
    managerId: 'manager-1',
    managerName: 'Тест Менеджер',
  });

  function mockListByQuery() {
    vi.mocked(listConversations).mockImplementation(async (tab, _cursor, q) => {
      if (tab === 'mine') return { items: [], nextCursor: null };
      if (q) return { items: [listRow('conv-irina', 'Ирина Первая')], nextCursor: null };
      return {
        items: [listRow('conv-1', 'Клиент Тестов'), listRow('conv-irina', 'Ирина Первая')],
        nextCursor: null,
      };
    });
    vi.mocked(getConversation).mockImplementation(async (id: string) =>
      details({ id, clientName: id === 'conv-irina' ? 'Ирина Первая' : 'Клиент Тестов' }),
    );
  }

  it('поиск по списку и его очистка не открывают чат, если ни один чат не выбран', async () => {
    signIn('manager');
    mockListByQuery();
    render(
      <MemoryRouter initialEntries={['/admin/messages?tab=mine']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Пока нет переписок')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('tab', { name: /Общие/ }));
    await waitFor(() => expect(getConversation).toHaveBeenCalledWith('conv-1'));
    fireEvent.click(screen.getByRole('tab', { name: /Мои/ }));
    expect(await screen.findByText('Выберите диалог')).toBeInTheDocument();
    vi.mocked(getConversation).mockClear();

    fireEvent.change(screen.getByLabelText('Поиск по чатам и сообщениям'), { target: { value: 'Ирина' } });
    await waitFor(() =>
      expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'mine' && call[2] === 'Ирина')).toBe(true),
    );
    fireEvent.click(screen.getByRole('tab', { name: /Общие/ }));
    const chats = await screen.findByLabelText('Список чатов');
    expect(await within(chats).findByRole('button', { name: /Ирина Первая/ })).toBeInTheDocument();
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.getByText('Выберите диалог')).toBeInTheDocument();
    expect(getConversation).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Очистить поиск' }));
    expect(await within(chats).findByRole('button', { name: /Клиент Тестов/ })).toBeInTheDocument();
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.getByText('Выберите диалог')).toBeInTheDocument();
    expect(getConversation).not.toHaveBeenCalled();

    fireEvent.click(within(chats).getByRole('button', { name: /Ирина Первая/ }));
    await waitFor(() => expect(getConversation).toHaveBeenCalledWith('conv-irina'));
  });

  it('смена вкладки без запроса по-прежнему открывает первый чат', async () => {
    signIn('manager');
    mockListByQuery();
    render(
      <MemoryRouter initialEntries={['/admin/messages?tab=mine']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Пока нет переписок')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('tab', { name: /Общие/ }));
    await waitFor(() => expect(getConversation).toHaveBeenCalledWith('conv-1'));
    expect(screen.queryByText('Выберите диалог')).not.toBeInTheDocument();
  });

  it('смена вкладки сразу после очистки поиска с клавиатуры открывает первый чат', async () => {
    signIn('manager');
    mockListByQuery();
    render(
      <MemoryRouter initialEntries={['/admin/messages?tab=mine']}>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Пока нет переписок')).toBeInTheDocument();
    const field = screen.getByLabelText('Поиск по чатам и сообщениям');
    fireEvent.change(field, { target: { value: 'Ирина' } });
    await waitFor(() =>
      expect(vi.mocked(listConversations).mock.calls.some((call) => call[2] === 'Ирина')).toBe(true),
    );
    fireEvent.change(field, { target: { value: '' } });
    fireEvent.click(screen.getByRole('tab', { name: /Общие/ }));
    await waitFor(() => expect(getConversation).toHaveBeenCalledWith('conv-1'));
    expect(screen.queryByText('Выберите диалог')).not.toBeInTheDocument();
  });

  it('смена вкладки из адреса после очистки поиска открывает первый чат', async () => {
    signIn('manager');
    mockListByQuery();
    function AddressTab() {
      const [, setParams] = useSearchParams();
      return (
        <button type="button" onClick={() => setParams({ tab: 'all' })}>
          Из адреса
        </button>
      );
    }
    render(
      <MemoryRouter initialEntries={['/admin/messages?tab=mine']}>
        <AddressTab />
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );
    expect(await screen.findByText('Пока нет переписок')).toBeInTheDocument();
    const field = screen.getByLabelText('Поиск по чатам и сообщениям');
    fireEvent.change(field, { target: { value: 'Ирина' } });
    await waitFor(() =>
      expect(vi.mocked(listConversations).mock.calls.some((call) => call[2] === 'Ирина')).toBe(true),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Очистить поиск' }));
    await waitFor(() => expect(field).toHaveValue(''));
    vi.mocked(getConversation).mockClear();
    fireEvent.click(screen.getByRole('button', { name: 'Из адреса' }));
    await waitFor(() => expect(getConversation).toHaveBeenCalledWith('conv-1'));
    expect(screen.queryByText('Выберите диалог')).not.toBeInTheDocument();
  });

  it('вставка снимка экрана добавляет картинку в черновик с превью', async () => {
    const preview = 'blob:chat-paste-preview';
    const createObjectURL = vi.fn(() => preview);
    const revokeObjectURL = vi.fn();
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, writable: true, value: createObjectURL });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, writable: true, value: revokeObjectURL });
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-shot',
      fileName: 'снимок.png',
      contentType: 'image/png',
      sizeBytes: 12,
    });
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    const shot = fileOf('снимок.png', 12, 'image/png');
    expect(pasteClipboard(field, { files: [shot] })).toBe(false);

    expect(await screen.findByText('снимок.png')).toBeInTheDocument();
    expect(await screen.findByRole('img', { name: 'Превью снимок.png' })).toHaveAttribute('src', preview);
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
    expect(uploadChatAttachment).toHaveBeenCalledTimes(1);
    expect(screen.getByLabelText('Сообщение')).toHaveValue('');
  });

  it('вставка файла из буфера добавляет его как выбор скрепкой', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-doc',
      fileName: 'ваучер.pdf',
      contentType: 'application/pdf',
      sizeBytes: 8,
    });
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    pasteClipboard(field, { files: [fileOf('ваучер.pdf', 8, 'application/pdf')] });

    expect(await screen.findByText('ваучер.pdf')).toBeInTheDocument();
    expect(screen.queryByRole('img', { name: /Превью/ })).not.toBeInTheDocument();
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
  });

  it('вставка обычного текста не добавляет файл', async () => {
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    expect(pasteClipboard(field, { text: 'просто текст' })).toBe(true);
    fireEvent.change(field, { target: { value: 'просто текст' } });

    expect(screen.getByLabelText('Сообщение')).toHaveValue('просто текст');
    expect(screen.queryByLabelText('Выбранные файлы')).not.toBeInTheDocument();
    expect(uploadChatAttachment).not.toHaveBeenCalled();
  });

  it('вставка текста из Word с картинкой выделения не добавляет файл', async () => {
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    expect(
      pasteClipboard(field, {
        files: [fileOf('image.png', 12, 'image/png')],
        text: 'Добрый день',
        html: '<p>Добрый день</p>',
        rtf: '{\\rtf1 Добрый день}',
      }),
    ).toBe(true);
    fireEvent.change(field, { target: { value: 'Добрый день' } });

    expect(screen.getByLabelText('Сообщение')).toHaveValue('Добрый день');
    expect(screen.queryByLabelText('Выбранные файлы')).not.toBeInTheDocument();
    expect(uploadChatAttachment).not.toHaveBeenCalled();
  });

  it('вставка скопированной картинки с пробелом в имени добавляет файл', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-space',
      fileName: 'Мой снимок.png',
      contentType: 'image/png',
      sizeBytes: 12,
    });
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    pasteClipboard(field, {
      files: [fileOf('Мой снимок.png', 12, 'image/png')],
      text: 'C:\\Users\\Public\\Мой снимок.png',
    });

    expect(await screen.findByText('Мой снимок.png')).toBeInTheDocument();
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
  });

  it('вставка текста с косой чертой не прикрепляет картинку из буфера', async () => {
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    expect(
      pasteClipboard(field, {
        files: [fileOf('image.png', 12, 'image/png')],
        text: 'дата 25/12/2026',
      }),
    ).toBe(true);
    fireEvent.change(field, { target: { value: 'дата 25/12/2026' } });

    expect(screen.getByLabelText('Сообщение')).toHaveValue('дата 25/12/2026');
    expect(screen.queryByLabelText('Выбранные файлы')).not.toBeInTheDocument();
    expect(uploadChatAttachment).not.toHaveBeenCalled();
  });

  it('вставленный файл больше 25 МБ отклоняется до загрузки', async () => {
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    pasteClipboard(field, { files: [fileOf('большой.mov', MAX_BYTES + 1, 'video/quicktime')] });

    expect(await screen.findByText('Файл больше 25 МБ.')).toBeInTheDocument();
    expect(uploadChatAttachment).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeDisabled();
  });

  it('вставка больше 10 файлов кладёт все в черновик, как выбор скрепкой', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `paste-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    const pasted = Array.from({ length: 11 }, (_, index) => fileOf(`буфер-${index + 1}.txt`, 4));
    pasteClipboard(field, { files: pasted });

    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(11);
    expect(screen.queryByText('В одном сообщении не больше 10 файлов.')).not.toBeInTheDocument();
    expect(uploadChatAttachment).toHaveBeenCalledTimes(11);
  });

  it('вставка снимка из items работает у менеджера и администратора', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-role',
      fileName: 'image.png',
      contentType: 'image/png',
      sizeBytes: 10,
    });
    const shot = fileOf('image.png', 10, 'image/png');

    signIn('manager');
    const managerPane = renderPane({
      viewer: managerViewer,
      send: (input) => sendConversationMessage('conv-1', input),
    });
    pasteClipboard(await screen.findByLabelText('Сообщение'), { files: [shot], itemsOnly: true });
    expect(await screen.findByText('image.png')).toBeInTheDocument();
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[1]).toMatchObject({ clientId: 'client-1' });
    managerPane.unmount();
    resetComposerDraftsForTests();

    const adminPane = renderPane({
      viewer: { id: 'admin-1', name: 'Тест Админ', role: 'admin' },
      send: (input) => sendConversationMessage('conv-1', input),
    });
    pasteClipboard(await screen.findByLabelText('Сообщение'), { files: [shot], itemsOnly: true });
    expect(await screen.findByText('image.png')).toBeInTheDocument();
    expect(vi.mocked(uploadChatAttachment).mock.calls.at(-1)?.[1]).toMatchObject({ clientId: 'client-1' });
    adminPane.unmount();
  });

  it('по умолчанию сжимает JPEG перед загрузкой и даёт переключить «как файл»', async () => {
    const original = fileOf('море.jpg', 4000, 'image/jpeg');
    const compressed = new File([new Uint8Array(200)], 'море.jpg', { type: 'image/jpeg' });
    vi.mocked(compressChatPhoto).mockResolvedValue({ file: compressed, compressed: true });
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => ({
      id: `up-${file.size}`,
      fileName: file.name,
      contentType: file.type,
      sizeBytes: file.size,
    }));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), original);

    expect(await screen.findByRole('button', { name: 'Параметры отправки' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Параметры отправки' }));
    expect(screen.getByRole('menuitemradio', { name: 'Сжатое фото' })).toHaveAttribute('aria-checked', 'true');
    expect(screen.queryByRole('button', { name: 'Отправить море.jpg как фото' })).not.toBeInTheDocument();
    await waitFor(() => expect(uploadChatAttachment).toHaveBeenCalledTimes(1));
    expect(compressChatPhoto).toHaveBeenCalled();
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[0]).toBe(compressed);
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[1]).not.toMatchObject({ asFile: true });

    fireEvent.click(screen.getByRole('menuitemradio', { name: 'Без сжатия' }));
    await waitFor(() => expect(uploadChatAttachment).toHaveBeenCalledTimes(2));
    expect(vi.mocked(uploadChatAttachment).mock.calls[1]?.[0]).toBe(original);
    expect(vi.mocked(uploadChatAttachment).mock.calls[1]?.[1]).toMatchObject({ asFile: true });
    fireEvent.click(screen.getByRole('button', { name: 'Параметры отправки' }));
    expect(screen.getByRole('menuitemradio', { name: 'Без сжатия' })).toHaveAttribute('aria-checked', 'true');
  });

  it('GIF и PDF уходят без сжатия и без выбора режима', async () => {
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => ({
      id: `up-${file.name}`,
      fileName: file.name,
      contentType: file.type,
      sizeBytes: file.size,
    }));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const gif = fileOf('ход.gif', 12, 'image/gif');
    const pdf = fileOf('ваучер.pdf', 8, 'application/pdf');
    await userEvent.upload(fileInput(), [gif, pdf]);

    expect(await screen.findByText('ход.gif')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Параметры отправки' })).not.toBeInTheDocument();
    expect(screen.queryByRole('group', { name: /Режим отправки/ })).not.toBeInTheDocument();
    await waitFor(() => expect(uploadChatAttachment).toHaveBeenCalledTimes(2));
    expect(compressChatPhoto).not.toHaveBeenCalled();
    expect(vi.mocked(uploadChatAttachment).mock.calls.map((call) => call[0])).toEqual([gif, pdf]);
  });

  it('выбор «как фото» или «как файл» есть у менеджера и администратора', async () => {
    vi.mocked(uploadChatAttachment).mockResolvedValue({
      id: 'up-role-photo',
      fileName: 'вид.png',
      contentType: 'image/png',
      sizeBytes: 10,
    });
    const photo = fileOf('вид.png', 10, 'image/png');

    signIn('manager');
    const managerPane = renderPane({
      viewer: managerViewer,
      send: (input) => sendConversationMessage('conv-1', input),
    });
    await userEvent.upload(fileInput(), photo);
    fireEvent.click(await screen.findByRole('button', { name: 'Параметры отправки' }));
    expect(screen.getByRole('menuitemradio', { name: 'Без сжатия' })).toBeInTheDocument();
    managerPane.unmount();
    resetComposerDraftsForTests();

    renderPane({
      viewer: { id: 'admin-1', name: 'Тест Админ', role: 'admin' },
      send: (input) => sendConversationMessage('conv-1', input),
    });
    await userEvent.upload(fileInput(), photo);
    fireEvent.click(await screen.findByRole('button', { name: 'Параметры отправки' }));
    expect(screen.getByRole('menuitemradio', { name: 'Сжатое фото' })).toBeInTheDocument();
  });

  it('при многих выбранных файлах список ограничен и прокручивается, отправка уходит со всеми файлами', async () => {
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `up-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    let seq = 0;
    vi.mocked(sendMyMessage).mockImplementation(async (body) => {
      seq += 1;
      return saved(body, seq);
    });
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const picked = Array.from({ length: 15 }, (_, index) => fileOf(`файл-${index + 1}.txt`, 4));
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findAllByText(/готов к отправке/)).toHaveLength(15);

    const list = screen.getByLabelText('Выбранные файлы');
    expect(list.className).toMatch(/max-h-/);
    expect(list).toHaveClass('min-h-0', 'overflow-y-auto', 'overscroll-contain');
    expect(list.className).toMatch(/webkit-overflow-scrolling:touch/);

    const composer = list.parentElement;
    expect(composer).toHaveClass('min-h-0');
    expect(composer).not.toHaveClass('shrink-0');
    expect(composer?.className).toMatch(/max-h-/);

    const field = screen.getByLabelText('Сообщение');
    const send = screen.getByRole('button', { name: 'Отправить' });
    expect(field).toBeVisible();
    expect(send).toBeVisible();
    expect(send).toBeEnabled();
    expect(field.parentElement).toHaveClass('shrink-0');

    fireEvent.click(send);
    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    const sentIds = vi.mocked(sendMyMessage).mock.calls.flatMap((call) => call[0].attachmentIds ?? []);
    expect(sentIds).toHaveLength(15);
    expect(new Set(sentIds).size).toBe(15);
  });

  it('HEIC сначала готовит превью, затем сжимает JPEG и даёт отправить исходник файлом', async () => {
    const preview = 'blob:chat-heic-preview';
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, writable: true, value: vi.fn(() => preview) });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, writable: true, value: vi.fn() });
    let finish: ((file: File) => void) | undefined;
    vi.mocked(convertHeicToJpeg).mockImplementation(
      () =>
        new Promise<File>((resolve) => {
          finish = resolve;
        }),
    );
    const original = fileOf('море.heic', 4000, 'image/heic');
    const jpeg = new File([new Uint8Array([0xff, 0xd8, 0xff])], 'море.jpg', { type: 'image/jpeg' });
    const compressed = new File([new Uint8Array(200)], 'море.jpg', { type: 'image/jpeg' });
    vi.mocked(compressChatPhoto).mockImplementation(async (file: File) =>
      file.type === 'image/jpeg' ? { file: compressed, compressed: true } : { file, compressed: false },
    );
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => ({
      id: `up-${file.name}-${file.size}`,
      fileName: file.name,
      contentType: file.type,
      sizeBytes: file.size,
    }));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    await userEvent.upload(fileInput(), original);

    expect(await screen.findByText('море.heic')).toBeInTheDocument();
    expect(screen.getByText(/подготовка фото/)).toBeInTheDocument();
    expect(screen.queryByRole('img', { name: 'Превью море.heic' })).not.toBeInTheDocument();
    expect(uploadChatAttachment).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: 'Отправить' })).toBeDisabled();

    finish?.(jpeg);
    expect(await screen.findByRole('img', { name: 'Превью море.jpg' })).toHaveAttribute('src', preview);
    await waitFor(() => expect(uploadChatAttachment).toHaveBeenCalledTimes(1));
    expect(convertHeicToJpeg).toHaveBeenCalledWith(original);
    expect(compressChatPhoto).toHaveBeenCalledWith(jpeg);
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[0]).toBe(compressed);
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[0].type).toBe('image/jpeg');
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[0].name).toBe('море.jpg');
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[1]).not.toMatchObject({ asFile: true });

    fireEvent.click(screen.getByRole('button', { name: 'Параметры отправки' }));
    fireEvent.click(screen.getByRole('menuitemradio', { name: 'Без сжатия' }));
    await waitFor(() => expect(uploadChatAttachment).toHaveBeenCalledTimes(2));
    expect(vi.mocked(uploadChatAttachment).mock.calls[1]?.[0]).toBe(original);
    expect(vi.mocked(uploadChatAttachment).mock.calls[1]?.[1]).toMatchObject({ asFile: true });
  });

  it('HEIC без MIME и HEIF через вставку и перетаскивание тоже готовятся как фото', async () => {
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => ({
      id: `up-${file.name}`,
      fileName: file.name,
      contentType: file.type,
      sizeBytes: file.size,
    }));
    renderPane();
    const field = await screen.findByLabelText('Сообщение');
    const unnamed = fileOf('снимок.heic', 12, '');
    pasteClipboard(field, { files: [unnamed] });
    expect(await screen.findByText('снимок.heic')).toBeInTheDocument();
    await waitFor(() => expect(convertHeicToJpeg).toHaveBeenCalledWith(unnamed));
    await waitFor(() => expect(uploadChatAttachment).toHaveBeenCalledTimes(1));
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[0].type).toBe('image/jpeg');

    const dropped = fileOf('кадр.heif', 16, 'application/octet-stream');
    dragFiles(field, 'drop', [dropped]);
    expect(await screen.findByText('кадр.heif')).toBeInTheDocument();
    await waitFor(() => expect(convertHeicToJpeg).toHaveBeenCalledWith(dropped));
    await waitFor(() => expect(uploadChatAttachment).toHaveBeenCalledTimes(2));
    expect(vi.mocked(uploadChatAttachment).mock.calls[1]?.[0].name).toBe('кадр.jpg');
  });

  it('ошибка конвертации HEIC не роняет чат и оставляет отправку файлом', async () => {
    vi.mocked(convertHeicToJpeg).mockRejectedValue(new Error(HEIC_PREPARE_ERROR));
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => ({
      id: `up-${file.name}`,
      fileName: file.name,
      contentType: file.type || 'application/octet-stream',
      sizeBytes: file.size,
    }));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const broken = fileOf('битый.heic', 20, 'image/heic');
    await userEvent.upload(fileInput(), broken);

    expect(await screen.findByText(HEIC_PREPARE_ERROR)).toBeInTheDocument();
    expect(screen.getByLabelText('Сообщение')).toBeInTheDocument();
    expect(uploadChatAttachment).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: 'Убрать битый.heic' })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: 'Параметры отправки' }));
    fireEvent.click(screen.getByRole('menuitemradio', { name: 'Без сжатия' }));
    await waitFor(() => expect(uploadChatAttachment).toHaveBeenCalledTimes(1));
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[0]).toBe(broken);
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[1]).toMatchObject({ asFile: true });
    expect(await screen.findByText(/готов к отправке/)).toBeInTheDocument();
  });

  it('HEIC в чате карточки заявки тоже уходит сжатым JPEG', async () => {
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => ({
      id: 'up-heic-booking',
      fileName: file.name,
      contentType: file.type,
      sizeBytes: file.size,
    }));
    vi.mocked(getClientConversation).mockResolvedValue(details());
    signIn('manager');
    render(
      <MemoryRouter>
        <BookingThread bookingId="booking-1" clientId="client-1" viewer={managerViewer} />
      </MemoryRouter>,
    );
    await screen.findByText('Сообщения по этой заявке');
    await userEvent.upload(fileInput(), fileOf('заявка.heic', 24, 'image/heic'));
    await waitFor(() => expect(uploadChatAttachment).toHaveBeenCalledTimes(1));
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[0].type).toBe('image/jpeg');
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[0].name).toBe('заявка.jpg');
    expect(vi.mocked(uploadChatAttachment).mock.calls[0]?.[1]).toMatchObject({ clientId: 'client-1' });
  });

  it('после сбоя пачки возвращённый HEIC снова показывает JPEG-превью, а не исходные байты', async () => {
    const createObjectURL = vi.fn((file: Blob) => `blob:${(file as File).name}:${file.type}`);
    Object.defineProperty(URL, 'createObjectURL', { configurable: true, writable: true, value: createObjectURL });
    Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, writable: true, value: vi.fn() });
    let uploaded = 0;
    vi.mocked(uploadChatAttachment).mockImplementation(async (file) => {
      uploaded += 1;
      return {
        id: `up-${uploaded}`,
        fileName: file.name,
        contentType: file.type || 'text/plain',
        sizeBytes: file.size,
      };
    });
    vi.mocked(sendMyMessage)
      .mockImplementationOnce(async (body) => saved(body, 1))
      .mockRejectedValueOnce(new Error('сеть'));
    renderPane();
    await screen.findByPlaceholderText('Введите сообщение...');
    const picked = [
      ...Array.from({ length: 10 }, (_, index) => fileOf(`файл-${index + 1}.txt`, 4)),
      fileOf('море.heic', 24, 'image/heic'),
    ];
    await userEvent.upload(fileInput(), picked);
    expect(await screen.findByRole('img', { name: 'Превью море.jpg' })).toHaveAttribute(
      'src',
      'blob:море.jpg:image/jpeg',
    );
    fireEvent.click(screen.getByRole('button', { name: 'Отправить' }));
    await waitFor(() => expect(sendMyMessage).toHaveBeenCalledTimes(2));
    expect(await screen.findByText('море.jpg')).toBeInTheDocument();
    expect(screen.getByRole('img', { name: 'Превью море.jpg' })).toHaveAttribute('src', 'blob:море.jpg:image/jpeg');
    expect(createObjectURL.mock.calls.some((call) => (call[0] as File).type === 'image/heic')).toBe(false);
  });

});
