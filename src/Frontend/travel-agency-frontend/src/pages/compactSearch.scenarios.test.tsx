import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import TourCatalogPage from './TourCatalogPage';
import TourDetailPage from './TourDetailPage';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { getSupplyHotel, listSupplyHotels } from '@/api/supplyHotels';
import { actualizeSupplyOffer, readSupplySearch, startSupplySearch } from '@/api/supplySearch';
import { createBooking } from '@/api/bookings';
import { expectNoCatalogRequests, watchApiClient } from '@/test/noCatalogRequests';
import { useAuthStore } from '@/store/authStore';
import { useUIStore } from '@/store/uiStore';
import {
  CITY_LED,
  CITY_MOW,
  COUNTRY_EG,
  COUNTRY_TR,
  HOTEL_WITH_PRICE,
  MEAL_AI,
  MEAL_BB,
  OFFER_1,
  OFFER_2,
  RESORT_ANTALYA,
  SEARCH_ID,
  countries,
  departureCities,
  hotelCard,
  hotelListItem,
  meals,
  offerBookingDto,
  resorts,
  searchOffer,
} from '@/test/hotelCatalogFixtures';
import { nearestCatalogWeek } from '@/utils/hotelSearchQuery';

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
vi.mock('@/api/favorites', () => ({
  getFavorites: vi.fn().mockResolvedValue([]),
  addFavorite: vi.fn(),
  removeFavorite: vi.fn(),
}));
vi.mock('react-hot-toast', () => ({
  default: { success: vi.fn(), error: vi.fn() },
}));

function UrlProbe() {
  const location = useLocation();
  return <div data-testid="url">{`${location.pathname}${location.search}`}</div>;
}

function renderApp(path: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[path]}>
        <UrlProbe />
        <Routes>
          <Route path="/tours" element={<TourCatalogPage />} />
          <Route path="/tours/:id" element={<TourDetailPage />} />
          <Route path="/dashboard/bookings/:id" element={<h1>Заявка клиента</h1>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

function setViewport(width: number) {
  Object.defineProperty(window, 'innerWidth', { configurable: true, value: width });
  Object.defineProperty(window, 'matchMedia', {
    configurable: true,
    writable: true,
    value: (query: string) => {
      const min = Number(/min-width:\s*(\d+)px/.exec(query)?.[1] ?? 0);
      const max = Number(/max-width:\s*(\d+)px/.exec(query)?.[1] ?? Number.POSITIVE_INFINITY);
      return {
        matches: width >= min && width <= max,
        media: query,
        onchange: null,
        addEventListener() {},
        removeEventListener() {},
        addListener() {},
        removeListener() {},
        dispatchEvent() {
          return false;
        },
      };
    },
  });
}

async function openField(user: ReturnType<typeof userEvent.setup>, name: string) {
  await user.click(screen.getByRole('button', { name: new RegExp(`^${name}:`) }));
}

async function openGroup(user: ReturnType<typeof userEvent.setup>, name: string) {
  const header = screen.getByRole('button', { name: new RegExp(`^${name}`) });
  if (header.getAttribute('aria-expanded') !== 'true') await user.click(header);
}

describe('компактный поиск отелей', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-06-15T12:00:00.000Z'));
    setViewport(1440);
    vi.mocked(getSupplyDictionary).mockImplementation(async (kind) => {
      if (kind === 'countries') return countries;
      if (kind === 'departure-cities') return departureCities;
      if (kind === 'resorts') return resorts;
      if (kind === 'meals') return meals;
      return [];
    });
    vi.mocked(listSupplyHotels).mockReset();
    vi.mocked(getSupplyHotel).mockReset();
    vi.mocked(startSupplySearch).mockReset();
    vi.mocked(readSupplySearch).mockReset();
    vi.mocked(actualizeSupplyOffer).mockReset();
    vi.mocked(createBooking).mockReset();
    vi.mocked(listSupplyHotels).mockResolvedValue({
      items: [hotelListItem()],
      total: 1,
      page: 1,
      pageSize: 20,
    });
    vi.mocked(getSupplyHotel).mockResolvedValue(hotelCard());
    watchApiClient();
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

  it('ТК-1: каталог без параметров сразу показывает Москву, Турцию, ближайшую неделю и отели', async () => {
    const week = nearestCatalogWeek('2026-06-15');
    renderApp('/tours');

    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Откуда:/ })).toHaveTextContent('Москва');
    expect(screen.getByRole('button', { name: /^Куда:/ })).toHaveTextContent('Турция');
    expect(screen.getByRole('button', { name: /^Даты и ночи:/ })).toHaveTextContent(/15/);
    expect(screen.getByText('Найдено отелей: 1')).toBeInTheDocument();
    expect(listSupplyHotels).toHaveBeenCalledWith(
      expect.objectContaining({
        countryId: COUNTRY_TR,
        departureCityId: CITY_MOW,
        weekFrom: week.monday,
        page: 1,
      }),
    );
    await waitFor(() => {
      expect(screen.getByTestId('url').textContent).toContain(`countryId=${COUNTRY_TR}`);
    });
    expect(screen.getByTestId('url').textContent).toContain(`departureCityId=${CITY_MOW}`);
    expect(screen.getByTestId('url').textContent).toContain(`weekFrom=${week.monday}`);
  });

  it('ТК-2: частичный адрес с главной и неверные параметры заполняются допустимыми значениями', async () => {
    renderApp(`/tours?countryId=${COUNTRY_EG}&weekFrom=2026-06-22`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Куда:/ })).toHaveTextContent('Египет');
    expect(screen.getByRole('button', { name: /^Откуда:/ })).toHaveTextContent('Москва');
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(
        expect.objectContaining({
          countryId: COUNTRY_EG,
          departureCityId: CITY_MOW,
          weekFrom: '2026-06-22',
        }),
      );
    });

    renderApp('/tours?countryId=not-a-country&departureCityId=missing&weekFrom=1999-01-01&stars=9');
    expect(await screen.findAllByRole('heading', { name: 'Sunrise Resort' })).not.toHaveLength(0);
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(
        expect.objectContaining({
          countryId: COUNTRY_TR,
          departureCityId: CITY_MOW,
          weekFrom: nearestCatalogWeek('2026-06-15').monday,
        }),
      );
    });
    const last = vi.mocked(listSupplyHotels).mock.calls.at(-1)?.[0];
    expect(last?.stars).toBeUndefined();
  });

  it('ТК-3: быстрая страна, курорт, неделя, ночи и звёзды уходят в запрос, смена страны очищает курорт', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Египет' }));
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(expect.objectContaining({ countryId: COUNTRY_EG, page: 1 }));
    });

    await user.click(screen.getByRole('button', { name: 'Турция' }));
    await openField(user, 'Курорт');
    await user.click(screen.getByRole('button', { name: 'Анталья' }));
    await openField(user, 'Даты и ночи');
    await user.click(screen.getByRole('button', { name: 'Следующая неделя' }));
    await user.click(screen.getByRole('button', { name: '6–8 ночей' }));
    await openGroup(user, 'Отель');
    await user.click(screen.getByRole('button', { name: '5★' }));

    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(
        expect.objectContaining({
          countryId: COUNTRY_TR,
          resortId: RESORT_ANTALYA,
          weekFrom: '2026-06-22',
          nightsBucket: 1,
          stars: 5,
          page: 1,
        }),
      );
    });
    expect(screen.getByRole('button', { name: '5★' })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('button', { name: '4★' })).toHaveAttribute('aria-pressed', 'false');

    await user.click(screen.getByRole('button', { name: 'Египет' }));
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenLastCalledWith(
        expect.objectContaining({ countryId: COUNTRY_EG, page: 1 }),
      );
    });
    expect(vi.mocked(listSupplyHotels).mock.calls.at(-1)?.[0]?.resortId).toBeUndefined();
  });

  it('ТК-4: любые даты не отправляют weekFrom, сброс сохраняет страну и город', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp(
      `/tours?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}&resortId=${RESORT_ANTALYA}&weekFrom=2026-06-22&nightsBucket=1&stars=5&adults=3`,
    );
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await openField(user, 'Даты и ночи');
    await user.click(screen.getByRole('button', { name: 'Любые даты' }));
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(expect.objectContaining({ countryId: COUNTRY_TR }));
    });
    expect(vi.mocked(listSupplyHotels).mock.calls.at(-1)?.[0]?.weekFrom).toBeUndefined();
    expect(screen.getByTestId('url').textContent).toContain('weekFrom=any');

    renderApp('/tours?countryId=' + COUNTRY_TR + '&departureCityId=' + CITY_MOW + '&weekFrom=any');
    expect(await screen.findAllByRole('button', { name: /^Даты и ночи:/ })).not.toHaveLength(0);
    expect(screen.getAllByRole('button', { name: /^Даты и ночи:/ }).at(-1)).toHaveTextContent('Любые даты');

    await user.click(screen.getAllByRole('button', { name: 'Сбросить' })[0]!);
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(
        expect.objectContaining({
          countryId: COUNTRY_TR,
          departureCityId: CITY_MOW,
          weekFrom: nearestCatalogWeek('2026-06-15').monday,
        }),
      );
    });
    const resetCall = vi.mocked(listSupplyHotels).mock.calls.at(-1)?.[0];
    expect(resetCall?.resortId).toBeUndefined();
    expect(resetCall?.stars).toBeUndefined();
    expect(resetCall?.nightsBucket).toBeUndefined();
  });

  it('ТК-5: на телефоне закрытие фильтров отменяет правки, применение обновляет список, Escape возвращает фокус', async () => {
    setViewport(390);
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    const filters = screen.getByRole('button', { name: /Фильтры/ });
    await user.click(filters);
    const sheet = await screen.findByRole('dialog', { name: 'Фильтры' });
    await user.click(within(sheet).getByRole('button', { name: 'Египет' }));
    await user.click(within(sheet).getByRole('button', { name: 'Закрыть' }));
    expect(screen.queryByRole('dialog', { name: 'Фильтры' })).not.toBeInTheDocument();
    expect(listSupplyHotels).not.toHaveBeenCalledWith(expect.objectContaining({ countryId: COUNTRY_EG }));
    expect(screen.getByText('Москва, Турция')).toBeInTheDocument();

    await user.click(filters);
    const sheetAgain = await screen.findByRole('dialog', { name: 'Фильтры' });
    await user.click(within(sheetAgain).getByRole('button', { name: 'Египет' }));
    await user.click(within(sheetAgain).getByRole('button', { name: 'Показать отели' }));
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(expect.objectContaining({ countryId: COUNTRY_EG }));
    });
    expect(screen.getByTestId('url').textContent).toContain(`countryId=${COUNTRY_EG}`);

    await user.click(screen.getByRole('button', { name: /Фильтры/ }));
    expect(await screen.findByRole('dialog', { name: 'Фильтры' })).toBeInTheDocument();
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog', { name: 'Фильтры' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Фильтры/ })).toHaveFocus();
  });

  it('кнопки нижней панели сжимаются и переносят длинную надпись', async () => {
    setViewport(320);
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    const catalog = renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /Фильтры/ }));
    const catalogSheet = await screen.findByRole('dialog', { name: 'Фильтры' });
    for (const name of ['Сбросить', 'Показать отели']) {
      const button = within(catalogSheet).getByRole('button', { name });
      expect(button.className).toMatch(/min-w-0/);
      expect(button.className).not.toMatch(/whitespace-nowrap/);
      expect(button.className).toMatch(/min-h-11/);
    }
    catalog.unmount();

    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /Фильтры/ }));
    const hotelSheet = await screen.findByRole('dialog', { name: 'Фильтры' });
    for (const name of ['Сбросить', 'Найти предложения']) {
      const button = within(hotelSheet).getByRole('button', { name });
      expect(button.className).toMatch(/min-w-0/);
      expect(button.className).not.toMatch(/whitespace-nowrap/);
      expect(button.className).toMatch(/min-h-11/);
    }
  });

  it('сводка на телефоне показывает даты каталога и русские даты отеля', async () => {
    setViewport(390);
    const catalog = renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(screen.getByText('Москва, Турция')).toBeInTheDocument();
    expect(screen.getByText('с 15 по 21 июн, любая длительность')).toBeInTheDocument();
    expect(screen.getByText('2 взрослых')).toBeInTheDocument();
    catalog.unmount();

    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(screen.getByText('с 15 по 21 июн, 7 ноч., 2 взрослых')).toBeInTheDocument();
    expect(screen.queryByText(/7–7 ноч/)).not.toBeInTheDocument();
  });

  it('календарь каталога подсвечивает всю выбранную неделю, включая прошедший понедельник', async () => {
    vi.setSystemTime(new Date('2026-06-17T12:00:00.000Z'));
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await openField(user, 'Даты и ночи');
    for (const day of ['15 июня 2026', '16 июня 2026', '17 июня 2026', '18 июня 2026', '21 июня 2026']) {
      expect(screen.getByRole('gridcell', { name: day }).className).toMatch(/bg-primary/);
    }

    await user.click(screen.getByRole('button', { name: 'Следующая неделя' }));
    for (const day of ['22 июня 2026', '23 июня 2026', '24 июня 2026', '25 июня 2026', '28 июня 2026']) {
      expect(screen.getByRole('gridcell', { name: day }).className).toMatch(/bg-primary/);
    }
  });

  it('в окне «Даты и ночи» нет второй кнопки «Сбросить»', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    const catalog = renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    await openField(user, 'Даты и ночи');
    expect(screen.getByRole('dialog', { name: 'Даты и ночи' })).toBeInTheDocument();
    expect(within(screen.getByRole('dialog', { name: 'Даты и ночи' })).queryByRole('button', { name: 'Сбросить' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Сбросить' })).toBeInTheDocument();
    catalog.unmount();

    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    await openField(user, 'Даты и ночи');
    expect(within(screen.getByRole('dialog', { name: 'Даты и ночи' })).queryByRole('button', { name: 'Сбросить' })).not.toBeInTheDocument();
  });

  it('ТК-6: переход в отель передаёт условия, возврат восстанавливает фильтры и страницу', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    vi.mocked(listSupplyHotels).mockResolvedValue({
      items: [hotelListItem()],
      total: 21,
      page: 2,
      pageSize: 20,
    });
    renderApp(
      `/tours?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}&resortId=${RESORT_ANTALYA}&weekFrom=2026-06-22&nightsBucket=1&stars=5&adults=2&childAges=4&meals=${MEAL_AI}&page=2`,
    );
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    await user.click(screen.getAllByRole('link', { name: 'Sunrise Resort' })[0]!);

    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^Откуда:/ })).toHaveTextContent('Москва');
    expect(screen.getByRole('button', { name: /^Даты и ночи:/ })).toHaveTextContent(/22/);
    expect(screen.getByRole('button', { name: /^Даты и ночи:/ })).toHaveTextContent(/6/);
    expect(screen.getByRole('button', { name: /^Туристы:/ })).toHaveTextContent(/2 взрослых/);
    expect(screen.getByRole('button', { name: /^Туристы:/ })).toHaveTextContent(/1 ребёнок|ребёнок/);
    await openGroup(user, 'Питание');
    expect(screen.getByRole('button', { name: 'Всё включено' })).toHaveAttribute('aria-pressed', 'true');
    expect(startSupplySearch).not.toHaveBeenCalled();

    await user.click(screen.getByRole('link', { name: 'Каталог' }));
    expect(await screen.findByRole('heading', { name: 'Каталог отелей' })).toBeInTheDocument();
    expect(screen.getByTestId('url').textContent).toContain(`resortId=${RESORT_ANTALYA}`);
    expect(screen.getByTestId('url').textContent).toContain('stars=5');
    expect(screen.getByTestId('url').textContent).toContain('page=2');
    expect(screen.getByTestId('url').textContent).toContain('weekFrom=2026-06-22');
  });

  it('ТК-7: поиск в отеле отправляет точные условия, четвёртого ребёнка нет, адрес не запускает поиск сам', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [searchOffer()],
      cursor: '',
    });

    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await openField(user, 'Даты и ночи');
    await user.click(screen.getByRole('gridcell', { name: '22 июня 2026' }));
    await user.click(screen.getByRole('gridcell', { name: '24 июня 2026' }));
    await user.click(screen.getByRole('button', { name: '6–8 ночей' }));
    await openField(user, 'Туристы');
    await user.click(screen.getByRole('button', { name: 'Добавить ребёнка' }));
    await user.selectOptions(screen.getByLabelText('Возраст ребёнка 1'), '0');
    await user.click(screen.getByRole('button', { name: 'Добавить ребёнка' }));
    await user.selectOptions(screen.getByLabelText('Возраст ребёнка 2'), '5');
    await user.click(screen.getByRole('button', { name: 'Добавить ребёнка' }));
    await user.selectOptions(screen.getByLabelText('Возраст ребёнка 3'), '7');
    expect(screen.queryByRole('button', { name: 'Добавить ребёнка' })).not.toBeInTheDocument();
    await openGroup(user, 'Питание');
    await user.click(screen.getByRole('button', { name: 'Всё включено' }));
    await user.click(screen.getByRole('button', { name: 'Завтрак' }));
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));

    await waitFor(() => {
      expect(startSupplySearch).toHaveBeenCalledWith(
        expect.objectContaining({
          departureCityId: CITY_MOW,
          countryId: COUNTRY_TR,
          hotelIds: [HOTEL_WITH_PRICE],
          dateFrom: '2026-06-22',
          dateTo: '2026-06-24',
          nightsFrom: 6,
          nightsTo: 8,
          adults: 2,
          childAges: [0, 5, 7],
          meals: [MEAL_AI, MEAL_BB],
        }),
      );
    });

    const saved = screen.getByTestId('url').textContent ?? '';
    expect(saved).toContain('dateFrom=2026-06-22');
    expect(saved).toContain('nightsFrom=6');
    expect(decodeURIComponent(saved)).toContain('childAges=0,5,7');

    vi.mocked(startSupplySearch).mockClear();
    renderApp(saved);
    expect(await screen.findAllByRole('heading', { name: 'Sunrise Resort' })).not.toHaveLength(0);
    expect(startSupplySearch).not.toHaveBeenCalled();
  });

  it('ТК-8: число и порядок предложений, пометка изменённых условий, сброс без запроса и повтор ошибки', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [
        searchOffer({ offerId: OFFER_1, roomName: 'Дороже', priceRub: 150000, departureDate: '2026-06-24' }),
        searchOffer({ offerId: OFFER_2, roomName: 'Дешевле', priceRub: 90000, departureDate: '2026-06-22' }),
      ],
      cursor: '',
    });

    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Найдено предложений: 2')).toBeInTheDocument();
    const rooms = screen.getAllByText(/Дороже|Дешевле/).map((node) => node.textContent);
    expect(rooms[0]).toBe('Дешевле');

    await user.selectOptions(screen.getByLabelText('Сортировка предложений'), 'date');
    const byDate = screen.getAllByText(/Дороже|Дешевле/).map((node) => node.textContent);
    expect(byDate[0]).toBe('Дешевле');

    await openField(user, 'Туристы');
    await user.click(screen.getByRole('button', { name: 'Добавить взрослого' }));
    expect(await screen.findByText('Условия изменены. Нажмите «Найти предложения»')).toBeInTheDocument();
    for (const button of screen.getAllByRole('button', { name: 'Оставить заявку' })) {
      expect(button).toBeDisabled();
    }

    vi.mocked(startSupplySearch).mockClear();
    await user.keyboard('{Escape}');
    await user.click(screen.getAllByRole('button', { name: 'Сбросить' })[0]!);
    expect(screen.queryByText('Дешевле')).not.toBeInTheDocument();
    expect(startSupplySearch).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: /^Туристы:/ })).toHaveTextContent(/2 взрослых/);

    vi.mocked(startSupplySearch).mockRejectedValueOnce(new Error('fail'));
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByRole('button', { name: 'Повторить поиск' })).toBeInTheDocument();

    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [],
      cursor: '',
    });
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    await user.click(screen.getByRole('button', { name: 'Повторить поиск' }));
    expect(await screen.findByText(/предложений не нашлось|изменить условия/i)).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'Сбросить' }).length).toBeGreaterThan(0);
  });

  it('ТК-9: уточнение цены, подтверждение и заявка сохраняют прежнее поведение', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    vi.mocked(startSupplySearch).mockResolvedValue({ searchId: SEARCH_ID, status: 202 });
    vi.mocked(readSupplySearch).mockResolvedValue({
      progress: 100,
      completed: true,
      offers: [searchOffer()],
      cursor: '',
    });
    vi.mocked(actualizeSupplyOffer).mockResolvedValue({
      status: 'PriceChanged',
      priceRub: 130000,
      flights: [],
      surcharges: [],
      availability: 'available',
      flightAvailability: 'available',
    });
    vi.mocked(createBooking).mockResolvedValue(offerBookingDto() as never);

    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    await screen.findByRole('heading', { name: 'Sunrise Resort' });
    await user.click(screen.getByRole('button', { name: 'Найти предложения' }));
    expect(await screen.findByText('Standard')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Уточнить цену' }));
    expect(await screen.findByText(/прежняя цена/i)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Оставить заявку' }));
    expect(screen.queryByRole('button', { name: 'Отправить заявку' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Подтвердить новую цену' }));
    await user.click(screen.getByRole('button', { name: 'Оставить заявку' }));
    await user.click(screen.getByRole('button', { name: 'Отправить заявку' }));
    await waitFor(() => {
      expect(createBooking).toHaveBeenCalledWith({
        offerId: OFFER_1,
        party: { adults: 2, childAges: [] },
        comment: undefined,
      });
    });
  });

  it('ТК-10: клиент не видит источники и туроператоров, служебные адреса не вызываются', async () => {
    vi.mocked(getSupplyHotel).mockResolvedValue({
      ...hotelCard(),
      source: 'demo',
      operator: 'HiddenOp',
    } as never);
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/HiddenOp|demo-aggregator|sourceTourUrl|туроператор/i);

    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findAllByRole('heading', { name: 'Sunrise Resort' })).not.toHaveLength(0);
    expect(document.body.textContent).not.toMatch(/HiddenOp|demo-aggregator|sourceTourUrl/);
    expect(document.body.innerHTML).not.toContain('/supply/staff/');
    expect(document.body.innerHTML).not.toContain('/supply/admin/');
    expectNoCatalogRequests();
    expect(CITY_LED).toBeTruthy();
  });
});
