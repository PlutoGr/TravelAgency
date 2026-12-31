import { beforeEach, describe, expect, it, vi } from 'vitest';
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import FavoritesPage from './FavoritesPage';
import DashboardPage from './DashboardPage';
import MyBookingsPage from './MyBookingsPage';
import BookingDetailPage from './BookingDetailPage';
import ManagerBookingsPage from './ManagerBookingsPage';
import ManagerClientCardPage from './ManagerClientCardPage';
import HomePage from './HomePage';
import MessagesPage from './MessagesPage';
import TourCatalogPage from './TourCatalogPage';
import TourDetailPage from './TourDetailPage';
import { AppRoutes } from '@/App';
import { cabinetChrome } from '@/components/layout/cabinetNav';
import { addFavorite, getFavorites, removeFavorite } from '@/api/favorites';
import { getClientCard } from '@/api/clientCards';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { getSupplyHotel, listSupplyHotels } from '@/api/supplyHotels';
import { startSupplySearch, readSupplySearch, actualizeSupplyOffer } from '@/api/supplySearch';
import { getDestinations, getTours } from '@/api/catalog';
import { useAuthStore } from '@/store/authStore';
import { useFavoritesStore } from '@/store/favoritesStore';
import { useUIStore } from '@/store/uiStore';
import {
  COUNTRY_TR,
  HOTEL_WITH_PRICE,
  countries,
  departureCities,
  hotelCard,
  hotelListItem,
  offerBookingDto,
  removedTourBookingDto,
} from '@/test/hotelCatalogFixtures';
import { mapBookingDto } from '@/api/bookings';

vi.mock('@/api/favorites', () => ({
  getFavorites: vi.fn(),
  addFavorite: vi.fn(),
  removeFavorite: vi.fn(),
}));
vi.mock('@/api/supplyDictionaries', () => ({
  getSupplyDictionary: vi.fn(),
}));
vi.mock('@/api/supplyHotels', () => ({
  listSupplyHotels: vi.fn(),
  getSupplyHotel: vi.fn(),
}));
vi.mock('@/api/supplySearch', () => ({
  startSupplySearch: vi.fn(),
  readSupplySearch: vi.fn(),
  actualizeSupplyOffer: vi.fn(),
}));
vi.mock('@/api/catalog', () => ({
  getTours: vi.fn(),
  getDestinations: vi.fn(),
  getTourById: vi.fn(),
  getTourCards: vi.fn(),
}));
vi.mock('@/api/clientCards', async () => {
  const actual = await vi.importActual<typeof import('@/api/clientCards')>('@/api/clientCards');
  return { ...actual, getClientCard: vi.fn() };
});
vi.mock('@/api/chat', () => ({
  getMyConversation: vi.fn(async () => ({
    id: 'conv-1',
    clientId: 'c1',
    clientName: 'Анна',
    exists: true,
    header: { title: 'Турагентство', managerId: null, managerName: null },
    bookings: [],
    clientReadSeq: 0,
    agencyReadSeq: 0,
    unreadCount: 0,
  })),
  getClientConversation: vi.fn(async () => ({
    id: 'conv-1',
    clientId: 'c1',
    clientName: 'Анна',
    exists: true,
    header: { title: 'Турагентство', managerId: null, managerName: null },
    bookings: [],
    clientReadSeq: 0,
    agencyReadSeq: 0,
    unreadCount: 0,
  })),
  getConversation: vi.fn(async () => ({
    id: 'conv-1',
    clientId: 'c1',
    clientName: 'Анна',
    exists: true,
    header: { title: 'Турагентство', managerId: null, managerName: null },
    bookings: [],
    clientReadSeq: 0,
    agencyReadSeq: 0,
    unreadCount: 0,
  })),
  getConversationMessages: vi.fn(async () => ({ messages: [], hasMoreBefore: false, hasMoreAfter: false })),
  sendMyMessage: vi.fn(),
  sendConversationMessage: vi.fn(),
  sendToClient: vi.fn(),
  markConversationRead: vi.fn(async () => ({ clientReadSeq: 0, agencyReadSeq: 0 })),
  listConversations: vi.fn(async () => ({ items: [], nextCursor: null })),
  searchConversation: vi.fn(async () => ({ seqs: [], total: 0 })),
  getUnread: vi.fn(async () => ({ kind: 'client', count: 0, mine: 0, all: 0, total: 0 })),
  subscribeChat: vi.fn(() => () => {}),
  ensureChatConnected: vi.fn(async () => {}),
  joinConversation: vi.fn(async () => {}),
  leaveConversation: vi.fn(async () => {}),
  notifyTyping: vi.fn(async () => false),
  isCanceled: () => false,
}));

function wrap(ui: React.ReactElement, path: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/dashboard/bookings/:id" element={ui} />
          <Route path="/manager/bookings/:id" element={ui} />
          <Route path="/manager/clients/:id" element={ui} />
          <Route path="/tours/:id" element={ui} />
          <Route path="*" element={ui} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('избранное, заявки, главная и кабинет менеджера', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'IntersectionObserver',
      class {
        observe() {}
        unobserve() {}
        disconnect() {}
        takeRecords() {
          return [];
        }
      },
    );
    vi.mocked(getSupplyDictionary).mockImplementation(async (kind) => {
      if (kind === 'countries') return countries;
      if (kind === 'departure-cities') return departureCities;
      return [];
    });
    vi.mocked(getSupplyHotel).mockResolvedValue(hotelCard());
    vi.mocked(listSupplyHotels).mockResolvedValue({
      items: [hotelListItem()],
      total: 1,
      page: 1,
      pageSize: 20,
    });
    vi.mocked(getFavorites).mockReset();
    vi.mocked(addFavorite).mockReset();
    vi.mocked(removeFavorite).mockReset();
    vi.mocked(getTours).mockReset();
    vi.mocked(getDestinations).mockReset();
    useAuthStore.setState({
      isAuthenticated: true,
      isLoading: false,
      user: {
        id: 'client-1',
        email: 'client@example.com',
        firstName: 'Анна',
        lastName: 'Клиент',
        phone: '',
        role: 'client',
        createdAt: '2026-01-01T00:00:00Z',
      },
    });
    useFavoritesStore.setState({
      favoriteIds: [],
      favoriteHotels: [],
      isLoading: false,
      error: null,
      count: 0,
    });
    useUIStore.setState({ isAuthModalOpen: false, authIntent: null });
  });

  it('ТК-11: избранное по отелю, 409, откат и вход гостя', async () => {
    const user = userEvent.setup();
    vi.mocked(getFavorites).mockResolvedValue([
      {
        hotelId: HOTEL_WITH_PRICE,
        name: 'Sunrise Resort',
        country: 'Турция',
        resort: 'Анталья',
        stars: 5,
        missing: false,
      },
    ]);
    vi.mocked(addFavorite).mockResolvedValue(undefined);
    wrap(<FavoritesPage />, '/dashboard/favorites');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(getTours).not.toHaveBeenCalled();

    vi.mocked(removeFavorite).mockRejectedValueOnce(new Error('fail'));
    vi.mocked(removeFavorite).mockResolvedValue(undefined);
    await user.click(screen.getByRole('button', { name: 'Убрать из избранного' }));
    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    });

    cleanup();
    vi.mocked(listSupplyHotels).mockResolvedValue({
      items: [
        {
          hotelId: HOTEL_WITH_PRICE,
          name: 'Sunrise Resort',
          resort: 'Анталья',
          stars: 5,
          priceFrom: {
            amountRub: 89000,
            meal: 'AI',
            week: '2026-06-15',
            nightsBucket: 1,
            receivedAt: '2026-06-15T08:00:00Z',
          },
        },
      ],
      total: 1,
      page: 1,
      pageSize: 20,
    });
    useAuthStore.setState({
      isAuthenticated: true,
      user: {
        id: 'client-1',
        email: 'client@example.com',
        firstName: 'Анна',
        lastName: 'Клиент',
        phone: '',
        role: 'client',
        createdAt: '2026-01-01T00:00:00Z',
      },
    });
    useFavoritesStore.setState({ favoriteIds: [], favoriteHotels: [], count: 0 });
    vi.mocked(addFavorite).mockResolvedValue(undefined);
    wrap(<TourCatalogPage />, `/tours?countryId=${COUNTRY_TR}&departureCityId=33333333-3333-4333-8333-333333333333`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Добавить в избранное' }));
    expect(addFavorite).toHaveBeenCalledWith(HOTEL_WITH_PRICE);

    cleanup();
    useFavoritesStore.setState({ favoriteIds: [], favoriteHotels: [], count: 0 });
    wrap(<TourDetailPage />, `/tours/${HOTEL_WITH_PRICE}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    vi.mocked(addFavorite).mockRejectedValueOnce({ response: { status: 409 } });
    await user.click(screen.getByRole('button', { name: 'Добавить в избранное' }));
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Убрать из избранного' })).toBeInTheDocument();
    });

    cleanup();
    useAuthStore.setState({ isAuthenticated: false, user: null });
    useFavoritesStore.setState({ favoriteIds: [], favoriteHotels: [], count: 0 });
    wrap(<TourCatalogPage />, `/tours?countryId=${COUNTRY_TR}&departureCityId=33333333-3333-4333-8333-333333333333`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    vi.mocked(addFavorite).mockClear();
    await user.click(screen.getByRole('button', { name: 'Добавить в избранное' }));
    expect(useUIStore.getState().isAuthModalOpen).toBe(true);
    expect(addFavorite).not.toHaveBeenCalled();
  });

  it('ТК-12: предмет заявки из subject, снятый тур и ссылка на отель', async () => {
    const offer = mapBookingDto(offerBookingDto());
    const removed = mapBookingDto(removedTourBookingDto());
    vi.spyOn(await import('@/api/bookings'), 'getMyBookings').mockResolvedValue([offer, removed]);
    vi.spyOn(await import('@/api/bookings'), 'getBookingById').mockImplementation(async (id: string) =>
      id === offer.id ? offer : removed,
    );
    vi.spyOn(await import('@/api/bookings'), 'getAllBookings').mockResolvedValue([offer, removed]);
    vi.mocked(getClientCard).mockResolvedValue({
      id: 'anna',
      displayName: 'Анна',
      email: 'anna@example.com',
      bookings: [
        {
          id: removed.id,
          tourId: removed.tourId,
          status: 'new',
          createdAt: removed.createdAt,
          subject: removed.subject,
        },
      ],
      notes: [],
    });

    wrap(<DashboardPage />, '/dashboard');
    expect(await screen.findAllByText('Sunrise Resort')).not.toHaveLength(0);
    expect(screen.getByText(/Солнечная Греция/)).toBeInTheDocument();
    expect(screen.getByText(/тур снят с продажи/)).toBeInTheDocument();

    cleanup();
    wrap(<MyBookingsPage />, '/dashboard/bookings');
    expect(await screen.findByText('Sunrise Resort')).toBeInTheDocument();
    expect(screen.getAllByText(/Солнечная Греция/).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/тур снят с продажи/).length).toBeGreaterThan(0);

    cleanup();
    wrap(<BookingDetailPage />, `/dashboard/bookings/${removed.id}`);
    expect(await screen.findAllByText('Солнечная Греция — Санторини')).not.toHaveLength(0);
    expect(screen.getAllByText(/тур снят с продажи/).length).toBeGreaterThan(0);
    expect(screen.queryByRole('link', { name: /\/tours\/99999999/ })).not.toBeInTheDocument();

    cleanup();
    wrap(<BookingDetailPage />, `/dashboard/bookings/${offer.id}`);
    expect(await screen.findByRole('link', { name: /отел/i })).toHaveAttribute(
      'href',
      `/tours/${HOTEL_WITH_PRICE}`,
    );
    expect(screen.getByText(/Standard/)).toBeInTheDocument();

    useAuthStore.setState({
      user: {
        id: 'mgr-1',
        email: 'mgr@example.com',
        firstName: 'Мария',
        lastName: 'Менеджер',
        phone: '',
        role: 'manager',
        createdAt: '2026-01-01T00:00:00Z',
      },
    });
    cleanup();
    wrap(<ManagerBookingsPage />, '/manager/bookings');
    expect(await screen.findAllByText('Sunrise Resort')).not.toHaveLength(0);
    expect(screen.getAllByText(/тур снят с продажи/).length).toBeGreaterThan(0);

    cleanup();
    wrap(<ManagerClientCardPage />, '/manager/clients/anna');
    expect(await screen.findByText('Солнечная Греция — Санторини')).toBeInTheDocument();
    expect(screen.getByText('тур снят с продажи')).toBeInTheDocument();
    expect(getTours).not.toHaveBeenCalled();
    expect(getDestinations).not.toHaveBeenCalled();
  });

  it('ТК-13: пустые заявки на главной кабинета и в списке', async () => {
    vi.spyOn(await import('@/api/bookings'), 'getMyBookings').mockResolvedValue([]);
    wrap(<DashboardPage />, '/dashboard');
    expect(await screen.findByRole('heading', { name: /Добро пожаловать/ })).toBeInTheDocument();
    expect(screen.queryByText('Активные заявки')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Новая заявка' })).not.toBeInTheDocument();

    wrap(<MyBookingsPage />, '/dashboard/bookings');
    expect(await screen.findByText('У вас пока нет бронирований')).toBeInTheDocument();
    expect(screen.getAllByRole('link', { name: /каталог/i }).length).toBeGreaterThan(0);

    cleanup();
    wrap(<MessagesPage />, '/dashboard/messages');
    expect(await screen.findByText(/Напишите в турагентство/)).toBeInTheDocument();
  });

  it('ТК-14: клиент не видит источник и оператора', async () => {
    vi.mocked(getSupplyHotel).mockResolvedValue({
      ...hotelCard(),
      source: 'demo',
      operator: 'HiddenOp',
    } as never);
    wrap(<HomePage />, '/');
    expect(document.body.textContent).not.toMatch(/HiddenOp|demo-aggregator|sourceTourUrl/);
    cleanup();
    wrap(<TourCatalogPage />, `/tours?countryId=${COUNTRY_TR}&departureCityId=33333333-3333-4333-8333-333333333333`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/HiddenOp|demo-aggregator|sourceTourUrl|оператор/i);
    cleanup();
    wrap(<TourDetailPage />, `/tours/${HOTEL_WITH_PRICE}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/HiddenOp|demo-aggregator|sourceTourUrl/);
    cleanup();
    wrap(<MyBookingsPage />, '/dashboard/bookings');
    expect(document.body.innerHTML).not.toContain('/supply/staff/');
    expect(document.body.innerHTML).not.toContain('/supply/admin/');
    expect(startSupplySearch).not.toHaveBeenCalled();
    expect(readSupplySearch).not.toHaveBeenCalled();
    expect(actualizeSupplyOffer).not.toHaveBeenCalled();
  });

  it('ТК-15: в кабинете менеджера нет раздела «Туры»', async () => {
    const chrome = cabinetChrome('/manager', 'manager', []);
    expect(chrome.items.map((item) => item.label)).not.toContain('Туры');
    expect(chrome.items.map((item) => item.path)).not.toContain('/manager/tours');

    useAuthStore.setState({
      isAuthenticated: true,
      user: {
        id: 'mgr-1',
        email: 'mgr@example.com',
        firstName: 'Мария',
        lastName: 'Менеджер',
        phone: '',
        role: 'manager',
        createdAt: '2026-01-01T00:00:00Z',
      },
    });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <MemoryRouter initialEntries={['/manager/tours']}>
          <AppRoutes />
        </MemoryRouter>
      </QueryClientProvider>,
    );
    expect(await screen.findByRole('heading', { name: 'Кажется, вы заблудились' })).toBeInTheDocument();
  });

  it('ТК-16: главная берёт направления из Supplier и не ходит в Catalog', async () => {
    wrap(<HomePage />, '/');
    expect(await screen.findByRole('link', { name: /Турция/ })).toHaveAttribute(
      'href',
      `/tours?countryId=${COUNTRY_TR}`,
    );
    expect(getDestinations).not.toHaveBeenCalled();
    expect(getTours).not.toHaveBeenCalled();
    expect(getSupplyDictionary).toHaveBeenCalledWith('countries');

    vi.mocked(listSupplyHotels).mockResolvedValue({
      items: [hotelListItem({ priceFrom: null })],
      total: 1,
      page: 1,
      pageSize: 20,
    });
    wrap(<DashboardPage />, '/dashboard');
    expect(await screen.findByText('цена по запросу поиска')).toBeInTheDocument();
  });
});
