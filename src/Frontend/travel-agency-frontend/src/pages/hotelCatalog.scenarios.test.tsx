import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import TourCatalogPage from './TourCatalogPage';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { listSupplyHotels, type HotelListResponse } from '@/api/supplyHotels';
import { expectNoCatalogRequests, watchApiClient } from '@/test/noCatalogRequests';
import {
  CITY_MOW,
  COUNTRY_EG,
  COUNTRY_TR,
  HOTEL_NO_PRICE,
  HOTEL_WITH_PRICE,
  RESORT_ANTALYA,
  RESORT_HURGHADA,
  countries,
  departureCities,
  hotelListItem,
  resorts,
} from '@/test/hotelCatalogFixtures';

vi.mock('@/api/supplyDictionaries', () => ({
  getSupplyDictionary: vi.fn(),
}));

vi.mock('@/api/supplyHotels', () => ({
  listSupplyHotels: vi.fn(),
  getSupplyHotel: vi.fn(),
}));

vi.mock('@/api/favorites', () => ({
  getFavorites: vi.fn().mockResolvedValue([]),
  addFavorite: vi.fn(),
  removeFavorite: vi.fn(),
}));

function UrlProbe() {
  const location = useLocation();
  return <div data-testid="url">{`${location.pathname}${location.search}`}</div>;
}

function renderCatalog(path = '/tours') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[path]}>
        <UrlProbe />
        <Routes>
          <Route path="/tours" element={<TourCatalogPage />} />
          <Route path="/tours/:id" element={<h1>Страница отеля</h1>} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

async function choose(user: ReturnType<typeof userEvent.setup>, field: string, option: string) {
  await user.click(screen.getByRole('button', { name: new RegExp(`^${field}:`) }));
  await user.click(screen.getByRole('button', { name: option }));
}

describe('каталог отелей', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-06-15T12:00:00.000Z'));
    vi.mocked(getSupplyDictionary).mockImplementation(async (kind) => {
      if (kind === 'countries') return countries;
      if (kind === 'departure-cities') return departureCities;
      if (kind === 'resorts') return resorts;
      return [];
    });
    vi.mocked(listSupplyHotels).mockReset();
    watchApiClient();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('ТК-1: фильтры уходят в /supply/hotels, отель без цены и ссылка на страницу отеля', async () => {
    const user = userEvent.setup();
    vi.mocked(listSupplyHotels).mockImplementation(async (query) => {
      if (query.page === 2) {
        return {
          items: [hotelListItem({ hotelId: HOTEL_NO_PRICE, name: 'Palm Inn', priceFrom: null })],
          total: 21,
          page: 2,
          pageSize: 20,
        };
      }
      return {
        items: [
          hotelListItem(),
          hotelListItem({ hotelId: HOTEL_NO_PRICE, name: 'Palm Inn', priceFrom: null }),
        ],
        total: 21,
        page: 1,
        pageSize: 20,
      };
    });

    renderCatalog();

    expect(await screen.findByRole('heading', { name: 'Каталог отелей' })).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: 'Турция' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Турция' }));
    await waitFor(() => {
      expect(screen.getByRole('button', { name: /^Курорт:/ })).toBeEnabled();
    });
    await user.click(screen.getByRole('button', { name: /^Курорт:/ }));
    expect(screen.getByRole('button', { name: 'Анталья' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Хургада' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Анталья' }));
    await choose(user, 'Откуда', 'Москва');
    await user.click(screen.getByRole('button', { name: /^Даты и ночи:/ }));
    await user.click(screen.getByRole('gridcell', { name: '22 июня 2026' }));
    if (!screen.queryByRole('button', { name: '6–8 ночей' })) {
      await user.click(screen.getByRole('button', { name: /^Даты и ночи:/ }));
    }
    await user.click(screen.getByRole('button', { name: '6–8 ночей' }));

    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(
        expect.objectContaining({
          countryId: COUNTRY_TR,
          departureCityId: CITY_MOW,
          resortId: RESORT_ANTALYA,
          weekFrom: '2026-06-22',
          nightsBucket: 1,
          page: 1,
        }),
      );
    });

    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(screen.getByText('цена по запросу поиска')).toBeInTheDocument();
    expect(screen.getAllByRole('link', { name: 'Sunrise Resort' })[0]).toHaveAttribute(
      'href',
      expect.stringContaining(`/tours/${HOTEL_WITH_PRICE}`),
    );

    await user.click(screen.getByRole('button', { name: 'Следующая страница' }));
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(expect.objectContaining({ page: 2 }));
    });
    expectNoCatalogRequests();
  });

  it('ТК-2: поздний ответ не перекрывает новый выбор, есть загрузка, пусто и ошибка', async () => {
    const user = userEvent.setup();
    let resolveFirst: (value: HotelListResponse) => void = () => undefined;
    vi.mocked(listSupplyHotels)
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            resolveFirst = resolve;
          }),
      )
      .mockResolvedValueOnce({
        items: [hotelListItem({ name: 'Nile Palace', resort: 'Хургада' })],
        total: 1,
        page: 1,
        pageSize: 20,
      });

    renderCatalog(`/tours?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findByText('Загрузка отелей')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Египет' }));
    expect(await screen.findByRole('heading', { name: 'Nile Palace' })).toBeInTheDocument();

    resolveFirst({
      items: [hotelListItem({ name: 'Старый ответ' })],
      total: 1,
      page: 1,
      pageSize: 20,
    });
    await waitFor(() => {
      expect(screen.queryByRole('heading', { name: 'Старый ответ' })).not.toBeInTheDocument();
    });
    expect(screen.getByRole('heading', { name: 'Nile Palace' })).toBeInTheDocument();

    vi.mocked(listSupplyHotels).mockResolvedValueOnce({
      items: [],
      total: 0,
      page: 1,
      pageSize: 20,
    });
    await choose(user, 'Откуда', 'Санкт-Петербург');
    expect(await screen.findByText('По выбранным условиям отелей не нашлось')).toBeInTheDocument();

    vi.mocked(listSupplyHotels).mockRejectedValueOnce(new Error('network'));
    await choose(user, 'Откуда', 'Москва');
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Не удалось загрузить каталог');
    expect(within(alert).getByRole('button', { name: 'Повторить' })).toBeInTheDocument();
  });

  it('смена страны сбрасывает чужой курорт и возвращает на первую страницу', async () => {
    const user = userEvent.setup();
    vi.mocked(listSupplyHotels).mockResolvedValue({
      items: [hotelListItem()],
      total: 21,
      page: 1,
      pageSize: 20,
    });

    renderCatalog(
      `/tours?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}&resortId=${RESORT_ANTALYA}&page=2`,
    );
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Египет' }));
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenLastCalledWith(
        expect.objectContaining({
          countryId: COUNTRY_EG,
          page: 1,
        }),
      );
    });
    const last = vi.mocked(listSupplyHotels).mock.calls.at(-1)?.[0];
    expect(last?.resortId).toBeUndefined();
    expect(last?.resortId).not.toBe(RESORT_HURGHADA);
  });

  it('страница дальше последней возвращает к доступной выдаче', async () => {
    vi.mocked(listSupplyHotels).mockImplementation(async (query) => {
      if ((query.page ?? 1) > 2) {
        return { items: [], total: 21, page: query.page ?? 1, pageSize: 20 };
      }
      return {
        items: [hotelListItem()],
        total: 21,
        page: query.page ?? 1,
        pageSize: 20,
      };
    });

    renderCatalog(`/tours?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}&page=9`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(expect.objectContaining({ page: 2 }));
    });
  });
});
