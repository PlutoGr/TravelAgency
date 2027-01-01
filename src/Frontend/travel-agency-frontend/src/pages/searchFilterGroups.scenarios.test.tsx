import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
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
  COUNTRY_EG,
  COUNTRY_TR,
  HOTEL_WITH_PRICE,
  MEAL_AI,
  SEARCH_ID,
  countries,
  departureCities,
  hotelCard,
  hotelListItem,
  meals,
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

function scope(root?: HTMLElement) {
  return within(root ?? document.body);
}

function fieldButton(name: string, root?: HTMLElement) {
  return scope(root).getByRole('button', { name: new RegExp(`^${name}:`) });
}

function groupHeader(name: string, root?: HTMLElement) {
  return scope(root).getByRole('button', { name: new RegExp(`^${name}`) });
}

function expectLabelAbove(label: string, root: ParentNode = document.body) {
  const labels = Array.from(root.querySelectorAll('label, span, p')).filter((node) => node.textContent === label);
  expect(labels.length).toBeGreaterThan(0);
  const field = fieldButton(label, root instanceof HTMLElement ? root : undefined);
  expect(field).not.toHaveTextContent(label);
  expect(field.getAttribute('aria-label') ?? field.textContent ?? '').toMatch(new RegExp(label));
  expect(field.getAttribute('aria-label') ?? '').toMatch(/:/);
}

async function closeDates(user: ReturnType<typeof userEvent.setup>) {
  await user.click(fieldButton('Даты и ночи'));
}

async function closeGuests(user: ReturnType<typeof userEvent.setup>) {
  await user.click(fieldButton('Туристы'));
}

describe('группы фильтров поиска отелей', () => {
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

  it('ТК-1: в каталоге у полей название над рамкой, доступное имя содержит название и значение', async () => {
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    for (const label of ['Откуда', 'Куда', 'Курорт', 'Даты и ночи']) {
      expectLabelAbove(label);
    }
    expect(fieldButton('Откуда')).toHaveAccessibleName(/Откуда:.*Москва/);
    expect(fieldButton('Куда')).toHaveAccessibleName(/Куда:.*Турция/);
    expect(fieldButton('Курорт')).toHaveAccessibleName(/Курорт:.*Все курорты/);
    expect(fieldButton('Даты и ночи')).toHaveAccessibleName(/Даты и ночи:.*15/);
    expect(screen.queryByRole('button', { name: /Туристы и питание/ })).not.toBeInTheDocument();
  });

  it('ТК-2: в каталоге видны «Направление» и «Когда», «Кто едет» и «Отель» свёрнуты со сводкой', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    expect(groupHeader('Направление')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Когда')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Кто едет')).toHaveAttribute('aria-expanded', 'false');
    expect(groupHeader('Отель')).toHaveAttribute('aria-expanded', 'false');
    expect(groupHeader('Направление')).toHaveAccessibleName('Направление');
    expect(groupHeader('Когда')).toHaveAccessibleName('Когда');
    expect(groupHeader('Направление')).not.toHaveTextContent(/Москва/);
    expect(groupHeader('Когда')).not.toHaveTextContent(/любая длительность/);
    expect(groupHeader('Кто едет')).toHaveTextContent(/2 взрослых/);
    expect(groupHeader('Отель')).toHaveTextContent(/любые звёзды/);
    expect(groupHeader('Отель')).toHaveTextContent(/любое питание/);
    expect(screen.getByRole('button', { name: 'Турция' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Сбросить' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Туристы:/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: '5★' })).not.toBeInTheDocument();

    const who = groupHeader('Кто едет');
    who.focus();
    await user.tab();
    expect(screen.queryByRole('button', { name: /^Туристы:/ })).not.toBeInTheDocument();
    expect(document.activeElement).not.toHaveAccessibleName(/^Туристы:/);
  });

  it('ТК-3: после дат раскрывается «Кто едет», после туристов «Отель», ранее открытые группы не сворачиваются', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(fieldButton('Даты и ночи'));
    await user.click(screen.getByRole('button', { name: 'Следующая неделя' }));
    await closeDates(user);
    expect(groupHeader('Кто едет')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Направление')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Когда')).toHaveAttribute('aria-expanded', 'true');
    expect(fieldButton('Туристы')).toBeInTheDocument();

    await user.click(fieldButton('Туристы'));
    await user.click(screen.getByRole('button', { name: 'Добавить взрослого' }));
    await closeGuests(user);
    expect(groupHeader('Отель')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Кто едет')).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('button', { name: '5★' })).toBeInTheDocument();

    await user.click(groupHeader('Кто едет'));
    expect(groupHeader('Кто едет')).toHaveAttribute('aria-expanded', 'false');
    await user.click(fieldButton('Даты и ночи'));
    await user.click(screen.getByRole('button', { name: 'Эта неделя' }));
    await closeDates(user);
    expect(groupHeader('Кто едет')).toHaveAttribute('aria-expanded', 'false');
  });

  it('ТК-4: группы открываются и закрываются в любом порядке, условия и адрес не меняются', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.getByTestId('url').textContent).toContain('countryId=');
    });
    const before = screen.getByTestId('url').textContent;

    await user.click(groupHeader('Отель'));
    expect(groupHeader('Отель')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Отель')).toHaveAccessibleName('Отель');
    expect(groupHeader('Отель')).not.toHaveTextContent(/любые звёзды/);
    await user.click(groupHeader('Кто едет'));
    expect(groupHeader('Кто едет')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Кто едет')).toHaveAccessibleName('Кто едет');
    expect(groupHeader('Кто едет')).not.toHaveTextContent(/2 взрослых/);
    expect(groupHeader('Отель')).toHaveAttribute('aria-expanded', 'true');
    await user.click(groupHeader('Отель'));
    expect(groupHeader('Отель')).toHaveAttribute('aria-expanded', 'false');
    expect(groupHeader('Кто едет')).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByTestId('url').textContent).toBe(before);
    expect(fieldButton('Откуда')).toHaveAccessibleName(/Москва/);
  });

  it('ТК-5: свёрнутый «Отель» показывает выбранные звёзды и питание, адрес хранит значения', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(groupHeader('Отель'));
    await user.click(screen.getByRole('button', { name: '4★' }));
    await user.click(screen.getByRole('button', { name: 'Всё включено' }));
    await user.click(groupHeader('Отель'));

    expect(groupHeader('Отель')).toHaveAttribute('aria-expanded', 'false');
    expect(groupHeader('Отель')).toHaveTextContent(/4★/);
    expect(groupHeader('Отель')).toHaveTextContent(/Всё включено|всё включено/);
    await waitFor(() => {
      expect(screen.getByTestId('url').textContent).toContain('stars=4');
    });
    expect(screen.getByTestId('url').textContent).toContain(`meals=${MEAL_AI}`);
  });

  it('ТК-6: «Сбросить» возвращает условия по правилам #611 и сворачивает группы к состоянию по умолчанию', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp(
      `/tours?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}&weekFrom=2026-06-22&nightsBucket=1&stars=5&adults=3&meals=${MEAL_AI}`,
    );
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(groupHeader('Кто едет'));
    await user.click(groupHeader('Отель'));
    await user.click(screen.getByRole('button', { name: 'Сбросить' }));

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
    expect(groupHeader('Направление')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Когда')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Кто едет')).toHaveAttribute('aria-expanded', 'false');
    expect(groupHeader('Отель')).toHaveAttribute('aria-expanded', 'false');
    expect(groupHeader('Кто едет')).toHaveTextContent(/2 взрослых/);
  });

  it('ТК-7: на телефоне в панели раскрыто «Направление», остальные группы свёрнуты со сводкой', async () => {
    setViewport(390);
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /Фильтры/ }));
    const sheet = await screen.findByRole('dialog', { name: 'Фильтры' });
    expect(within(sheet).getByRole('button', { name: /^Направление/ })).toHaveAttribute('aria-expanded', 'true');
    expect(within(sheet).getByRole('button', { name: 'Направление' })).toHaveAccessibleName('Направление');
    expect(within(sheet).getByRole('button', { name: /^Когда/ })).toHaveAttribute('aria-expanded', 'false');
    expect(within(sheet).getByRole('button', { name: /^Кто едет/ })).toHaveAttribute('aria-expanded', 'false');
    expect(within(sheet).getByRole('button', { name: /^Отель/ })).toHaveAttribute('aria-expanded', 'false');
    expect(within(sheet).getByRole('button', { name: /^Когда/ })).toHaveTextContent(/15/);
    expect(within(sheet).getByRole('button', { name: /^Кто едет/ })).toHaveTextContent(/2 взрослых/);
    expectLabelAbove('Откуда', sheet);
    expect(within(sheet).getByRole('button', { name: 'Сбросить' })).toBeInTheDocument();
    expect(within(sheet).getByRole('button', { name: 'Показать отели' })).toBeInTheDocument();
    expect(within(sheet).queryByRole('button', { name: /^Даты и ночи:/ })).not.toBeInTheDocument();
  });

  it('ТК-8: закрытие панели отменяет правки, применение пишет адрес, повторное открытие раскрывает только первую группу', async () => {
    setViewport(390);
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /Фильтры/ }));
    const sheet = await screen.findByRole('dialog', { name: 'Фильтры' });
    await user.click(within(sheet).getByRole('button', { name: 'Египет' }));
    await user.click(within(sheet).getByRole('button', { name: 'Закрыть' }));
    expect(listSupplyHotels).not.toHaveBeenCalledWith(expect.objectContaining({ countryId: COUNTRY_EG }));
    expect(screen.getByText('Москва, Турция')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /Фильтры/ }));
    const sheetAgain = await screen.findByRole('dialog', { name: 'Фильтры' });
    expect(within(sheetAgain).getByRole('button', { name: /^Направление/ })).toHaveAttribute('aria-expanded', 'true');
    expect(within(sheetAgain).getByRole('button', { name: /^Когда/ })).toHaveAttribute('aria-expanded', 'false');
    await user.click(within(sheetAgain).getByRole('button', { name: 'Египет' }));
    await user.click(within(sheetAgain).getByRole('button', { name: 'Показать отели' }));
    await waitFor(() => {
      expect(screen.getByTestId('url').textContent).toContain('countryId=');
    });
    expect(screen.getByTestId('url').textContent).not.toContain('group');
  });

  it('ТК-9: на странице отеля видна «Поездка», «Питание» свёрнуто, раскрытие не запускает поиск', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp(`/tours/${HOTEL_WITH_PRICE}?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}`);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    expect(groupHeader('Поездка')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Поездка')).toHaveAccessibleName('Поездка');
    expect(groupHeader('Поездка')).not.toHaveTextContent(/Москва/);
    expect(groupHeader('Питание')).toHaveAttribute('aria-expanded', 'false');
    expect(groupHeader('Питание')).toHaveTextContent(/любое питание/);
    expectLabelAbove('Откуда');
    expectLabelAbove('Даты и ночи');
    expectLabelAbove('Туристы');
    expect(screen.queryByRole('button', { name: 'Всё включено' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Найти предложения' })).toBeInTheDocument();

    await user.click(groupHeader('Питание'));
    expect(groupHeader('Питание')).toHaveAttribute('aria-expanded', 'true');
    expect(groupHeader('Питание')).toHaveAccessibleName('Питание');
    expect(groupHeader('Питание')).not.toHaveTextContent(/любое питание/);
    await user.click(screen.getByRole('button', { name: 'Всё включено' }));
    expect(startSupplySearch).not.toHaveBeenCalled();
    expect(screen.getByTestId('url').textContent).toContain(`meals=${MEAL_AI}`);
  });

  it('ТК-10: на телефоне страница отеля открывает панель с «Поездка», поиск идёт из панели', async () => {
    setViewport(390);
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
    expect(screen.getByRole('button', { name: /Фильтры/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Сбросить' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Найти предложения' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /Фильтры/ }));
    const sheet = await screen.findByRole('dialog', { name: 'Фильтры' });
    expect(within(sheet).getByRole('button', { name: /^Поездка/ })).toHaveAttribute('aria-expanded', 'true');
    expect(within(sheet).getByRole('button', { name: 'Поездка' })).toHaveAccessibleName('Поездка');
    expect(within(sheet).getByRole('button', { name: /^Питание/ })).toHaveAttribute('aria-expanded', 'false');
    expectLabelAbove('Даты и ночи', sheet);
    await user.click(within(sheet).getByRole('button', { name: /^Питание/ }));
    await user.click(within(sheet).getByRole('button', { name: 'Всё включено' }));
    await user.click(within(sheet).getByRole('button', { name: 'Найти предложения' }));

    await waitFor(() => {
      expect(startSupplySearch).toHaveBeenCalledWith(expect.objectContaining({ meals: [MEAL_AI] }));
    });
  });

  it('ТК-11: условия сохраняются при переходе, возврате, обновлении, «Назад» и «Вперёд», группы в адрес не пишутся', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp(
      `/tours?countryId=${COUNTRY_TR}&departureCityId=${CITY_MOW}&weekFrom=2026-06-22&stars=4&adults=3&meals=${MEAL_AI}`,
    );
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(screen.getByTestId('url').textContent).not.toMatch(/group|expanded|who|hotelGroup/i);

    await user.click(groupHeader('Отель'));
    expect(screen.getByTestId('url').textContent).not.toMatch(/group|expanded/i);

    await user.click(screen.getAllByRole('link', { name: 'Sunrise Resort' })[0]!);
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();
    expect(fieldButton('Туристы')).toHaveTextContent(/3 взрослых/);
    expect(groupHeader('Питание')).toHaveTextContent(/Всё включено|всё включено/);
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

  it('ТК-12: Enter и Пробел переключают группу, фокус остаётся на заголовке', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    const hotel = groupHeader('Отель');
    hotel.focus();
    await user.keyboard('{Enter}');
    expect(hotel).toHaveAttribute('aria-expanded', 'true');
    expect(hotel).toHaveAccessibleName('Отель');
    expect(hotel).not.toHaveTextContent(/любые звёзды/);
    expect(hotel).toHaveFocus();
    await user.keyboard(' ');
    expect(hotel).toHaveAttribute('aria-expanded', 'false');
    expect(hotel).toHaveTextContent(/любые звёзды/);
    expect(hotel).toHaveFocus();
    expect(hotel).toHaveAttribute('aria-controls');
  });

  it('нажатие на следующую группу при открытом окне дат оставляет группу раскрытой', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(fieldButton('Даты и ночи'));
    await user.click(screen.getByRole('button', { name: 'Следующая неделя' }));
    const who = groupHeader('Кто едет');
    await user.pointer({ keys: '[MouseLeft>]', target: who });
    await new Promise((resolve) => {
      window.setTimeout(resolve, 40);
    });
    await user.pointer({ keys: '[/MouseLeft]', target: who });
    expect(groupHeader('Кто едет')).toHaveAttribute('aria-expanded', 'true');
    expect(fieldButton('Туристы')).toBeInTheDocument();
  });

  it('сворачивание группы с клавиатуры закрывает окно дат', async () => {
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(fieldButton('Даты и ночи'));
    expect(screen.getByRole('dialog', { name: 'Даты и ночи' })).toBeInTheDocument();
    groupHeader('Когда').focus();
    await user.keyboard('{Enter}');
    expect(groupHeader('Когда')).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('dialog', { name: 'Даты и ночи' })).not.toBeInTheDocument();
  });

  it('сброс нижней панели закрывает раскрытый редактор дат', async () => {
    setViewport(390);
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    renderApp('/tours');
    expect(await screen.findByRole('heading', { name: 'Sunrise Resort' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /Фильтры/ }));
    const sheet = await screen.findByRole('dialog', { name: 'Фильтры' });
    await user.click(within(sheet).getByRole('button', { name: /^Когда/ }));
    await user.click(within(sheet).getByRole('button', { name: /^Даты и ночи:/ }));
    expect(within(sheet).getByRole('button', { name: 'Следующая неделя' })).toBeInTheDocument();
    await user.click(within(sheet).getByRole('button', { name: 'Сбросить' }));
    expect(within(sheet).getByRole('button', { name: /^Когда/ })).toHaveAttribute('aria-expanded', 'false');
    await user.click(within(sheet).getByRole('button', { name: /^Когда/ }));
    expect(within(sheet).queryByRole('button', { name: 'Следующая неделя' })).not.toBeInTheDocument();
  });
});
