import { useCallback, useEffect, useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { ChevronRight } from 'lucide-react';
import { Link, useSearchParams } from 'react-router-dom';
import { PageTransition } from '@/components/common';
import { Button, Skeleton } from '@/components/ui';
import HotelCard from '@/components/hotel/HotelCard';
import CatalogSearchPanel from '@/components/hotel/CatalogSearchPanel';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { listSupplyHotels } from '@/api/supplyHotels';
import {
  WEEK_ANY,
  catalogParamsNeedFill,
  catalogStateToParams,
  hotelHref,
  resolveCatalogState,
  type CatalogSearchState,
} from '@/utils/hotelSearchQuery';

export const EMPTY_CATALOG_RESULTS = 'По выбранным условиям отелей не нашлось';

export default function TourCatalogPage() {
  const [searchParams, setSearchParams] = useSearchParams();

  const countriesQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'countries'],
    queryFn: () => getSupplyDictionary('countries'),
  });
  const citiesQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'departure-cities'],
    queryFn: () => getSupplyDictionary('departure-cities'),
  });
  const resortsQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'resorts'],
    queryFn: () => getSupplyDictionary('resorts'),
  });
  const mealsQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'meals'],
    queryFn: () => getSupplyDictionary('meals'),
  });

  const listReady = countriesQuery.isSuccess && citiesQuery.isSuccess;
  const dictionariesReady = listReady && resortsQuery.isSuccess && mealsQuery.isSuccess;
  const dictionariesError =
    countriesQuery.isError || citiesQuery.isError || resortsQuery.isError || mealsQuery.isError;

  const state = useMemo(
    () =>
      resolveCatalogState(searchParams, {
        countries: countriesQuery.data ?? [],
        cities: citiesQuery.data ?? [],
        resorts: resortsQuery.data ?? [],
        meals: mealsQuery.data ?? [],
      }),
    [searchParams, countriesQuery.data, citiesQuery.data, resortsQuery.data, mealsQuery.data],
  );

  useEffect(() => {
    if (!dictionariesReady) return;
    if (!catalogParamsNeedFill(searchParams, state) && searchParams.get('countryId') && searchParams.get('departureCityId')) {
      return;
    }
    const next = catalogStateToParams(state);
    if (next.toString() === searchParams.toString()) return;
    setSearchParams(next, { replace: true });
  }, [dictionariesReady, searchParams, state, setSearchParams]);

  const canLoad = Boolean(state.countryId && state.departureCityId);

  const hotelsQuery = useQuery({
    queryKey: [
      'supply',
      'hotels',
      state.countryId,
      state.departureCityId,
      state.resortId,
      state.weekFrom,
      state.nightsBucket,
      state.stars,
      state.page,
    ],
    queryFn: () =>
      listSupplyHotels({
        countryId: state.countryId,
        departureCityId: state.departureCityId,
        resortId: state.resortId || undefined,
        weekFrom: state.weekFrom && state.weekFrom !== WEEK_ANY ? state.weekFrom : undefined,
        nightsBucket: state.nightsBucket ? Number(state.nightsBucket) : undefined,
        stars: state.stars ? Number(state.stars) : undefined,
        page: state.page,
        pageSize: 20,
      }),
    enabled: canLoad && listReady,
  });

  const applyState = useCallback(
    (next: CatalogSearchState, replace = false) => {
      setSearchParams(catalogStateToParams(next), { replace });
    },
    [setSearchParams],
  );

  const countryName = countriesQuery.data?.find((item) => item.id === state.countryId)?.name;
  const totalPages = hotelsQuery.data ? Math.max(1, Math.ceil(hotelsQuery.data.total / hotelsQuery.data.pageSize)) : 1;

  useEffect(() => {
    if (!hotelsQuery.data) return;
    if (state.page > totalPages) applyState({ ...state, page: totalPages }, true);
  }, [hotelsQuery.data, state, totalPages, applyState]);

  const activeChips = [
    state.resortId
      ? {
          key: 'resort',
          label: resortsQuery.data?.find((item) => item.id === state.resortId)?.name ?? 'Курорт',
          clear: () => applyState({ ...state, resortId: '', page: 1 }),
        }
      : null,
    state.stars
      ? { key: 'stars', label: `${state.stars}★`, clear: () => applyState({ ...state, stars: '', page: 1 }) }
      : null,
    state.nightsBucket
      ? {
          key: 'nights',
          label: state.nightsBucket === '1' ? '6–8 ночей' : state.nightsBucket === '2' ? '9–11 ночей' : '12–14 ночей',
          clear: () => applyState({ ...state, nightsBucket: '', page: 1 }),
        }
      : null,
  ].filter((item): item is { key: string; label: string; clear: () => void } => item != null);

  return (
    <PageTransition>
      <div className="mx-auto max-w-7xl overflow-x-hidden px-4 py-6 sm:px-6 lg:px-8">
        <nav className="mb-4 flex items-center gap-2 text-sm text-warm-gray">
          <Link to="/" className="transition-colors hover:text-primary">
            Главная
          </Link>
          <ChevronRight size={14} />
          <span className="text-dark">Каталог отелей</span>
        </nav>

        <h1 className="font-heading text-2xl font-bold text-dark sm:text-3xl">Каталог отелей</h1>
        <p className="mt-2 text-sm text-warm-gray">Отели уже подобраны: можно сразу уточнить направление, даты и фильтры.</p>

        <div className="mt-4">
          <CatalogSearchPanel
            value={state}
            countries={countriesQuery.data ?? []}
            cities={citiesQuery.data ?? []}
            resorts={resortsQuery.data ?? []}
            meals={mealsQuery.data ?? []}
            dictionariesError={dictionariesError}
            onRetryDictionaries={() => {
              void countriesQuery.refetch();
              void citiesQuery.refetch();
              void resortsQuery.refetch();
              void mealsQuery.refetch();
            }}
            onChange={(next) => applyState(next)}
          />
        </div>

        {activeChips.length > 0 && (
          <div className="mt-3 flex flex-wrap gap-2">
            {activeChips.map((chip) => (
              <button
                key={chip.key}
                type="button"
                className="min-h-11 rounded-[12px] border border-sand bg-white px-3 text-sm"
                onClick={chip.clear}
              >
                {chip.label} ×
              </button>
            ))}
          </div>
        )}

        <div className="mt-6">
          {canLoad && hotelsQuery.isLoading && (
            <div>
              <p className="sr-only">Загрузка отелей</p>
              <div className="grid grid-cols-1 gap-6 sm:grid-cols-2 lg:grid-cols-3">
                {Array.from({ length: 6 }).map((_, index) => (
                  <Skeleton key={index} variant="rectangular" className="h-64 w-full" />
                ))}
              </div>
            </div>
          )}
          {canLoad && hotelsQuery.isError && (
            <div role="alert" className="rounded-[16px] border border-terracotta/30 bg-terracotta/5 px-4 py-3 text-sm text-dark">
              <p>Не удалось загрузить каталог</p>
              <Button className="mt-3" variant="secondary" size="sm" onClick={() => hotelsQuery.refetch()}>
                Повторить
              </Button>
            </div>
          )}
          {canLoad && hotelsQuery.data && (
            <p className="mb-4 text-sm text-warm-gray">Найдено отелей: {hotelsQuery.data.total}</p>
          )}
          {canLoad && hotelsQuery.data && hotelsQuery.data.items.length === 0 && hotelsQuery.data.total === 0 && (
            <div className="flex min-h-[40vh] flex-col items-center justify-center gap-3 text-center">
              <p className="font-heading text-lg text-dark">{EMPTY_CATALOG_RESULTS}</p>
              <p className="text-sm text-warm-gray">Измените условия или сбросьте дополнительные фильтры.</p>
              <Button variant="secondary" onClick={() => applyState({ ...state, resortId: '', stars: '', nightsBucket: '', page: 1 })}>
                Сбросить
              </Button>
            </div>
          )}
          {canLoad && hotelsQuery.data && hotelsQuery.data.items.length === 0 && hotelsQuery.data.total > 0 && (
            <div className="space-y-4">
              <p className="text-sm text-warm-gray">На этой странице отелей нет.</p>
              <Button variant="secondary" onClick={() => applyState({ ...state, page: totalPages })}>
                К последней странице
              </Button>
            </div>
          )}
          {canLoad && hotelsQuery.data && hotelsQuery.data.items.length > 0 && (
            <>
              <div className="grid grid-cols-1 gap-6 sm:grid-cols-2 lg:grid-cols-3">
                {hotelsQuery.data.items.map((hotel) => (
                  <HotelCard
                    key={hotel.hotelId}
                    hotel={hotel}
                    priceFrom={hotel.priceFrom}
                    countryName={countryName}
                    href={hotelHref(hotel.hotelId, state)}
                  />
                ))}
              </div>
              {totalPages > 1 && (
                <div className="mt-8 flex flex-wrap items-center justify-center gap-3">
                  <Button
                    variant="secondary"
                    disabled={state.page <= 1}
                    onClick={() => applyState({ ...state, page: state.page - 1 })}
                  >
                    Предыдущая страница
                  </Button>
                  <span className="text-sm text-warm-gray">
                    {state.page} / {totalPages}
                  </span>
                  <Button
                    variant="secondary"
                    disabled={state.page >= totalPages}
                    onClick={() => applyState({ ...state, page: state.page + 1 })}
                  >
                    Следующая страница
                  </Button>
                </div>
              )}
            </>
          )}
        </div>
      </div>
    </PageTransition>
  );
}
