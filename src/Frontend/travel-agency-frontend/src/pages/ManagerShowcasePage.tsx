import { useEffect, useMemo, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ChevronDown, ChevronUp, GripVertical, LineChart, Pencil } from 'lucide-react';
import toast from 'react-hot-toast';
import { PageTransition } from '@/components/common';
import { Badge, Button, Card, Skeleton } from '@/components/ui';
import ShowcaseFormModal, { type ShowcaseFormSubmit } from '@/components/showcase/ShowcaseFormModal';
import NoAccessPage from '@/pages/NoAccessPage';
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
  type ShowcaseDirectionList,
  showcaseErrorMessage,
  showcaseErrorStatus,
  updateShowcaseDirection,
  type ShowcaseDirection,
} from '@/api/showcase';
import { getSupplyDictionary, type SupplyDictionaryItem } from '@/api/supplyDictionaries';
import {
  directionTitle,
  formatDay,
  formatLogAction,
  formatLogActor,
  formatSharePercent,
  moveId,
} from '@/domain/showcase';
import { formatDate } from '@/utils/format';
import { useAuthStore } from '@/store/authStore';
import { useShowcaseCounterStore } from '@/store/showcaseCounterStore';

const DIRECTIONS_KEY = ['showcase', 'directions'] as const;
const SUGGESTIONS_KEY = ['showcase', 'suggestions'] as const;
const LOG_KEY = ['showcase', 'log'] as const;

function nameOf(items: readonly SupplyDictionaryItem[], id: string | null | undefined): string {
  if (!id) return '';
  return items.find((item) => item.id === id)?.name ?? '';
}

export default function ManagerShowcasePage() {
  const queryClient = useQueryClient();
  const user = useAuthStore((state) => state.user);
  const refreshCounter = useShowcaseCounterStore((state) => state.refresh);
  const [form, setForm] = useState<{ mode: 'create' } | { mode: 'edit'; direction: ShowcaseDirection } | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);
  const [logPage, setLogPage] = useState(1);
  const [forbidden, setForbidden] = useState(false);
  const confirmedList = useRef<ShowcaseDirectionList | null>(null);
  const pendingOrder = useRef<string[] | null>(null);
  const reorderRunning = useRef(false);
  const dragId = useRef<string | null>(null);

  const countriesQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'countries'],
    queryFn: () => getSupplyDictionary('countries'),
    staleTime: Infinity,
  });
  const citiesQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'departure-cities'],
    queryFn: () => getSupplyDictionary('departure-cities'),
    staleTime: Infinity,
  });
  const resortsQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'resorts'],
    queryFn: () => getSupplyDictionary('resorts'),
    staleTime: Infinity,
  });
  const directionsQuery = useQuery({
    queryKey: DIRECTIONS_KEY,
    queryFn: listShowcaseDirections,
  });
  const suggestionsQuery = useQuery({
    queryKey: SUGGESTIONS_KEY,
    queryFn: () => listShowcaseSuggestions('new'),
  });
  const logQuery = useQuery({
    queryKey: [...LOG_KEY, logPage],
    queryFn: () => listShowcaseLog(logPage, 20),
  });

  const countries = countriesQuery.data ?? [];
  const cities = citiesQuery.data ?? [];
  const resorts = resortsQuery.data ?? [];
  const directions = directionsQuery.data?.items ?? [];
  const budgets = useMemo(() => directionsQuery.data?.budgets ?? [], [directionsQuery.data]);
  const suggestions = suggestionsQuery.data ?? [];

  useEffect(() => {
    if (directionsQuery.data && !reorderRunning.current && !pendingOrder.current) {
      confirmedList.current = directionsQuery.data;
    }
  }, [directionsQuery.data]);

  const loadError =
    directionsQuery.isError || countriesQuery.isError || citiesQuery.isError || resortsQuery.isError;
  const loading =
    directionsQuery.isLoading || countriesQuery.isLoading || citiesQuery.isLoading || resortsQuery.isLoading;

  const forbiddenNow =
    forbidden ||
    [directionsQuery.error, suggestionsQuery.error, logQuery.error, countriesQuery.error].some(
      (error) => showcaseErrorStatus(error) === 403,
    );

  const logPages = Math.max(1, Math.ceil((logQuery.data?.total ?? 0) / (logQuery.data?.pageSize ?? 20)));

  async function reloadAll() {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: DIRECTIONS_KEY }),
      queryClient.invalidateQueries({ queryKey: SUGGESTIONS_KEY }),
      queryClient.invalidateQueries({ queryKey: LOG_KEY }),
      refreshCounter(user?.role, user?.rights),
    ]);
  }

  function handleForbidden(error: unknown): boolean {
    if (showcaseErrorStatus(error) === 403) {
      setForbidden(true);
      return true;
    }
    return false;
  }

  function closeForm() {
    if (saving) return;
    setForm(null);
  }

  async function saveForm(values: ShowcaseFormSubmit) {
    setSaving(true);
    setFormError(null);
    try {
      if (form?.mode === 'edit') {
        await updateShowcaseDirection(form.direction.id, {
          resortId: values.resortId,
          departureFrom: values.departureFrom,
          departureTo: values.departureTo,
          validUntil: values.validUntil,
          note: values.note,
          enabled: values.enabled,
        });
      } else {
        await createShowcaseDirection({
          countryId: values.countryId,
          departureCityId: values.departureCityId,
          sourceId: null,
          resortId: values.resortId,
          departureFrom: values.departureFrom,
          departureTo: values.departureTo,
          validUntil: values.validUntil,
          note: values.note,
          enabled: values.enabled,
        });
      }
      setForm(null);
      await reloadAll();
    } catch (error) {
      if (handleForbidden(error)) return;
      setFormError(showcaseErrorMessage(error, 'Не удалось сохранить направление.'));
    } finally {
      setSaving(false);
    }
  }

  async function toggleDirection(direction: ShowcaseDirection) {
    setActionError(null);
    try {
      if (direction.enabled && direction.state !== 'expired') {
        await disableShowcaseDirection(direction.id);
      } else {
        await enableShowcaseDirection(direction.id);
      }
      await reloadAll();
    } catch (error) {
      if (handleForbidden(error)) return;
      setActionError(
        showcaseErrorMessage(
          error,
          direction.state === 'expired'
            ? 'Просроченное направление включается только после продления или удаления даты «актуально до».'
            : 'Не удалось изменить направление.',
        ),
      );
    }
  }

  function applyOrder(ids: string[]) {
    const current = queryClient.getQueryData<ShowcaseDirectionList>(DIRECTIONS_KEY) ?? directionsQuery.data;
    if (!current) return;
    if (!confirmedList.current) confirmedList.current = current;
    const byId = new Map(current.items.map((item) => [item.id, item]));
    queryClient.setQueryData(DIRECTIONS_KEY, {
      ...current,
      items: ids.map((id, index) => ({ ...byId.get(id)!, position: index + 1 })),
    });
    pendingOrder.current = ids;
    void flushReorder();
  }

  async function flushReorder() {
    if (reorderRunning.current) return;
    reorderRunning.current = true;
    try {
      while (pendingOrder.current) {
        const ids = pendingOrder.current;
        pendingOrder.current = null;
        try {
          const next = await reorderShowcaseDirections(ids);
          confirmedList.current = next;
          if (!pendingOrder.current) queryClient.setQueryData(DIRECTIONS_KEY, next);
          await queryClient.invalidateQueries({ queryKey: LOG_KEY });
        } catch (error) {
          if (handleForbidden(error)) {
            pendingOrder.current = null;
            return;
          }
          if (pendingOrder.current) continue;
          if (confirmedList.current) queryClient.setQueryData(DIRECTIONS_KEY, confirmedList.current);
          const message = showcaseErrorMessage(error, 'Не удалось сохранить порядок направлений.');
          setActionError(message);
          toast.error(message);
          await queryClient.invalidateQueries({ queryKey: DIRECTIONS_KEY });
          if (pendingOrder.current) continue;
          break;
        }
      }
    } finally {
      reorderRunning.current = false;
      if (pendingOrder.current) void flushReorder();
    }
  }

  function moveDirection(id: string, delta: number) {
    const ids = directions.map((item) => item.id);
    const from = ids.indexOf(id);
    applyOrder(moveId(ids, from, from + delta));
  }

  async function decideSuggestion(id: string, accept: boolean) {
    setActionError(null);
    try {
      if (accept) await acceptShowcaseSuggestion(id);
      else await rejectShowcaseSuggestion(id);
      await reloadAll();
    } catch (error) {
      if (handleForbidden(error)) return;
      setActionError(showcaseErrorMessage(error, 'Не удалось сохранить решение по предложению.'));
      await queryClient.invalidateQueries({ queryKey: SUGGESTIONS_KEY });
      await refreshCounter(user?.role, user?.rights);
    }
  }

  const dictionariesReady = countries.length + cities.length + resorts.length > 0 || !loading;

  const empty = !loading && !loadError && directions.length === 0;

  const budgetCards = useMemo(
    () =>
      budgets.map((budget, index) => (
        <Card key={budget.sourceId} className="p-4">
          <p className="text-xs font-medium text-warm-gray">
            {budgets.length > 1 ? `Источник ${index + 1}` : 'Источник'}
          </p>
          <p className="mt-2 text-sm text-warm-gray">Суточный лимит</p>
          <p className="font-heading text-2xl font-bold text-dark">{budget.dailyLimit.toLocaleString('ru-RU')}</p>
          <p className="mt-3 text-sm text-dark">
            Фон витрины: израсходовано {budget.backgroundUsed.toLocaleString('ru-RU')} из{' '}
            {budget.backgroundLimit.toLocaleString('ru-RU')}, осталось{' '}
            {budget.backgroundRemaining.toLocaleString('ru-RU')}
          </p>
          <p className="mt-2 text-sm text-warm-gray">
            Если доли не хватает, сначала обновляются направления выше в списке. Остальные ждут следующего
            обновления и помечены «Ждёт очереди».
          </p>
        </Card>
      )),
    [budgets],
  );

  if (forbiddenNow) return <NoAccessPage section="Витрина" />;

  return (
    <PageTransition>
      <div className="overflow-x-hidden">
        <div className="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
          <div>
            <h1 className="font-heading text-2xl font-bold text-dark sm:text-3xl">Витрина</h1>
            <p className="mt-2 max-w-2xl text-sm text-warm-gray">
              Направления, по которым сайт заранее обновляет цены «от» для каталога и главной страницы. Порядок
              в списке задаёт, какие направления обновляются первыми, если суточного лимита не хватает.
            </p>
          </div>
          <Button type="button" onClick={() => { setFormError(null); setForm({ mode: 'create' }); }}>
            Добавить направление
          </Button>
        </div>

        {loading && (
          <div className="mt-6 space-y-3" role="status" aria-label="Загрузка витрины">
            <Skeleton className="h-28 w-full" variant="rectangular" />
            <Skeleton className="h-24 w-full" variant="rectangular" />
            <Skeleton className="h-24 w-full" variant="rectangular" />
          </div>
        )}

        {loadError && !loading && (
          <div className="mt-6">
            <p role="alert" className="text-sm text-red-500">
              Не удалось загрузить витрину
            </p>
            <Button
              type="button"
              size="sm"
              variant="secondary"
              className="mt-2"
              onClick={() => {
                void directionsQuery.refetch();
                void countriesQuery.refetch();
                void citiesQuery.refetch();
                void resortsQuery.refetch();
              }}
            >
              Повторить
            </Button>
          </div>
        )}

        {!loading && !loadError && (
          <>
            {budgetCards.length > 0 && <div className="mt-6 grid gap-3 lg:grid-cols-2">{budgetCards}</div>}

            {actionError && (
              <p role="alert" className="mt-4 text-sm text-red-500">
                {actionError}
              </p>
            )}

            <section className="mt-6">
              <div className="mb-3 flex flex-col gap-1 sm:flex-row sm:items-end sm:justify-between">
                <h2 className="font-heading text-lg font-semibold text-dark">
                  Направления{' '}
                  <span className="text-sm font-normal text-warm-gray">{directions.length} в списке</span>
                </h2>
                {directions.length > 1 && (
                  <p className="text-sm text-warm-gray">Перетащите строку или пользуйтесь стрелками, чтобы изменить порядок</p>
                )}
              </div>

              {empty && (
                <Card className="flex min-h-[40vh] flex-col items-center justify-center p-8 text-center">
                  <div className="mb-4 flex h-14 w-14 items-center justify-center rounded-full bg-sand">
                    <LineChart className="h-7 w-7 text-primary" aria-hidden />
                  </div>
                  <h2 className="font-heading text-xl font-semibold text-dark">Направлений пока нет</h2>
                  <p className="mt-2 max-w-md text-sm text-warm-gray">
                    Добавьте направления, цены «от» по которым нужно показывать в каталоге. Пока список пуст,
                    каталог показывает отели без заранее сохранённых цен.
                  </p>
                  <Button
                    type="button"
                    className="mt-4"
                    onClick={() => {
                      setFormError(null);
                      setForm({ mode: 'create' });
                    }}
                  >
                    Добавить направление
                  </Button>
                </Card>
              )}

              <div className="space-y-3">
                {directions.map((direction, index) => {
                  const title = directionTitle(direction.countryId, direction.departureCityId, countries, cities);
                  const resort = nameOf(resorts, direction.resortId);
                  return (
                    <Card
                      key={direction.id}
                      className="p-4"
                    >
                      <div
                        data-testid={`direction-row-${direction.id}`}
                        draggable
                        onDragStart={() => {
                          dragId.current = direction.id;
                        }}
                        onDragOver={(event) => event.preventDefault()}
                        onDrop={() => {
                          const fromId = dragId.current;
                          dragId.current = null;
                          if (!fromId || fromId === direction.id) return;
                          const ids = directions.map((item) => item.id);
                          applyOrder(moveId(ids, ids.indexOf(fromId), ids.indexOf(direction.id)));
                        }}
                        className="flex flex-col gap-3 sm:flex-row"
                      >
                        <div className="flex items-center justify-between gap-1 sm:flex-col sm:justify-start">
                          <button
                            type="button"
                            aria-label="Выше"
                            disabled={index === 0}
                            onClick={() => moveDirection(direction.id, -1)}
                            className="rounded-full p-1 text-dark/70 hover:bg-sand disabled:opacity-30"
                          >
                            <ChevronUp size={18} />
                          </button>
                          <GripVertical size={16} className="text-warm-gray" aria-hidden />
                          <span className="w-5 text-center text-xs text-warm-gray">{index + 1}</span>
                          <button
                            type="button"
                            aria-label="Ниже"
                            disabled={index === directions.length - 1}
                            onClick={() => moveDirection(direction.id, 1)}
                            className="rounded-full p-1 text-dark/70 hover:bg-sand disabled:opacity-30"
                          >
                            <ChevronDown size={18} />
                          </button>
                        </div>
                        <div className="min-w-0 flex-1">
                          <div className="flex flex-wrap items-center gap-2">
                            <p className="font-heading text-base font-semibold text-dark">{title}</p>
                            <Badge
                              size="sm"
                              variant={
                                direction.state === 'active'
                                  ? 'green'
                                  : direction.state === 'waiting'
                                    ? 'amber'
                                    : direction.state === 'expired'
                                      ? 'red'
                                      : 'gray'
                              }
                            >
                              {direction.stateLabel}
                            </Badge>
                            {direction.origin === 'suggested' && (
                              <Badge size="sm" variant="blue">
                                Принято из предложений
                              </Badge>
                            )}
                          </div>
                          <p className="mt-2 text-sm text-warm-gray">
                            Даты вылета: {formatDay(direction.departureFrom)} – {formatDay(direction.departureTo)}
                            {resort ? ` · Курорт: ${resort}` : ' · Все курорты страны'}
                            {` · Актуально до: ${formatDay(direction.validUntil)}`}
                          </p>
                          <p className="mt-1 text-sm text-warm-gray">
                            Отелей с ценой: {direction.hotelsWithPrice}
                            {direction.lastUpdatedAt
                              ? ` · Обновлено: ${formatDate(direction.lastUpdatedAt, 'd MMM yyyy HH:mm')}`
                              : ''}
                            {` · Сегодня: ${direction.requestsUsedToday} запросов, ${formatSharePercent(direction.backgroundShare)} доли фона`}
                          </p>
                          {direction.note && <p className="mt-1 text-sm text-dark">{direction.note}</p>}
                        </div>
                        <div className="flex items-center gap-2 self-start">
                          <button
                            type="button"
                            role="switch"
                            aria-checked={direction.enabled && direction.state !== 'expired'}
                            aria-label={`Обновлять направление ${title}`}
                            onClick={() => void toggleDirection(direction)}
                            className={`relative h-6 w-11 shrink-0 rounded-full transition-colors ${
                              direction.enabled && direction.state !== 'expired' ? 'bg-primary' : 'bg-sand'
                            }`}
                          >
                            <span
                              className={`absolute top-0.5 left-0.5 h-5 w-5 rounded-full bg-white shadow-card transition-transform ${
                                direction.enabled && direction.state !== 'expired' ? 'translate-x-5' : 'translate-x-0'
                              }`}
                            />
                          </button>
                          <button
                            type="button"
                            aria-label="Изменить"
                            onClick={() => {
                              setFormError(null);
                              setForm({ mode: 'edit', direction });
                            }}
                            className="rounded-full p-2 text-dark/70 hover:bg-sand"
                          >
                            <Pencil size={16} />
                          </button>
                        </div>
                      </div>
                    </Card>
                  );
                })}
              </div>
            </section>

            {suggestionsQuery.isError && showcaseErrorStatus(suggestionsQuery.error) !== 403 && (
              <div className="mt-8">
                <p role="alert" className="text-sm text-red-500">
                  Не удалось загрузить предложения
                </p>
                <Button
                  type="button"
                  size="sm"
                  variant="secondary"
                  className="mt-2"
                  onClick={() => void suggestionsQuery.refetch()}
                >
                  Повторить
                </Button>
              </div>
            )}

            {!suggestionsQuery.isError && suggestions.length > 0 && (
              <section className="mt-8">
                <div className="mb-3 flex flex-col gap-1 sm:flex-row sm:items-end sm:justify-between">
                  <h2 className="font-heading text-lg font-semibold text-dark">
                    Предложено <span className="text-sm font-normal text-warm-gray">{suggestions.length}</span>
                  </h2>
                  <p className="text-sm text-warm-gray">Ничего не меняется без вашего решения.</p>
                </div>
                <div className="grid gap-3 lg:grid-cols-2">
                  {suggestions.map((suggestion) => (
                    <Card key={suggestion.id} className="p-4">
                      <Badge size="sm" variant={suggestion.kind === 'disable' ? 'amber' : 'blue'}>
                        {suggestion.kind === 'disable' ? 'Отключить' : 'Добавить'}
                      </Badge>
                      <p className="mt-2 font-heading text-base font-semibold text-dark">
                        {directionTitle(suggestion.countryId, suggestion.departureCityId, countries, cities)}
                      </p>
                      <p className="mt-2 text-sm text-dark">{suggestion.reason}</p>
                      <p className="mt-1 text-sm text-warm-gray">
                        Оценка расхода: около {suggestion.estimatedRequestsPerDay} запросов в сутки
                      </p>
                      <div className="mt-3 flex gap-2">
                        <Button type="button" size="sm" onClick={() => void decideSuggestion(suggestion.id, true)}>
                          Принять
                        </Button>
                        <Button
                          type="button"
                          size="sm"
                          variant="secondary"
                          onClick={() => void decideSuggestion(suggestion.id, false)}
                        >
                          Отклонить
                        </Button>
                      </div>
                    </Card>
                  ))}
                </div>
              </section>
            )}

            <details className="mt-8 rounded-[16px] bg-white p-4 shadow-card">
              <summary className="cursor-pointer font-heading text-base font-semibold text-dark">Журнал изменений</summary>
              {logQuery.isLoading && <p className="mt-3 text-sm text-warm-gray">Загрузка журнала…</p>}
              {logQuery.isError && (
                <div className="mt-3">
                  <p role="alert" className="text-sm text-red-500">
                    Не удалось загрузить журнал
                  </p>
                  <Button type="button" size="sm" variant="secondary" className="mt-2" onClick={() => void logQuery.refetch()}>
                    Повторить
                  </Button>
                </div>
              )}
              {logQuery.data && logQuery.data.items.length === 0 && (
                <p className="mt-3 text-sm text-warm-gray">Записей пока нет.</p>
              )}
              {logQuery.data && logQuery.data.items.length > 0 && (
                <ul className="mt-3 divide-y divide-sand">
                  {logQuery.data.items.map((entry) => (
                    <li key={entry.id} className="grid gap-1 py-3 text-sm sm:grid-cols-[9rem_8rem_1fr]">
                      <span className="text-warm-gray">{formatDate(entry.at, 'd MMM yyyy HH:mm')}</span>
                      <span className="text-dark">{formatLogActor(entry, user?.id)}</span>
                      <span className="text-dark">
                        {formatLogAction(entry.action, entry.details, { countries, cities })}
                      </span>
                    </li>
                  ))}
                </ul>
              )}
              {logPages > 1 && (
                <div className="mt-3 flex items-center gap-3 text-sm">
                  <Button
                    type="button"
                    size="sm"
                    variant="secondary"
                    disabled={logPage <= 1}
                    onClick={() => setLogPage((page) => page - 1)}
                  >
                    Назад
                  </Button>
                  <span>
                    Страница {logPage} из {logPages}
                  </span>
                  <Button
                    type="button"
                    size="sm"
                    variant="secondary"
                    disabled={logPage >= logPages}
                    onClick={() => setLogPage((page) => page + 1)}
                  >
                    Далее
                  </Button>
                </div>
              )}
            </details>
          </>
        )}
      </div>

      {form && dictionariesReady && (
        <ShowcaseFormModal
          key={form.mode === 'edit' ? form.direction.id : 'create'}
          open
          direction={form.mode === 'edit' ? form.direction : null}
          countries={countries}
          cities={cities}
          resorts={resorts}
          saving={saving}
          formError={formError}
          onClose={closeForm}
          onSubmit={(values) => void saveForm(values)}
        />
      )}
    </PageTransition>
  );
}
