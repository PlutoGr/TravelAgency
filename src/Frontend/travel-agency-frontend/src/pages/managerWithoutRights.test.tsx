import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import type { User } from '@/types';
import { RIGHT } from '@/domain/rights';
import { useAuthStore } from '@/store/authStore';
import ManagerDashboardPage from './ManagerDashboardPage';
import ManagerBookingsPage from './ManagerBookingsPage';
import MessagesSection from '@/components/chat/MessagesSection';
import { getAllBookings } from '@/api/bookings';

vi.mock('@/api/bookings', () => ({
  getAllBookings: vi.fn().mockResolvedValue([]),
  bookingTourTitle: () => '',
  bookingRemovedText: () => null,
}));

vi.mock('@/api/chat', () => ({
  ensureChatConnected: vi.fn().mockResolvedValue(undefined),
  getConversation: vi.fn(),
  getMyConversation: vi.fn(),
  getUnread: vi.fn().mockResolvedValue({ mine: 0, all: 0, total: 0 }),
  isCanceled: () => false,
  listConversations: vi.fn().mockResolvedValue({ items: [], nextCursor: null }),
  sendConversationMessage: vi.fn(),
  sendMyMessage: vi.fn(),
  subscribeChat: vi.fn().mockReturnValue(() => undefined),
}));

function manager(rights: string[] = []): User {
  return {
    id: 'manager-1',
    email: 'maria@example.com',
    firstName: 'Мария',
    lastName: 'Лебедева',
    phone: '',
    role: 'manager',
    rights,
    createdAt: '2026-01-01T00:00:00Z',
  };
}

function signIn(user: User) {
  useAuthStore.setState({
    user,
    isAuthenticated: true,
    isLoading: false,
    profileUnread: false,
  });
}

function renderWithQuery(ui: React.ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter>{ui}</MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('менеджер без прав видит пояснение', () => {
  beforeEach(() => {
    signIn(manager([]));
    vi.mocked(getAllBookings).mockResolvedValue([]);
  });

  it('дашборд говорит, что доступно, что не включено и кто выдаёт права', async () => {
    renderWithQuery(<ManagerDashboardPage />);

    expect(await screen.findByRole('heading', { name: 'Дашборд' })).toBeInTheDocument();
    expect(screen.getByText(/Пока вам включены только базовые возможности/)).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Вам доступно' })).toBeInTheDocument();
    expect(screen.getByText(/Свои клиенты и заявки/)).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Пока не включено' })).toBeInTheDocument();
    expect(screen.getByText('Брать заявки из очереди')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Кто выдаёт права' })).toBeInTheDocument();
    expect(screen.getAllByText(/администратор или главный менеджер/).length).toBeGreaterThan(0);
  });

  it('дашборд менеджера с правами не подменяет обычные показатели пояснением новичка', async () => {
    signIn(manager([RIGHT.takeQueue, RIGHT.othersClients, RIGHT.manageForeignBookings]));
    renderWithQuery(<ManagerDashboardPage />);

    expect(await screen.findByRole('heading', { name: 'Панель менеджера' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Пока не включено' })).not.toBeInTheDocument();
  });

  it('пустые бронирования объясняют скрытую очередь и чужие заявки', async () => {
    render(
      <MemoryRouter>
        <ManagerBookingsPage />
      </MemoryRouter>,
    );

    expect(await screen.findByRole('heading', { name: 'Бронирования' })).toBeInTheDocument();
    expect((await screen.findAllByText('У вас пока нет заявок')).length).toBeGreaterThan(0);
    expect(
      screen.getAllByText(/Очередь заявок без менеджера и заявки других менеджеров вам не показываются/)
        .length,
    ).toBeGreaterThan(0);
  });

  it('устаревший отказ загрузки не прячет уже полученные бронирования', async () => {
    let rejectFirst: (reason?: unknown) => void = () => undefined;
    const first = new Promise<never>((_, reject) => {
      rejectFirst = reject;
    });
    vi.mocked(getAllBookings)
      .mockImplementationOnce(() => first)
      .mockResolvedValueOnce([
        {
          id: 'b-new',
          clientId: 'c1',
          tourId: 't1',
          comment: '',
          status: 'new',
          createdAt: '2026-11-02T09:00:00Z',
          updatedAt: null,
          proposals: [],
          clientName: 'Анна Соколова',
          clientEmail: 'anna@example.com',
          clientPhone: null,
          assignedManagerId: 'manager-1',
          assignedManagerName: 'Мария',
        } as never,
      ]);

    render(
      <MemoryRouter>
        <ManagerBookingsPage />
      </MemoryRouter>,
    );

    await userEvent.click(screen.getByRole('button', { name: 'Все статусы' }));
    await userEvent.click(screen.getByRole('button', { name: 'Новые' }));
    expect((await screen.findAllByText('Анна Соколова')).length).toBeGreaterThan(0);

    rejectFirst(new Error('stale'));
    await Promise.resolve();
    expect(screen.queryByText('Не удалось загрузить бронирования')).not.toBeInTheDocument();
    expect(screen.getAllByText('Анна Соколова').length).toBeGreaterThan(0);
  });

  it('ошибка загрузки бронирований не выдаёт себя за пустой список без прав', async () => {
    vi.mocked(getAllBookings).mockRejectedValueOnce(new Error('network'));
    render(
      <MemoryRouter>
        <ManagerBookingsPage />
      </MemoryRouter>,
    );

    expect(await screen.findByText('Не удалось загрузить бронирования')).toBeInTheDocument();
    expect(screen.queryByText('У вас пока нет заявок')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Повторить' })).toBeInTheDocument();
  });

  it('сообщения без права 1 поясняют, что в «Общих» только новые клиенты без заявки', async () => {
    render(
      <MemoryRouter>
        <MessagesSection audience="staff" />
      </MemoryRouter>,
    );

    expect(
      screen.queryByText(/В «Общих» вы видите новых клиентов, у которых ещё нет заявки/),
    ).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('tab', { name: /Общие/ }));
    expect(
      await screen.findByText(/В «Общих» вы видите новых клиентов, у которых ещё нет заявки/),
    ).toBeInTheDocument();
  });
});
