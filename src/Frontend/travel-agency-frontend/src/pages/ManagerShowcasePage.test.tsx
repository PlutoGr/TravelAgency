import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import type { User } from '@/types';
import { RIGHT } from '@/domain/rights';
import { useAuthStore } from '@/store/authStore';
import { addCalendarDays } from '@/utils/homeCalendar';
import ManagerShowcasePage from './ManagerShowcasePage';
import {
  acceptShowcaseSuggestion,
  createShowcaseDirection,
  disableShowcaseDirection,
  enableShowcaseDirection,
  listShowcaseDirections,
  listShowcaseLog,
  listShowcaseSuggestions,
  rejectShowcaseSuggestion,
  reorderShowcaseDirections,
  updateShowcaseDirection,
} from '@/api/showcase';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { useShowcaseCounterStore } from '@/store/showcaseCounterStore';

vi.mock('@/utils/homeCalendar', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/utils/homeCalendar')>();
  return { ...actual, moscowToday: () => '2026-06-15' };
});

vi.mock('@/api/showcase', () => ({
  listShowcaseDirections: vi.fn(),
  listShowcaseSuggestions: vi.fn(),
  createShowcaseDirection: vi.fn(),
  updateShowcaseDirection: vi.fn(),
  reorderShowcaseDirections: vi.fn(),
  enableShowcaseDirection: vi.fn(),
  disableShowcaseDirection: vi.fn(),
  acceptShowcaseSuggestion: vi.fn(),
  rejectShowcaseSuggestion: vi.fn(),
  listShowcaseLog: vi.fn(),
  showcaseErrorMessage: (error: unknown, fallback: string) => {
    const detail =
      error && typeof error === 'object' && 'response' in error
        ? (error as { response?: { data?: { detail?: string } } }).response?.data?.detail
        : undefined;
    return detail || fallback;
  },
  showcaseErrorStatus: (error: unknown) => {
    if (error && typeof error === 'object' && 'response' in error) {
      return (error as { response?: { status?: number } }).response?.status ?? 0;
    }
    return 0;
  },
}));

vi.mock('@/api/supplyDictionaries', () => ({
  getSupplyDictionary: vi.fn(),
}));

vi.mock('react-hot-toast', () => ({
  default: { error: vi.fn(), success: vi.fn() },
}));

const COUNTRY_TR = '11111111-1111-1111-1111-111111111111';
const COUNTRY_EG = '22222222-2222-2222-2222-222222222222';
const CITY_MOW = '33333333-3333-3333-3333-333333333333';
const CITY_LED = '44444444-4444-4444-4444-444444444444';
const RESORT_AYT = '55555555-5555-5555-5555-555555555555';
const RESORT_HRG = '66666666-6666-6666-6666-666666666666';
const SOURCE_A = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const SOURCE_B = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';
const DIR_1 = 'd1111111-1111-1111-1111-111111111111';
const DIR_2 = 'd2222222-2222-2222-2222-222222222222';
const DIR_3 = 'd3333333-3333-3333-3333-333333333333';
const SUG_ADD = 's1111111-1111-1111-1111-111111111111';
const SUG_OFF = 's2222222-2222-2222-2222-222222222222';
const USER_ID = 'manager-showcase';

const TODAY = '2026-06-15';
const DEFAULT_TO = addCalendarDays(TODAY, 14);

function manager(): User {
  return {
    id: USER_ID,
    email: 'manager@example.com',
    firstName: 'Мария',
    lastName: 'Лебедева',
    phone: '',
    role: 'manager',
    rights: [RIGHT.showcase],
    createdAt: '2026-01-01T00:00:00Z',
  };
}

function signIn(user: User = manager()) {
  useAuthStore.setState({
    user,
    isAuthenticated: true,
    isLoading: false,
    profileUnread: false,
  });
}

function direction(overrides: Record<string, unknown> = {}) {
  return {
    id: DIR_1,
    sourceId: null,
    countryId: COUNTRY_TR,
    departureCityId: CITY_MOW,
    resortId: null,
    departureFrom: TODAY,
    departureTo: DEFAULT_TO,
    enabled: true,
    validUntil: null,
    position: 1,
    origin: 'manual',
    note: 'Зимние каникулы',
    state: 'active',
    stateLabel: 'Обновляется',
    lastUpdatedAt: '2026-06-15T05:10:00Z',
    hotelsWithPrice: 12,
    requestsUsedToday: 40,
    backgroundShare: 0.2,
    waiting: false,
    ...overrides,
  };
}

function budgets() {
  return [
    {
      sourceId: SOURCE_A,
      dailyLimit: 3000,
      backgroundLimit: 750,
      backgroundUsed: 200,
      backgroundRemaining: 550,
    },
    {
      sourceId: SOURCE_B,
      dailyLimit: 1000,
      backgroundLimit: 250,
      backgroundUsed: 50,
      backgroundRemaining: 200,
    },
  ];
}

function dictionaries() {
  vi.mocked(getSupplyDictionary).mockImplementation(async (kind: string) => {
    if (kind === 'countries') {
      return [
        { id: COUNTRY_TR, name: 'Турция', parentId: null },
        { id: COUNTRY_EG, name: 'Египет', parentId: null },
      ];
    }
    if (kind === 'departure-cities') {
      return [
        { id: CITY_MOW, name: 'Москва', parentId: null },
        { id: CITY_LED, name: 'Санкт-Петербург', parentId: null },
      ];
    }
    return [
      { id: RESORT_AYT, name: 'Анталья', parentId: COUNTRY_TR },
      { id: RESORT_HRG, name: 'Хургада', parentId: COUNTRY_EG },
    ];
  });
}

function renderPage() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <ManagerShowcasePage />
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

async function choose(user: ReturnType<typeof userEvent.setup>, label: string, query: string, option: string) {
  const field = await screen.findByRole('combobox', { name: label });
  await user.clear(field);
  await user.type(field, query);
  await user.click(await screen.findByRole('option', { name: option }));
}

describe('вкладка «Витрина»', () => {
  beforeEach(() => {
    signIn();
    useShowcaseCounterStore.setState({ count: 0 });
    dictionaries();
    vi.mocked(listShowcaseDirections).mockReset();
    vi.mocked(listShowcaseSuggestions).mockReset();
    vi.mocked(listShowcaseLog).mockReset();
    vi.mocked(createShowcaseDirection).mockReset();
    vi.mocked(updateShowcaseDirection).mockReset();
    vi.mocked(reorderShowcaseDirections).mockReset();
    vi.mocked(enableShowcaseDirection).mockReset();
    vi.mocked(disableShowcaseDirection).mockReset();
    vi.mocked(acceptShowcaseSuggestion).mockReset();
    vi.mocked(rejectShowcaseSuggestion).mockReset();
    vi.mocked(listShowcaseDirections).mockResolvedValue({
      items: [
        direction(),
        direction({
          id: DIR_2,
          countryId: COUNTRY_EG,
          resortId: RESORT_HRG,
          origin: 'suggested',
          state: 'waiting',
          stateLabel: 'Ждёт очереди',
          position: 2,
          enabled: true,
        }),
        direction({
          id: DIR_3,
          departureCityId: CITY_LED,
          enabled: false,
          state: 'expired',
          stateLabel: 'Отключено по сроку',
          validUntil: addCalendarDays(TODAY, -1),
          position: 3,
        }),
      ],
      budgets: budgets(),
    });
    vi.mocked(listShowcaseSuggestions).mockResolvedValue([]);
    vi.mocked(listShowcaseLog).mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
  });

  it('ТК-2 показывает направления по порядку, бюджеты источников и отметку принятого', async () => {
    renderPage();

    expect(await screen.findByRole('heading', { name: 'Витрина' })).toBeInTheDocument();
    const rows = await screen.findAllByTestId(/direction-row-/);
    expect(rows.map((row) => row.getAttribute('data-testid'))).toEqual([
      `direction-row-${DIR_1}`,
      `direction-row-${DIR_2}`,
      `direction-row-${DIR_3}`,
    ]);
    expect(within(rows[0]).getByText(/Турция/)).toBeInTheDocument();
    expect(within(rows[0]).getByText(/Москва/)).toBeInTheDocument();
    expect(within(rows[0]).getByText('Обновляется')).toBeInTheDocument();
    expect(within(rows[0]).getByText(/Отелей с ценой: 12/)).toBeInTheDocument();
    expect(within(rows[0]).getByText(/20%/)).toBeInTheDocument();
    expect(within(rows[1]).getByText('Принято из предложений')).toBeInTheDocument();
    expect(within(rows[1]).getByText(/Хургада/)).toBeInTheDocument();
    expect(within(rows[2]).getByText('Отключено по сроку')).toBeInTheDocument();
    expect(screen.getByText(/Источник 1/)).toBeInTheDocument();
    expect(screen.getByText(/Источник 2/)).toBeInTheDocument();
    expect(screen.getByText(/3[\s\u00a0]?000/)).toBeInTheDocument();
    expect(screen.getAllByText(/выше в списке/).length).toBeGreaterThan(0);
  });

  it('ТК-3 сохраняет выбранные справочники и даты по умолчанию', async () => {
    const user = userEvent.setup();
    vi.mocked(createShowcaseDirection).mockResolvedValue(direction({ id: 'new-id' }));
    renderPage();
    await screen.findByRole('heading', { name: 'Витрина' });
    await user.click(screen.getByRole('button', { name: 'Добавить направление' }));

    expect(await screen.findByRole('heading', { name: 'Новое направление' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Даты вылета, с/ })).toHaveTextContent('15 июня 2026');
    expect(screen.getByRole('button', { name: /Даты вылета, по/ })).toHaveTextContent('29 июня 2026');

    await choose(user, 'Страна', 'Ту', 'Турция');
    await user.click(screen.getByRole('combobox', { name: 'Курорт (необязательно)' }));
    expect(await screen.findByRole('option', { name: 'Анталья' })).toBeInTheDocument();
    expect(screen.queryByRole('option', { name: 'Хургада' })).not.toBeInTheDocument();

    await choose(user, 'Город вылета', 'Мос', 'Москва');
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));

    await waitFor(() => {
      expect(createShowcaseDirection).toHaveBeenCalledWith(
        expect.objectContaining({
          countryId: COUNTRY_TR,
          departureCityId: CITY_MOW,
          sourceId: null,
          resortId: null,
          departureFrom: TODAY,
          departureTo: DEFAULT_TO,
        }),
      );
    });
  });

  it('ТК-4 не сохраняет свободный текст и считает пустой курорт всеми курортами', async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole('heading', { name: 'Витрина' });
    await user.click(screen.getByRole('button', { name: 'Добавить направление' }));
    await screen.findByRole('heading', { name: 'Новое направление' });

    await user.type(screen.getByRole('combobox', { name: 'Страна' }), 'Турция');
    await user.type(screen.getByRole('combobox', { name: 'Город вылета' }), 'Москва');
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));

    expect(await screen.findAllByText(/списка/)).not.toHaveLength(0);
    expect(createShowcaseDirection).not.toHaveBeenCalled();

    await choose(user, 'Страна', 'Ту', 'Турция');
    await user.type(screen.getByRole('combobox', { name: 'Страна' }), 'x');
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));
    expect(createShowcaseDirection).not.toHaveBeenCalled();
  });

  it('ТК-5 показывает ошибки дат и заметки и не отправляет форму', async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole('heading', { name: 'Витрина' });
    await user.click(screen.getByRole('button', { name: 'Добавить направление' }));
    await screen.findByRole('heading', { name: 'Новое направление' });
    await choose(user, 'Страна', 'Ту', 'Турция');
    await choose(user, 'Город вылета', 'Мос', 'Москва');

    await user.click(screen.getByRole('button', { name: /Даты вылета, по/ }));
    await user.click(await screen.findByRole('gridcell', { name: '14 июня 2026' }));
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));
    expect(await screen.findByText(/раньше/)).toBeInTheDocument();
    expect(createShowcaseDirection).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: /Даты вылета, по/ }));
    const nextMonth = screen.queryByRole('button', { name: 'Следующий месяц' });
    if (nextMonth) {
      await user.click(nextMonth);
      await user.click(nextMonth);
      await user.click(nextMonth);
    }
    const far = screen.queryByRole('gridcell', { name: '16 сентября 2026' });
    if (far) await user.click(far);
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));
    expect(createShowcaseDirection).not.toHaveBeenCalled();

    fireEvent.change(screen.getByLabelText('Заметка'), { target: { value: 'я'.repeat(301) } });
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));
    expect(await screen.findByText(/300/)).toBeInTheDocument();
    expect(createShowcaseDirection).not.toHaveBeenCalled();
  });

  it('ТК-6 при изменении отправляет все редактируемые поля и очищает срок и заметку', async () => {
    const user = userEvent.setup();
    vi.mocked(listShowcaseDirections).mockResolvedValue({
      items: [
        direction({
          resortId: RESORT_AYT,
          validUntil: addCalendarDays(TODAY, 10),
          note: 'Старая заметка',
        }),
      ],
      budgets: budgets(),
    });
    vi.mocked(updateShowcaseDirection).mockResolvedValue(direction());
    renderPage();
    await screen.findByRole('heading', { name: 'Витрина' });
    await user.click(await screen.findByRole('button', { name: 'Изменить' }));

    expect(await screen.findByRole('heading', { name: 'Изменить направление' })).toBeInTheDocument();
    expect(screen.getByText('Турция')).toBeInTheDocument();
    expect(screen.getByText('Москва')).toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Страна' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('combobox', { name: 'Курорт (необязательно)' }));
    await user.click(await screen.findByRole('option', { name: 'Все курорты страны' }));
    await user.click(screen.getByRole('button', { name: 'Очистить срок' }));
    await user.clear(screen.getByLabelText('Заметка'));
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));

    await waitFor(
      () => {
        expect(updateShowcaseDirection).toHaveBeenCalledWith(DIR_1, {
          resortId: null,
          departureFrom: TODAY,
          departureTo: DEFAULT_TO,
          validUntil: null,
          note: null,
          enabled: true,
        });
      },
      { timeout: 3000 },
    );
  });

  it('ТК-7 оставляет форму при 400 и 409 и показывает «Нет доступа» при 403', async () => {
    const user = userEvent.setup();
    vi.mocked(createShowcaseDirection).mockRejectedValue({
      response: { status: 409, data: { detail: 'Такое направление уже есть.' } },
    });
    renderPage();
    await screen.findByRole('heading', { name: 'Витрина' });
    await user.click(screen.getByRole('button', { name: 'Добавить направление' }));
    await choose(user, 'Страна', 'Ту', 'Турция');
    await choose(user, 'Город вылета', 'Мос', 'Москва');
    await user.click(screen.getByRole('button', { name: 'Сохранить' }));

    expect(await screen.findByText('Такое направление уже есть.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Новое направление' })).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Страна' })).toHaveValue('Турция');

    vi.mocked(listShowcaseDirections).mockRejectedValue({ response: { status: 403 } });
    renderPage();
    expect(await screen.findByRole('heading', { name: 'Нет доступа к этому разделу' })).toBeInTheDocument();
  });

  it('ТК-8 меняет порядок стрелками и перетаскиванием и возвращает список при ошибке', async () => {
    const user = userEvent.setup();
    vi.mocked(reorderShowcaseDirections).mockResolvedValue({
      items: [
        direction({ id: DIR_2, position: 1 }),
        direction({ id: DIR_1, position: 2 }),
        direction({ id: DIR_3, position: 3 }),
      ],
      budgets: budgets(),
    });
    renderPage();
    const first = await screen.findByTestId(`direction-row-${DIR_1}`);
    expect(within(first).getByRole('button', { name: 'Выше' })).toBeDisabled();
    const last = screen.getByTestId(`direction-row-${DIR_3}`);
    expect(within(last).getByRole('button', { name: 'Ниже' })).toBeDisabled();

    await user.click(within(first).getByRole('button', { name: 'Ниже' }));
    await waitFor(() => {
      expect(reorderShowcaseDirections).toHaveBeenCalledWith([DIR_2, DIR_1, DIR_3]);
    });

    vi.mocked(reorderShowcaseDirections).mockRejectedValueOnce({
      response: { status: 500, data: { detail: 'Не удалось сохранить порядок.' } },
    });
    const row2 = screen.getByTestId(`direction-row-${DIR_2}`);
    fireEvent.dragStart(row2);
    fireEvent.dragOver(screen.getByTestId(`direction-row-${DIR_3}`));
    fireEvent.drop(screen.getByTestId(`direction-row-${DIR_3}`));
    expect(await screen.findByRole('alert')).toHaveTextContent(/порядок/i);
  });

  it('не возвращает список к ответу прошлого порядка, пока ждёт следующий', async () => {
    const user = userEvent.setup();
    let releaseFirst: (value: { items: ReturnType<typeof direction>[]; budgets: ReturnType<typeof budgets> }) => void =
      () => {};
    const firstSave = new Promise<{ items: ReturnType<typeof direction>[]; budgets: ReturnType<typeof budgets> }>(
      (resolve) => {
        releaseFirst = resolve;
      },
    );
    let releaseSecond: (value: { items: ReturnType<typeof direction>[]; budgets: ReturnType<typeof budgets> }) => void =
      () => {};
    const secondSave = new Promise<{ items: ReturnType<typeof direction>[]; budgets: ReturnType<typeof budgets> }>(
      (resolve) => {
        releaseSecond = resolve;
      },
    );
    vi.mocked(reorderShowcaseDirections)
      .mockImplementationOnce(() => firstSave)
      .mockImplementationOnce(() => secondSave);
    renderPage();
    const first = await screen.findByTestId(`direction-row-${DIR_1}`);
    await user.click(within(first).getByRole('button', { name: 'Ниже' }));
    await waitFor(() => expect(reorderShowcaseDirections).toHaveBeenCalledTimes(1));

    await user.click(within(screen.getByTestId(`direction-row-${DIR_1}`)).getByRole('button', { name: 'Ниже' }));
    const pendingOrder = () =>
      screen.getAllByTestId(/direction-row-/).map((row) => row.getAttribute('data-testid'));
    expect(pendingOrder()).toEqual([
      `direction-row-${DIR_2}`,
      `direction-row-${DIR_3}`,
      `direction-row-${DIR_1}`,
    ]);

    releaseFirst({
      items: [
        direction({ id: DIR_2, position: 1 }),
        direction({ id: DIR_1, position: 2 }),
        direction({ id: DIR_3, position: 3 }),
      ],
      budgets: budgets(),
    });
    await waitFor(() => expect(reorderShowcaseDirections).toHaveBeenCalledTimes(2));
    expect(pendingOrder()).toEqual([
      `direction-row-${DIR_2}`,
      `direction-row-${DIR_3}`,
      `direction-row-${DIR_1}`,
    ]);
    expect(reorderShowcaseDirections).toHaveBeenLastCalledWith([DIR_2, DIR_3, DIR_1]);
    releaseSecond({
      items: [
        direction({ id: DIR_2, position: 1 }),
        direction({ id: DIR_3, position: 2 }),
        direction({ id: DIR_1, position: 3 }),
      ],
      budgets: budgets(),
    });
  });

  it('отправляет порядок, выбранный во время отката после ошибки', async () => {
    const user = userEvent.setup();
    let failFirst: (reason?: unknown) => void = () => {};
    const firstSave = new Promise<never>((_, reject) => {
      failFirst = reject;
    });
    let releaseRefresh: (value: { items: ReturnType<typeof direction>[]; budgets: ReturnType<typeof budgets> }) => void =
      () => {};
    const refresh = new Promise<{ items: ReturnType<typeof direction>[]; budgets: ReturnType<typeof budgets> }>(
      (resolve) => {
        releaseRefresh = resolve;
      },
    );
    vi.mocked(reorderShowcaseDirections)
      .mockImplementationOnce(() => firstSave)
      .mockResolvedValueOnce({
        items: [
          direction({ id: DIR_2, position: 1 }),
          direction({ id: DIR_1, position: 2 }),
          direction({ id: DIR_3, position: 3 }),
        ],
        budgets: budgets(),
      });
    renderPage();
    const first = await screen.findByTestId(`direction-row-${DIR_1}`);
    await user.click(within(first).getByRole('button', { name: 'Ниже' }));
    await waitFor(() => expect(reorderShowcaseDirections).toHaveBeenCalledTimes(1));

    vi.mocked(listShowcaseDirections).mockImplementationOnce(() => refresh);
    failFirst({ response: { status: 500, data: { detail: 'Не удалось сохранить порядок.' } } });
    expect(await screen.findByRole('alert')).toHaveTextContent(/порядок/i);

    await user.click(within(screen.getByTestId(`direction-row-${DIR_1}`)).getByRole('button', { name: 'Ниже' }));
    releaseRefresh({
      items: [
        direction(),
        direction({ id: DIR_2, countryId: COUNTRY_EG, resortId: RESORT_HRG, position: 2 }),
        direction({ id: DIR_3, departureCityId: CITY_LED, position: 3 }),
      ],
      budgets: budgets(),
    });
    await waitFor(() => expect(reorderShowcaseDirections).toHaveBeenCalledTimes(2));
    expect(reorderShowcaseDirections).toHaveBeenLastCalledWith([DIR_2, DIR_1, DIR_3]);
  });

  it('ТК-9 включает и выключает рабочие направления и не включает просроченное без продления', async () => {
    const user = userEvent.setup();
    vi.mocked(disableShowcaseDirection).mockResolvedValue(direction({ enabled: false, state: 'disabled', stateLabel: 'Выключено' }));
    vi.mocked(enableShowcaseDirection).mockRejectedValue({
      response: { status: 409, data: { detail: 'Сначала продлите или уберите дату «актуально до».' } },
    });
    renderPage();
    const active = await screen.findByTestId(`direction-row-${DIR_1}`);
    await user.click(within(active).getByRole('switch', { name: /Обновлять/ }));
    await waitFor(() => expect(disableShowcaseDirection).toHaveBeenCalledWith(DIR_1));

    const expired = screen.getByTestId(`direction-row-${DIR_3}`);
    await user.click(within(expired).getByRole('switch', { name: /Обновлять/ }));
    expect(await screen.findByRole('alert')).toHaveTextContent(/актуально до/i);
    expect(enableShowcaseDirection).toHaveBeenCalledWith(DIR_3);
  });

  it('ТК-10 принимает и отклоняет предложения и скрывает блок без новых', async () => {
    const user = userEvent.setup();
    vi.mocked(listShowcaseSuggestions).mockResolvedValue([
      {
        id: SUG_ADD,
        kind: 'add',
        directionId: null,
        sourceId: null,
        countryId: COUNTRY_EG,
        departureCityId: CITY_LED,
        resortId: null,
        departureFrom: null,
        departureTo: null,
        reason: 'Выросли поиски',
        estimatedRequestsPerDay: 80,
        state: 'new',
        provider: 'test',
        createdAt: '2026-06-15T08:00:00Z',
      },
      {
        id: SUG_OFF,
        kind: 'disable',
        directionId: DIR_1,
        sourceId: null,
        countryId: COUNTRY_TR,
        departureCityId: CITY_MOW,
        resortId: null,
        departureFrom: TODAY,
        departureTo: DEFAULT_TO,
        reason: 'Нет заявок',
        estimatedRequestsPerDay: 0,
        state: 'new',
        provider: 'test',
        createdAt: '2026-06-15T08:00:00Z',
      },
    ]);
    vi.mocked(acceptShowcaseSuggestion).mockResolvedValue({
      id: SUG_ADD,
      kind: 'add',
      directionId: DIR_1,
      sourceId: null,
      countryId: COUNTRY_EG,
      departureCityId: CITY_LED,
      resortId: null,
      departureFrom: null,
      departureTo: null,
      reason: 'Выросли поиски',
      estimatedRequestsPerDay: 80,
      state: 'accepted',
      provider: 'test',
      createdAt: '2026-06-15T08:00:00Z',
    });
    vi.mocked(rejectShowcaseSuggestion).mockResolvedValue({
      id: SUG_OFF,
      kind: 'disable',
      directionId: DIR_1,
      sourceId: null,
      countryId: COUNTRY_TR,
      departureCityId: CITY_MOW,
      resortId: null,
      departureFrom: TODAY,
      departureTo: DEFAULT_TO,
      reason: 'Нет заявок',
      estimatedRequestsPerDay: 0,
      state: 'rejected',
      provider: 'test',
      createdAt: '2026-06-15T08:00:00Z',
    });

    renderPage();
    expect(await screen.findByRole('heading', { name: /Предложено/ })).toBeInTheDocument();
    expect(screen.getByText('Выросли поиски')).toBeInTheDocument();
    expect(listShowcaseDirections).toHaveBeenCalledTimes(1);

    vi.mocked(listShowcaseSuggestions).mockResolvedValueOnce([
      {
        id: SUG_OFF,
        kind: 'disable',
        directionId: DIR_1,
        sourceId: null,
        countryId: COUNTRY_TR,
        departureCityId: CITY_MOW,
        resortId: null,
        departureFrom: TODAY,
        departureTo: DEFAULT_TO,
        reason: 'Нет заявок',
        estimatedRequestsPerDay: 0,
        state: 'new',
        provider: 'test',
        createdAt: '2026-06-15T08:00:00Z',
      },
    ]);
    await user.click(screen.getAllByRole('button', { name: 'Принять' })[0]);
    await waitFor(() => expect(acceptShowcaseSuggestion).toHaveBeenCalledWith(SUG_ADD));

    vi.mocked(listShowcaseSuggestions).mockResolvedValue([]);
    await user.click(await screen.findByRole('button', { name: 'Отклонить' }));
    await waitFor(() => expect(rejectShowcaseSuggestion).toHaveBeenCalledWith(SUG_OFF));
    await waitFor(() => {
      expect(screen.queryByRole('heading', { name: /Предложено/ })).not.toBeInTheDocument();
    });
  });

  it('ТК-11 при повторном решении показывает конфликт и обновляет предложения', async () => {
    const user = userEvent.setup();
    vi.mocked(listShowcaseSuggestions).mockResolvedValue([
      {
        id: SUG_ADD,
        kind: 'add',
        directionId: null,
        sourceId: null,
        countryId: COUNTRY_EG,
        departureCityId: CITY_LED,
        resortId: null,
        departureFrom: null,
        departureTo: null,
        reason: 'Выросли поиски',
        estimatedRequestsPerDay: 80,
        state: 'new',
        provider: 'test',
        createdAt: '2026-06-15T08:00:00Z',
      },
    ]);
    vi.mocked(acceptShowcaseSuggestion).mockRejectedValue({
      response: { status: 409, data: { detail: 'Предложение уже рассмотрено.' } },
    });
    renderPage();
    await user.click(await screen.findByRole('button', { name: 'Принять' }));
    expect(await screen.findByText('Предложение уже рассмотрено.')).toBeInTheDocument();
    expect(vi.mocked(listShowcaseSuggestions).mock.calls.length).toBeGreaterThan(1);
  });

  it('ТК-12 показывает журнал постранично, новые сверху, систему как «Система»', async () => {
    const user = userEvent.setup();
    vi.mocked(listShowcaseLog).mockImplementation(async (page = 1) => ({
      items:
        page === 1
          ? [
              {
                id: 'l1',
                directionId: DIR_1,
                at: '2026-06-15T09:12:00Z',
                actorId: USER_ID,
                actorRole: 'Manager',
                action: 'enabled',
                details: JSON.stringify({
                  before: { countryId: COUNTRY_TR, departureCityId: CITY_MOW, enabled: false },
                  after: { countryId: COUNTRY_TR, departureCityId: CITY_MOW, enabled: true },
                }),
              },
              {
                id: 'l2',
                directionId: DIR_3,
                at: '2026-06-14T10:20:00Z',
                actorId: null,
                actorRole: 'system',
                action: 'expired',
                details: JSON.stringify({
                  before: { CountryId: COUNTRY_TR, DepartureCityId: CITY_LED, Enabled: true },
                  after: { CountryId: COUNTRY_TR, DepartureCityId: CITY_LED, Enabled: false },
                }),
              },
            ]
          : [
              {
                id: 'l3',
                directionId: DIR_2,
                at: '2026-06-13T08:00:00Z',
                actorId: 'admin-1',
                actorRole: 'Admin',
                action: 'created',
                details: JSON.stringify({
                  before: null,
                  after: { countryId: COUNTRY_EG, departureCityId: CITY_MOW },
                }),
              },
            ],
      total: 21,
      page,
      pageSize: 20,
    }));
    renderPage();
    await user.click(await screen.findByText('Журнал изменений'));
    expect(await screen.findByText('Вы')).toBeInTheDocument();
    expect(screen.getByText('Система')).toBeInTheDocument();
    expect(screen.queryByText(/CountryId/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Далее' }));
    await waitFor(() => expect(listShowcaseLog).toHaveBeenCalledWith(2, 20));
    expect(await screen.findByText('Администратор')).toBeInTheDocument();
  });

  it('ТК-13 пустое состояние открывает форму добавления', async () => {
    const user = userEvent.setup();
    vi.mocked(listShowcaseDirections).mockResolvedValue({ items: [], budgets: budgets() });
    renderPage();
    expect(await screen.findByRole('heading', { name: 'Направлений пока нет' })).toBeInTheDocument();
    await user.click(screen.getAllByRole('button', { name: 'Добавить направление' })[1]);
    expect(await screen.findByRole('heading', { name: 'Новое направление' })).toBeInTheDocument();
  });

  it('ошибка загрузки предложений показывает повтор, а не пустой блок', async () => {
    const user = userEvent.setup();
    vi.mocked(listShowcaseSuggestions).mockRejectedValue({ response: { status: 500 } });
    renderPage();
    expect(await screen.findByRole('heading', { name: 'Витрина' })).toBeInTheDocument();
    expect(await screen.findByText('Не удалось загрузить предложения')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: /Предложено/ })).not.toBeInTheDocument();
    vi.mocked(listShowcaseSuggestions).mockResolvedValue([]);
    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    await waitFor(() => {
      expect(screen.queryByText('Не удалось загрузить предложения')).not.toBeInTheDocument();
    });
  });

  it('ТК-14 показывает загрузку, ошибку и повтор', async () => {
    const user = userEvent.setup();
    let resolveList: (value: { items: ReturnType<typeof direction>[]; budgets: ReturnType<typeof budgets> }) => void =
      () => undefined;
    vi.mocked(listShowcaseDirections).mockImplementation(
      () =>
        new Promise((resolve) => {
          resolveList = resolve;
        }),
    );
    const first = renderPage();
    expect(await screen.findByRole('status', { name: /Загрузка/ })).toBeInTheDocument();
    resolveList({ items: [direction()], budgets: budgets() });
    expect(await screen.findByTestId(`direction-row-${DIR_1}`)).toBeInTheDocument();
    first.unmount();

    vi.mocked(listShowcaseDirections).mockRejectedValueOnce({ response: { status: 500 } });
    renderPage();
    expect(await screen.findByRole('alert')).toHaveTextContent(/Не удалось загрузить/);
    vi.mocked(listShowcaseDirections).mockResolvedValue({ items: [direction()], budgets: budgets() });
    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByTestId(`direction-row-${DIR_1}`)).toBeInTheDocument();
  });
});
