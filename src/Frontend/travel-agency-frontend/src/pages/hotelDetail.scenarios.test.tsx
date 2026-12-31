import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import TourDetailPage from './TourDetailPage';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { getSupplyHotel } from '@/api/supplyHotels';
import { actualizeSupplyOffer, readSupplySearch, startSupplySearch } from '@/api/supplySearch';
import { createBooking } from '@/api/bookings';
import { getTourById, getTours } from '@/api/catalog';
import { useAuthStore } from '@/store/authStore';
import { useUIStore } from '@/store/uiStore';
import {
  CITY_MOW,
  COUNTRY_TR,
  HOTEL_WITH_PRICE,
  MEAL_AI,
  OFFER_1,
  OFFER_2,
  SEARCH_ID,
  addDaysIso,
  countries,
  departureCities,
  hotelCard,
  meals,
  offerBookingDto,
  resorts,
  searchOffer,
} from '@/test/hotelCatalogFixtures';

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
vi.mock('@/api/bookings', async () => {
  const actual = await vi.importActual<typeof import('@/api/bookings')>('@/api/bookings');
  return { ...actual, createBooking: vi.fn() };
});
vi.mock('@/api/catalog', () => ({
  getTourById: vi.fn(),
  getTours: vi.fn(),
  getDestinations: vi.fn(),
}));
vi.mock('@/api/favorites', () => ({
  getFavorites: vi.fn().mockResolvedValue([]),
  addFavorite: vi.fn(),
  removeFavorite: vi.fn(),
}));
vi.mock('react-hot-toast', () => ({
  default: { success: vi.fn(), error: vi.fn() },
}));

function renderHotel(path: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/tours/:id" element={<TourDetailPage />} />
          <Route path="/dashboard/bookings/:id" element={<h1>Заявка клиента</h1>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

async function fillSearch(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByLabelText('Дата вылета с'));
  await user.click(screen.getByRole('gridcell', { name: '22 июня 2026' }));
  await user.click(screen.getByLabelText('Дата вылета по'));
  await user.click(screen.getByRole('gridcell', { name: '24 июня 2026' }));
  await user.clear(screen.getByLabelText('Ночей от'));
  await user.type(screen.getByLabelText('Ночей от'), '7');
  await user.clear(screen.getByLabelText('Ночей до'));
  await user.type(screen.getByLabelText('Ночей до'), '7');
  await user.clear(screen.getByLabelText('Взрослые'));
  await user.type(screen.getByLabelText('Взрослые'), '2');
}

describe('страница отеля', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-06-15T12:00:00.000Z'));
    vi.mocked(getSupplyDictionary).mockImplementation(async (kind) => {
      if (kind === 'countries') return countries;
      if (kind === 'departure-cities') return departureCities;
      if (kind === 'resorts') return resorts;
      if (kind === 'meals') return meals;
      return [];
    });
    vi.mocked(getSupplyHotel).mockResolvedValue(hotelCard());
    vi.mocked(startSupplySearch).mockReset();
    vi.mocked(readSupplySearch).mockReset();
    vi.mocked(actualizeSupplyOffer).mockReset();
    vi.mocked(createBooking).mockReset();
    vi.mocked(getTourById).mockReset();
    vi.mocked(getTours).mockReset();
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
    useUIStore.setState({ isAuthModalOpen: false, authIntent: null, authModalTab: 'login' });
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('ТК-3: прямое открытие и неизвестный отель без Catalog', async () => {
    renderHotel(`/tours/${HOTEL_WITH_PRICE}?departureCityId=${CITY_MOW}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(screen.getByText(/Турция/)).toBeInTheDocument();
    expect(screen.getByText(/Анталья/)).toBeInTheDocument();
    expect(screen.getAllByText(/89/).length).toBeGreaterThan(0);
    expect(getSupplyHotel).toHaveBeenCalledWith(HOTEL_WITH_PRICE, CITY_MOW);
    expect(getTourById).not.toHaveBeenCalled();

    renderHotel('/tours/not-a-guid');
    expect(await screen.findByRole('heading', { name: 'Отель не найден' })).toBeInTheDocument();
    expect(getTourById).not.toHaveBeenCalled();
  });

  it('ТК-4 и ТК-5: поиск уходит с отелем и составом, ошибки полей не отправляют запрос', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [],
      cursor: '',
    });

    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await fillSearch(user);
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));

    await waitFor(() => {
      expect(startSupplySearch).toHaveBeenCalledWith(
        expect.objectContaining({
          departureCityId: CITY_MOW,
          countryId: COUNTRY_TR,
          hotelIds: [HOTEL_WITH_PRICE],
          resortIds: [],
          dateFrom: '2026-06-22',
          dateTo: '2026-06-24',
          nightsFrom: 7,
          nightsTo: 7,
          adults: 2,
          childAges: [],
          meals: [],
        }),
      );
    });

    vi.mocked(startSupplySearch).mockClear();
    await user.click(screen.getByLabelText('Дата вылета по'));
    await user.click(screen.getByRole('gridcell', { name: '20 июня 2026' }));
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Дата «по» должна быть не раньше даты «с»')).toBeInTheDocument();
    expect(startSupplySearch).not.toHaveBeenCalled();

    await user.clear(screen.getByLabelText('Ночей от'));
    await user.type(screen.getByLabelText('Ночей от'), '0');
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Число ночей от 1 до 30')).toBeInTheDocument();

    await user.clear(screen.getByLabelText('Взрослые'));
    await user.type(screen.getByLabelText('Взрослые'), '7');
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Взрослых от 1 до 6')).toBeInTheDocument();
  });

  it('ТК-6: опрос порций, без повторов, поля предложения', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-06-15T12:00:00.000Z'));
    const user = userEvent.setup();
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 200 });
    vi.mocked(readSupplySearch)
      .mockResolvedValueOnce({
        progress: 40,
        completed: false,
        offers: [searchOffer()],
        cursor: 'cursor-1',
      })
      .mockResolvedValueOnce({
        progress: 80,
        completed: true,
        offers: [searchOffer(), searchOffer({ offerId: OFFER_2, roomName: 'Family', priceRub: 150000 })],
        cursor: 'cursor-2',
      })
      .mockResolvedValueOnce({
        progress: 100,
        completed: true,
        offers: [],
        cursor: '',
      });

    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await fillSearch(user);
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));

    expect(await screen.findByText('Standard')).toBeInTheDocument();
    expect(readSupplySearch).toHaveBeenCalledWith(SEARCH_ID, undefined);

    expect(await screen.findByText('Family', {}, { timeout: 3000 })).toBeInTheDocument();
    expect(readSupplySearch).toHaveBeenCalledWith(SEARCH_ID, 'cursor-1');
    expect(screen.getAllByText('Standard')).toHaveLength(1);
    expect(screen.getAllByText(/7 ноч/).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/перелёт включён/i).length).toBeGreaterThan(0);

    await waitFor(() => {
      expect(readSupplySearch).toHaveBeenCalledTimes(3);
    }, { timeout: 4000 });
    const callsAfterDone = vi.mocked(readSupplySearch).mock.calls.length;
    await new Promise((resolve) => setTimeout(resolve, 1800));
    expect(readSupplySearch).toHaveBeenCalledTimes(callsAfterDone);
  }, 15000);

  it('ТК-7: новый поиск и уход со страницы, 404 сессии и пустой результат', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-06-15T12:00:00.000Z'));
    const user = userEvent.setup();
    let resolveOld: (value: { progress: number; completed: boolean; offers: ReturnType<typeof searchOffer>[]; cursor: string }) => void = () => undefined;
    vi.mocked(startSupplySearch)
      .mockResolvedValueOnce({ searchId: 'old-search', status: 202 })
      .mockResolvedValueOnce({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockImplementation(async (searchId) => {
      if (searchId === 'old-search') {
        return new Promise((resolve) => {
          resolveOld = resolve;
        });
      }
      return {
        progress: 100,
        completed: true,
        offers: [searchOffer({ roomName: 'Новый поиск' })],
        cursor: '',
      };
    });

    const view = renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await fillSearch(user);
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Новый поиск')).toBeInTheDocument();
    resolveOld({
      progress: 100,
      completed: true,
      offers: [searchOffer({ roomName: 'Старый поиск' })],
      cursor: '',
    });
    await waitFor(() => {
      expect(screen.queryByText('Старый поиск')).not.toBeInTheDocument();
    });

    view.unmount();
    const polls = vi.mocked(readSupplySearch).mock.calls.length;
    await new Promise((resolve) => setTimeout(resolve, 1800));
    expect(readSupplySearch).toHaveBeenCalledTimes(polls);

    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockRejectedValue({ response: { status: 404 } });
    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await fillSearch(user);
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText(/Сессия поиска устарела/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Повторить поиск' })).toBeInTheDocument();

    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [],
      cursor: '',
    });
    const emptyView = renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findAllByRole('heading', { name: 'Sunrise Resort' });
    const dateFromButtons = screen.getAllByLabelText('Дата вылета с');
    await user.click(dateFromButtons[dateFromButtons.length - 1]!);
    await user.click(screen.getByRole('gridcell', { name: '22 июня 2026' }));
    const dateToButtons = screen.getAllByLabelText('Дата вылета по');
    await user.click(dateToButtons[dateToButtons.length - 1]!);
    await user.click(screen.getByRole('gridcell', { name: '24 июня 2026' }));
    const searchButtons = screen.getAllByRole('button', { name: 'Найти предложения' });
    await user.click(searchButtons[searchButtons.length - 1]!);
    expect(await screen.findByText('На выбранные даты предложений не нашлось')).toBeInTheDocument();
    emptyView.unmount();
  });

  it('ТК-8: актуализация Confirmed, PriceChanged, NotAvailable, Failed, 404 и 429', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [searchOffer()],
      cursor: '',
    });

    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await fillSearch(user);
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Standard')).toBeInTheDocument();

    vi.mocked(actualizeSupplyOffer).mockResolvedValueOnce({
      status: 'Confirmed',
      priceRub: 120000,
      flights: [
        {
          direction: 'outbound',
          carrier: 'SU',
          flightNumber: 'SU2140',
          fromAirport: 'SVO',
          toAirport: 'AYT',
          departsAtLocal: '2026-06-22T08:00:00',
          arrivesAtLocal: '2026-06-22T12:00:00',
        },
      ],
      surcharges: [{ amount: 1500, currency: 'RUB', name: 'Топливный сбор' }],
      availability: 'available',
      flightAvailability: 'available',
    });
    await user.click(screen.getByRole('button', { name: 'Уточнить цену' }));
    expect(await screen.findByText(/SU2140/)).toBeInTheDocument();
    expect(screen.getByText(/Топливный сбор/)).toBeInTheDocument();

    vi.mocked(actualizeSupplyOffer).mockResolvedValueOnce({
      status: 'PriceChanged',
      priceRub: 130000,
      flights: [],
      surcharges: [],
      availability: 'available',
      flightAvailability: 'available',
    });
    await user.click(screen.getByRole('button', { name: 'Уточнить цену' }));
    expect(await screen.findByText(/прежняя цена/i)).toBeInTheDocument();
    expect(screen.getByText(/новая цена/i)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Оставить заявку' }));
    expect(screen.queryByRole('button', { name: 'Отправить заявку' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Подтвердить новую цену' }));
    expect(screen.getByText('Новая цена подтверждена')).toBeInTheDocument();

    vi.mocked(actualizeSupplyOffer).mockResolvedValueOnce({
      status: 'NotAvailable',
      priceRub: null,
      flights: [],
      surcharges: [],
      availability: 'none',
      flightAvailability: 'none',
    });
    await user.click(screen.getByRole('button', { name: 'Уточнить цену' }));
    expect(await screen.findByText('Нет мест')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Оставить заявку' })).toBeDisabled();

    vi.mocked(actualizeSupplyOffer).mockResolvedValueOnce({
      status: 'Failed',
      priceRub: null,
      flights: [],
      surcharges: [],
      availability: 'unknown',
      flightAvailability: 'unknown',
    });
    await user.click(screen.getByRole('button', { name: 'Уточнить цену' }));
    expect(await screen.findByText('Standard')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Уточнить цену' })).toBeEnabled();

    vi.mocked(actualizeSupplyOffer).mockRejectedValueOnce({ response: { status: 404 } });
    await user.click(screen.getByRole('button', { name: 'Уточнить цену' }));
    expect(await screen.findByText(/предложение устарело/i)).toBeInTheDocument();
    expect(screen.getByText('Standard')).toBeInTheDocument();

    vi.mocked(actualizeSupplyOffer).mockRejectedValueOnce({ response: { status: 429 } });
    await user.click(screen.getByRole('button', { name: 'Уточнить цену' }));
    expect(await screen.findByText(/лимит|позже/i)).toBeInTheDocument();
    expect(screen.getByText('Standard')).toBeInTheDocument();
  });

  it('ТК-9: одна заявка с offerId и составом поиска, без tourId', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [searchOffer()],
      cursor: '',
    });
    vi.mocked(actualizeSupplyOffer).mockResolvedValue({
      status: 'Confirmed',
      priceRub: 120000,
      flights: [],
      surcharges: [],
      availability: 'available',
      flightAvailability: 'available',
    });
    let resolveBooking: (value: unknown) => void = () => undefined;
    vi.mocked(createBooking).mockImplementation(
      () =>
        new Promise((resolve) => {
          resolveBooking = resolve;
        }) as never,
    );

    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await fillSearch(user);
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    await screen.findByText('Standard');
    await user.click(screen.getByRole('button', { name: 'Уточнить цену' }));
    await user.click(screen.getByRole('button', { name: 'Оставить заявку' }));
    await user.type(screen.getByLabelText('Комментарий'), 'Нужен тихий номер');
    await user.click(screen.getByRole('button', { name: 'Отправить заявку' }));
    await user.click(screen.getByRole('button', { name: 'Отправить заявку' }));

    expect(createBooking).toHaveBeenCalledTimes(1);
    expect(createBooking).toHaveBeenCalledWith({
      offerId: OFFER_1,
      party: { adults: 2, childAges: [] },
      comment: 'Нужен тихий номер',
    });
    expect(JSON.stringify(vi.mocked(createBooking).mock.calls[0]?.[0])).not.toContain('tourId');

    resolveBooking(offerBookingDto());
    expect(await screen.findByRole('heading', { name: 'Заявка клиента' })).toBeInTheDocument();
  });

  it('ТК-10: гость не шлёт служебные запросы, 409 и неподтверждённая цена', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    useAuthStore.setState({ isAuthenticated: false, user: null, isLoading: false });
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [searchOffer()],
      cursor: '',
    });

    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await fillSearch(user);
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    await screen.findByText('Standard');
    await user.click(screen.getByRole('button', { name: 'Уточнить цену' }));
    expect(useUIStore.getState().isAuthModalOpen).toBe(true);
    expect(actualizeSupplyOffer).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', { name: 'Оставить заявку' }));
    expect(useUIStore.getState().isAuthModalOpen).toBe(true);
    expect(createBooking).not.toHaveBeenCalled();
    useUIStore.setState({ isAuthModalOpen: false });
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
    expect(await screen.findByRole('button', { name: 'Отправить заявку' })).toBeInTheDocument();
    expect(useUIStore.getState().authIntent).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Отмена' }));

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
    vi.mocked(actualizeSupplyOffer).mockResolvedValue({
      status: 'Confirmed',
      priceRub: 120000,
      flights: [],
      surcharges: [],
      availability: 'available',
      flightAvailability: 'available',
    });
    vi.mocked(createBooking).mockRejectedValueOnce({ response: { status: 409 } });
    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findAllByRole('heading', { name: 'Sunrise Resort' });
    const searchButtons = screen.getAllByRole('button', { name: 'Найти предложения' });
    await user.click(searchButtons[searchButtons.length - 1]!);
    await screen.findAllByText('Standard');
    const actualizeButtons = screen.getAllByRole('button', { name: 'Уточнить цену' });
    await user.click(actualizeButtons[actualizeButtons.length - 1]!);
    const bookButtons = screen.getAllByRole('button', { name: 'Оставить заявку' });
    await user.click(bookButtons[bookButtons.length - 1]!);
    const submitButtons = screen.getAllByRole('button', { name: 'Отправить заявку' });
    await user.click(submitButtons[submitButtons.length - 1]!);
    expect(await screen.findByText(/предложение устарело, повторите поиск/i)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Повторить поиск' })).toBeInTheDocument();

    vi.mocked(createBooking).mockResolvedValueOnce({
      ...offerBookingDto({
        offer: { ...((offerBookingDto() as { offer: object }).offer), priceConfirmed: false },
      }),
    } as never);
    await user.click(submitButtons[submitButtons.length - 1]!);
    expect(await screen.findByText(/цена не подтверждена/i)).toBeInTheDocument();
  });

  it('дата дальше 365 дней и неверный возраст ребёнка не отправляют поиск', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await user.click(screen.getByRole('button', { name: 'Добавить ребёнка' }));
    await user.clear(screen.getByLabelText('Возраст ребёнка 1'));
    await user.type(screen.getByLabelText('Возраст ребёнка 1'), '18');
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Возраст ребёнка от 0 до 17')).toBeInTheDocument();
    expect(startSupplySearch).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: 'Добавить ребёнка' }));
    await user.click(screen.getByRole('button', { name: 'Добавить ребёнка' }));
    await user.click(screen.getByRole('button', { name: 'Добавить ребёнка' }));
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Не больше трёх детей')).toBeInTheDocument();
    expect(startSupplySearch).not.toHaveBeenCalled();

    await user.click(screen.getByLabelText('Дата вылета с'));
    for (let step = 0; step < 13; step += 1) {
      await user.click(screen.getByRole('button', { name: 'Следующий месяц' }));
    }
    await user.click(screen.getByRole('gridcell', { name: '16 июля 2027' }));
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Дата не дальше 365 дней')).toBeInTheDocument();
    expect(startSupplySearch).not.toHaveBeenCalled();
    expect(addDaysIso('2026-06-15', 366)).toBe('2027-06-16');
    expect(MEAL_AI).toBeTruthy();
  });

  it('пустой возраст ребёнка и отсутствие города не отправляют поиск', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await user.click(screen.getByRole('button', { name: 'Добавить ребёнка' }));
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Укажите возраст ребёнка')).toBeInTheDocument();
    expect(startSupplySearch).not.toHaveBeenCalled();
  });

  it('без города вылета поиск не уходит и показывает ошибку поля', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    vi.mocked(getSupplyDictionary).mockImplementation(async (kind) => {
      if (kind === 'countries') return countries;
      if (kind === 'departure-cities') return [];
      if (kind === 'meals') return meals;
      return [];
    });
    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    const cityMessages = await screen.findAllByText('Выберите город вылета');
    expect(cityMessages.some((node) => node.classList.contains('text-terracotta'))).toBe(true);
    expect(startSupplySearch).not.toHaveBeenCalled();
  });

  it('ТК-9: заявка без комментария тоже уходит один раз', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [searchOffer()],
      cursor: '',
    });
    vi.mocked(createBooking).mockResolvedValue(offerBookingDto() as never);

    renderHotel(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await fillSearch(user);
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    await screen.findByText('Standard');
    await user.click(screen.getByRole('button', { name: 'Оставить заявку' }));
    await user.click(screen.getByRole('button', { name: 'Отправить заявку' }));
    await waitFor(() => {
      expect(createBooking).toHaveBeenCalledTimes(1);
    });
    expect(createBooking).toHaveBeenCalledWith({
      offerId: OFFER_1,
      party: { adults: 2, childAges: [] },
      comment: undefined,
    });
  });
});
