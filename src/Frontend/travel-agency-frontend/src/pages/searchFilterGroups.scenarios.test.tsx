import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import TourCatalogPage from './TourCatalogPage';
import TourDetailPage from './TourDetailPage';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { getSupplyHotel, listSupplyHotels } from '@/api/supplyHotels';
import { readSupplySearch, startSupplySearch } from '@/api/supplySearch';
import { expectNoCatalogRequests, watchApiClient } from '@/test/noCatalogRequests';
import { useAuthStore } from '@/store/authStore';
import { useUIStore } from '@/store/uiStore';
import {
  CITY_MOW,
  COUNTRY_TR,
  HOTEL_WITH_PRICE,
  MEAL_AI,
  countries,
  departureCities,
  hotelCard,
  hotelListItem,
  meals,
  resorts,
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

function HistoryProbe() {
  const navigate = useNavigate();
  return (
    <>
      <button type="button" onClick={() => navigate(-1)}>
        hist-back
      </button>
      <button type="button" onClick={() => navigate(1)}>
        hist-forward
      </button>
    </>
  );
}

function renderApp(path: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[path]}>
        <UrlProbe />
        <HistoryProbe />
        <Routes>
          <Route path="/tours" element={<TourCatalogPage />} />
          <Route path="/tours/:id" element={<TourDetailPage />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

const mediaListeners = new Map<string, Set<() => void>>();

function setViewport(width: number) {
  Object.defineProperty(window, 'innerWidth', { configurable: true, value: width });
  Object.defineProperty(window, 'matchMedia', {
    configurable: true,
    writable: true,
    value: (query: string) => {
      const min = Number(/min-width:\s*(\d+)px/.exec(query)?.[1] ?? 0);
      const max = Number(/max-width:\s*(\d+)px/.exec(query)?.[1] ?? Number.POSITIVE_INFINITY);
      return {
        get matches() {
          return window.innerWidth >= min && window.innerWidth <= max;
        },
        media: query,
        onchange: null,
        addEventListener(_event: string, listener: () => void) {
          const set = mediaListeners.get(query) ?? new Set();
          set.add(listener);
          mediaListeners.set(query, set);
        },
        removeEventListener(_event: string, listener: () => void) {
          mediaListeners.get(query)?.delete(listener);
        },
        addListener() {},
        removeListener() {},
        dispatchEvent() {
          return false;
        },
      };
    },
  });
  for (const listeners of mediaListeners.values()) {
    for (const listener of listeners) listener();
  }
}

function card(title: string) {
  return screen.getByRole('button', { name: new RegExp(`^${title}:`) });
}

function catalogCards() {
  return ['Откуда', 'Куда', 'Когда', 'Кто едет', 'Курорт и страны', 'Звёзды', 'Питание'] as const;
}

function hotelCards() {
  return ['Откуда', 'Когда', 'Кто едет', 'Питание'] as const;
}

describe('карточки фильтров поиска отелей', () => {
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

  it('ТК-1: в каталоге семь свёрнутых карточек с названием и значением, групп #617 нет', async () => {
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    for (const title of catalogCards()) {
      const button = card(title);
      expect(button).toHaveAttribute('aria-expanded', 'false');
      expect(button).toHaveTextContent(title);
    }
    expect(card('Откуда')).toHaveAccessibleName(/Откуда:.*Москва/);
    expect(card('Куда')).toHaveAccessibleName(/Куда:.*Турция/);
    expect(card('Когда')).toHaveAccessibleName(/Когда:.*15/);
    expect(card('Кто едет')).toHaveAccessibleName(/Кто едет:.*2 взрослых/);
    expect(card('Курорт и страны')).toHaveAccessibleName(/Курорт и страны:.*Все курорты|все курорты/);
    expect(card('Звёзды')).toHaveAccessibleName(/Звёзды:.*любые звёзды|Любые/);
    expect(card('Питание')).toHaveAccessibleName(/Питание:.*любое питание|Любое питание/);

    expect(screen.queryByRole('button', { name: /^Направление/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Отель/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Поездка/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Турция' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: '4★' })).not.toBeInTheDocument();
    expect(screen.getByText('Нажмите на любую карточку или начните с «Откуда»')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Сбросить' })).toBeInTheDocument();

    card('Кто едет').focus();
    await userEvent.setup({ advanceTimers: vi.advanceTimersByTime }).tab();
    expect(screen.queryByRole('button', { name: 'Добавить взрослого' })).not.toBeInTheDocument();
  });

  it('ТК-2: на странице отеля четыре свёрнутые карточки, «Сбросить» и «Найти предложения»', async () => {
    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    for (const title of hotelCards()) {
      expect(card(title)).toHaveAttribute('aria-expanded', 'false');
      expect(card(title)).toHaveTextContent(title);
    }
    expect(card('Откуда')).toHaveAccessibleName(/Откуда:.*Москва/);
    expect(card('Когда')).toHaveAccessibleName(/Когда:.*7 ноч/);
    expect(card('Кто едет')).toHaveAccessibleName(/Кто едет:.*2 взрослых/);
    expect(card('Питание')).toHaveAccessibleName(/Питание:.*любое питание|Любое питание/);
    expect(screen.queryByRole('button', { name: /^Поездка/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Куда:/ })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Сбросить' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Найти предложения' })).toBeInTheDocument();
    expect(startSupplySearch).not.toHaveBeenCalled();
  });

  it('ТК-3: выбор 4★ сворачивает «Звёзды» и открывает «Питание», список и адрес обновляются', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(card('Звёзды'));
    expect(card('Звёзды')).toHaveAttribute('aria-expanded', 'true');
    await user.click(screen.getByRole('button', { name: '4★' }));

    expect(card('Звёзды')).toHaveAttribute('aria-expanded', 'false');
    expect(card('Звёзды')).toHaveTextContent(/4★/);
    expect(card('Питание')).toHaveAttribute('aria-expanded', 'true');
    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(expect.objectContaining({ stars: 4, page: 1 }));
    });
    expect(screen.getByTestId('url').textContent).toContain('stars=4');
  });

  it('ТК-4: «Когда» с неделей и ночами переходит дальше только по «Далее»', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(card('Когда'));
    expect(card('Когда')).toHaveAttribute('aria-expanded', 'true');
    await user.click(screen.getByRole('button', { name: 'Следующая неделя' }));
    expect(card('Когда')).toHaveAttribute('aria-expanded', 'true');
    await user.click(screen.getByRole('button', { name: '6–8 ночей' }));
    expect(card('Когда')).toHaveAttribute('aria-expanded', 'true');
    expect(card('Кто едет')).toHaveAttribute('aria-expanded', 'false');

    await user.click(screen.getByRole('button', { name: 'Далее' }));
    expect(card('Когда')).toHaveAttribute('aria-expanded', 'false');
    expect(card('Когда')).toHaveTextContent(/22/);
    expect(card('Когда')).toHaveTextContent(/6/);
    expect(card('Кто едет')).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByText(/Шаг 4 из 7: Кто едет/)).toBeInTheDocument();
  });

  it('ТК-5: открытие другой карточки сворачивает предыдущую, повторное нажатие сворачивает текущую', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.getByTestId('url').textContent).toContain('countryId=');
    });
    const before = screen.getByTestId('url').textContent;

    await user.click(card('Звёзды'));
    expect(card('Звёзды')).toHaveAttribute('aria-expanded', 'true');
    await user.click(card('Кто едет'));
    expect(card('Звёзды')).toHaveAttribute('aria-expanded', 'false');
    expect(card('Кто едет')).toHaveAttribute('aria-expanded', 'true');
    await user.click(card('Кто едет'));
    expect(card('Кто едет')).toHaveAttribute('aria-expanded', 'false');
    expect(screen.getByTestId('url').textContent).toBe(before);
  });

  it('ТК-6: «Сбросить» возвращает условия по правилам #611 и сворачивает все карточки', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp(
      `/tours?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}&weekFrom=2026-06-22&nightsBucket=1&stars=5&adults=3&meals=${MEAL_AI}`,
    );
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(card('Кто едет'));
    const reset = screen.getByRole('button', { name: 'Сбросить' });
    await user.click(reset);
    expect(reset).toHaveFocus();

    await waitFor(() => {
      expect(listSupplyHotels).toHaveBeenCalledWith(
        expect.objectContaining({
          countryId: COUNTRY_TR,
          departureCityId: CITY_MOW,
          weekFrom: nearestCatalogWeek('2026-06-15').monday,
        }),
      );
    });
    expect(vi.mocked(listSupplyHotels).mock.calls.at(-1)?.[0]?.stars).toBeUndefined();
    for (const title of catalogCards()) {
      expect(card(title)).toHaveAttribute('aria-expanded', 'false');
    }
    expect(card('Кто едет')).toHaveTextContent(/2 взрослых/);
    expect(card('Звёзды')).toHaveTextContent(/любые звёзды|Любые/);
  });

  it('ТК-7: условия сохраняются при переходе, возврате, обновлении, «Назад» и «Вперёд», карточки в адрес не пишутся', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp(
      `/tours?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}&weekFrom=2026-06-22&stars=4&adults=3&meals=${MEAL_AI}`,
    );
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(screen.getByTestId('url').textContent).not.toMatch(/card|expanded|filterCard|step/i);

    await user.click(card('Звёзды'));
    expect(screen.getByTestId('url').textContent).not.toMatch(/card|expanded|filterCard/i);

    await user.click(screen.getAllByRole('link', { name: 'Sunrise Resort' })[0]!);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(card('Кто едет')).toHaveTextContent(/3 взрослых/);
    expect(card('Питание')).toHaveTextContent(/Всё включено|всё включено/);
    expect(startSupplySearch).not.toHaveBeenCalled();

    await user.click(screen.getByRole('link', { name: 'Каталог' }));
    expect(await screen.findByRole('heading', { name: 'Каталог отелей' })).toBeInTheDocument();
    expect(screen.getByTestId('url').textContent).toContain('stars=4');
    expect(screen.getByTestId('url').textContent).toContain('adults=3');

    const saved = screen.getByTestId('url').textContent ?? '/tours';
    const reloaded = renderApp(saved);
    expect(await screen.findAllByRole('heading', { name: 'Sunrise Resort' })).not.toHaveLength(0);
    expect(screen.getAllByTestId('url').at(-1)?.textContent).toContain('stars=4');
    reloaded.unmount();

    await user.click(screen.getAllByRole('link', { name: 'Sunrise Resort' }).at(-1)!);
    expect(await screen.findAllByRole('heading', { name: 'Sunrise Resort' })).not.toHaveLength(0);
    await user.click(screen.getByRole('button', { name: 'hist-back' }));
    expect(await screen.findByRole('heading', { name: 'Каталог отелей' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'hist-forward' }));
    expect(await screen.findByRole('heading', { name: 'Поиск предложений' })).toBeInTheDocument();
    expectNoCatalogRequests();
  });

  it('ТК-8: Enter открывает карточку, Escape сворачивает её и возвращает фокус', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    const stars = card('Звёзды');
    stars.focus();
    await user.keyboard('{Enter}');
    expect(stars).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('button', { name: '4★' })).toBeInTheDocument();
    await waitFor(() => {
      expect(document.activeElement).not.toBe(stars);
    });
    await user.keyboard('{Escape}');
    expect(card('Звёзды')).toHaveAttribute('aria-expanded', 'false');
    await waitFor(() => {
      expect(card('Звёзды')).toHaveFocus();
    });

    card('Звёзды').focus();
    await user.keyboard(' ');
    expect(card('Звёзды')).toHaveAttribute('aria-expanded', 'true');
  });

  it('Escape из календаря сворачивает «Когда» и возвращает фокус на карточку', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(card('Когда'));
    const day = screen.getByRole('gridcell', { name: '22 июня 2026' });
    day.focus();
    expect(day).toHaveFocus();
    await user.keyboard('{Escape}');
    expect(card('Когда')).toHaveAttribute('aria-expanded', 'false');
    await waitFor(() => {
      expect(card('Когда')).toHaveFocus();
    });
  });

  it('«Далее» на последней карточке сворачивает её и возвращает фокус', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(card('Питание'));
    await user.click(screen.getByRole('button', { name: 'Далее' }));
    expect(card('Питание')).toHaveAttribute('aria-expanded', 'false');
    await waitFor(() => {
      expect(card('Питание')).toHaveFocus();
    });
  });

  it('ТК-9: на телефоне карточки во всю ширину, нижней панели нет, содержимое внутри карточки', async () => {
    setViewport(390);
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    expect(screen.queryByRole('button', { name: /Фильтры/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('dialog', { name: 'Фильтры' })).not.toBeInTheDocument();
    for (const title of catalogCards()) {
      expect(card(title)).toHaveAttribute('aria-expanded', 'false');
    }
    expect(screen.queryByRole('button', { name: 'Турция' })).not.toBeInTheDocument();

    await user.click(card('Когда'));
    const when = card('Когда');
    expect(when).toHaveAttribute('aria-expanded', 'true');
    const host = when.closest('[data-filter-card]') ?? when.parentElement;
    expect(host).toBeTruthy();
    expect(within(host as HTMLElement).getByRole('button', { name: 'Следующая неделя' })).toBeInTheDocument();
    expect(within(host as HTMLElement).getByRole('button', { name: 'Далее' })).toBeInTheDocument();
    expect(document.querySelector('[data-filter-editor]')).toBeNull();
  });

  it('на планшете панель открытой карточки стоит сразу под её визуальным рядом', async () => {
    setViewport(768);
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(card('Откуда'));
    const fromEditor = document.querySelector('[data-filter-editor="from"]');
    const whenCard = document.querySelector('[data-filter-card="when"]');
    expect(fromEditor).toBeTruthy();
    expect(whenCard).toBeTruthy();
    expect(fromEditor!.compareDocumentPosition(whenCard!) & Node.DOCUMENT_POSITION_FOLLOWING).toBe(
      Node.DOCUMENT_POSITION_FOLLOWING,
    );

    await user.click(card('Курорт и страны'));
    const resortEditor = document.querySelector('[data-filter-editor="resort"]');
    const starsCard = document.querySelector('[data-filter-card="stars"]');
    const resortCard = document.querySelector('[data-filter-card="resort"]');
    expect(resortEditor).toBeTruthy();
    expect(resortCard!.compareDocumentPosition(resortEditor!) & Node.DOCUMENT_POSITION_FOLLOWING).toBe(
      Node.DOCUMENT_POSITION_FOLLOWING,
    );
    expect(resortEditor!.compareDocumentPosition(starsCard!) & Node.DOCUMENT_POSITION_FOLLOWING).toBe(
      Node.DOCUMENT_POSITION_FOLLOWING,
    );
  });

  it('на планшете страница отеля открывает панель сразу под рядом карточки «Когда»', async () => {
    setViewport(768);
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(card('Когда'));
    const editor = document.querySelector('[data-filter-editor="when"]');
    const whoCard = document.querySelector('[data-filter-card="who"]');
    const whenCard = document.querySelector('[data-filter-card="when"]');
    expect(editor).toBeTruthy();
    expect(whenCard!.compareDocumentPosition(editor!) & Node.DOCUMENT_POSITION_FOLLOWING).toBe(
      Node.DOCUMENT_POSITION_FOLLOWING,
    );
    expect(editor!.compareDocumentPosition(whoCard!) & Node.DOCUMENT_POSITION_FOLLOWING).toBe(
      Node.DOCUMENT_POSITION_FOLLOWING,
    );
  });

  it('смена ширины через 1024 не сбрасывает начатый выбор дат в открытой карточке «Когда»', async () => {
    setViewport(1280);
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(card('Когда'));
    const day = screen.getByRole('gridcell', { name: '25 июня 2026' });
    await user.click(day);
    expect(day.className).toContain('bg-primary');
    day.focus();

    act(() => {
      setViewport(768);
    });
    expect(card('Когда')).toHaveAttribute('aria-expanded', 'true');
    const kept = screen.getByRole('gridcell', { name: '25 июня 2026' });
    expect(kept.className).toContain('bg-primary');
    expect(kept).toHaveFocus();
    const editor = document.querySelector('[data-filter-editor="when"]');
    const whoCard = document.querySelector('[data-filter-card="who"]');
    expect(editor!.compareDocumentPosition(whoCard!) & Node.DOCUMENT_POSITION_FOLLOWING).toBe(
      Node.DOCUMENT_POSITION_FOLLOWING,
    );
  });
});
