import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { getConversation, getUnread, listConversations, type ConversationListItem } from '@/api/chat';
import type { ConversationDetails } from '@/api/chatModel';
import { useAuthStore } from '@/store/authStore';
import MessagesSection from './MessagesSection';

const FIXED_NOW = new Date('2026-04-03T15:00:00Z');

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
  getUnread: vi.fn(async () => ({ kind: 'staff', count: 0, mine: 0, all: 1, total: 1 })),
  subscribeChat: vi.fn(() => () => {}),
  ensureChatConnected: vi.fn(async () => {}),
  joinConversation: vi.fn(async () => {}),
  leaveConversation: vi.fn(async () => {}),
  notifyTyping: vi.fn(async () => true),
}));

function row(id: string, clientName: string): ConversationListItem {
  return {
    id,
    clientId: id,
    clientName,
    lastMessageText: 'последнее',
    lastMessageAt: '2026-04-03T10:00:00Z',
    unreadCount: 0,
    managerId: 'manager-1',
    managerName: 'Тест Менеджер',
  };
}

function details(id: string, clientName: string): ConversationDetails {
  return {
    id,
    clientId: id,
    clientName,
    exists: true,
    header: { title: clientName, managerId: 'manager-1', managerName: 'Тест Менеджер' },
    bookings: [],
    clientReadSeq: 0,
    agencyReadSeq: 0,
    unreadCount: 0,
  };
}

function signIn(role: 'admin' | 'manager') {
  useAuthStore.setState({
    user: {
      id: role === 'admin' ? 'admin-1' : 'manager-1',
      email: '',
      firstName: 'Тест',
      lastName: role === 'admin' ? 'Администратор' : 'Менеджер',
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

function LocationProbe() {
  const location = useLocation();
  return <div data-testid="location">{`${location.pathname}${location.search}`}</div>;
}

function renderMessages(entry: string) {
  return render(
    <MemoryRouter initialEntries={[entry]}>
      <LocationProbe />
      <MessagesSection audience="staff" />
    </MemoryRouter>,
  );
}

function locationSearch(): string {
  return screen.getByTestId('location').textContent ?? '';
}

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
  vi.setSystemTime(FIXED_NOW);
  vi.clearAllMocks();
  setWide(false);
  signIn('admin');
  vi.mocked(getUnread).mockResolvedValue({ kind: 'staff', count: 0, mine: 0, all: 1, total: 1 });
  vi.mocked(getConversation).mockImplementation(async (id) =>
    details(id, id === 'conv-mine' ? 'Мой клиент' : 'Общий клиент'),
  );
  vi.mocked(listConversations).mockImplementation(async (tab) => ({
    items: tab === 'all' ? [row('conv-shared', 'Общий клиент')] : [row('conv-mine', 'Мой клиент')],
    nextCursor: null,
  }));
});

afterEach(() => {
  vi.useRealTimers();
});

describe('вкладка сообщений по умолчанию', () => {
  it('1. администратор без tab видит «Общие» и запрашивает tab=all', async () => {
    renderMessages('/admin/messages');

    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Общий клиент/ })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: /Общие/ })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('tab', { name: /Мои/ })).toHaveAttribute('aria-selected', 'false');
    expect(within(screen.getByLabelText('Список чатов')).queryByRole('button', { name: /Мой клиент/ })).not.toBeInTheDocument();
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'all')).toBe(true);
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'mine')).toBe(false);
    expect(locationSearch()).toBe('/admin/messages');
  });

  it('2. администратор с ?tab=mine открывает «Мои»', async () => {
    renderMessages('/admin/messages?tab=mine');

    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: /Мои/ })).toHaveAttribute('aria-selected', 'true');
    expect(within(screen.getByLabelText('Список чатов')).queryByRole('button', { name: /Общий клиент/ })).not.toBeInTheDocument();
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'mine')).toBe(true);
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'all')).toBe(false);
    expect(locationSearch()).toBe('/admin/messages?tab=mine');
  });

  it('3. администратор с ?tab=all открывает «Общие»', async () => {
    renderMessages('/admin/messages?tab=all');

    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Общий клиент/ })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: /Общие/ })).toHaveAttribute('aria-selected', 'true');
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'all')).toBe(true);
    expect(locationSearch()).toBe('/admin/messages?tab=all');
  });

  it('4. переключение на «Мои» записывает tab=mine', async () => {
    renderMessages('/admin/messages');
    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Общий клиент/ })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('tab', { name: /Мои/ }));

    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    expect(within(screen.getByLabelText('Список чатов')).queryByRole('button', { name: /Общий клиент/ })).not.toBeInTheDocument();
    expect(screen.getByRole('tab', { name: /Мои/ })).toHaveAttribute('aria-selected', 'true');
    await waitFor(() => expect(locationSearch()).toBe('/admin/messages?tab=mine'));
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'mine')).toBe(true);
  });

  it('5. на широком экране без выбранного чата открывается первый чат «Общих»', async () => {
    setWide(true);
    renderMessages('/admin/messages');

    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Общий клиент/ })).toBeInTheDocument();
    await waitFor(() => expect(locationSearch()).toBe('/admin/messages?chat=conv-shared'));
    expect(screen.getByRole('tab', { name: /Общие/ })).toHaveAttribute('aria-selected', 'true');
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'all')).toBe(true);
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'mine')).toBe(false);
    expect(getConversation).toHaveBeenCalledWith('conv-shared');
  });

  it('6. менеджер без tab видит «Мои»', async () => {
    signIn('manager');
    renderMessages('/manager/messages');

    expect(await within(await screen.findByLabelText('Список чатов')).findByRole('button', { name: /Мой клиент/ })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: /Мои/ })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('tab', { name: /Общие/ })).toHaveAttribute('aria-selected', 'false');
    expect(within(screen.getByLabelText('Список чатов')).queryByRole('button', { name: /Общий клиент/ })).not.toBeInTheDocument();
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'mine')).toBe(true);
    expect(vi.mocked(listConversations).mock.calls.some((call) => call[0] === 'all')).toBe(false);
    expect(locationSearch()).toBe('/manager/messages');
  });
});
