import { useCallback, useEffect, useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { ChevronRight } from 'lucide-react';
import { Link, useSearchParams } from 'react-router-dom';
import { PageTransition } from '@/components/common';
import { DateField } from '@/components/common';
import { Button, Select, Skeleton } from '@/components/ui';
import HotelCard from '@/components/hotel/HotelCard';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { listSupplyHotels } from '@/api/supplyHotels';
import { NIGHTS_BUCKETS } from '@/utils/supplyLabels';

export const EMPTY_CATALOG_RESULTS = 'По выбранным условиям отелей не нашлось';

function readParam(params: URLSearchParams, key: string): string {
  return params.get(key)?.trim() ?? '';
}

export default function TourCatalogPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const countryId = readParam(searchParams, 'countryId');
  const departureCityId = readParam(searchParams, 'departureCityId');
  const resortId = readParam(searchParams, 'resortId');
  const weekFrom = readParam(searchParams, 'weekFrom');
  const nightsBucket = readParam(searchParams, 'nightsBucket');
  const stars = readParam(searchParams, 'stars');
  const page = Math.max(1, Number(readParam(searchParams, 'page') || '1') || 1);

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

  const countryResorts = useMemo(
    () => (resortsQuery.data ?? []).filter((item) => item.parentId === countryId),
    [resortsQuery.data, countryId],
  );
  const resortBelongs = !resortId || countryResorts.some((item) => item.id === resortId);
  const effectiveResortId = resortBelongs ? resortId : '';
  const canLoad = Boolean(countryId && departureCityId);

  const hotelsQuery = useQuery({
    queryKey: [
      'supply',
      'hotels',
      countryId,
      departureCityId,
      effectiveResortId,
      weekFrom,
      nightsBucket,
      stars,
      page,
    ],
    queryFn: () =>
      listSupplyHotels({
        countryId,
        departureCityId,
        resortId: effectiveResortId || undefined,
        weekFrom: weekFrom || undefined,
        nightsBucket: nightsBucket ? Number(nightsBucket) : undefined,
        stars: stars ? Number(stars) : undefined,
        page,
        pageSize: 20,
      }),
    enabled: canLoad,
  });

  const patchParams = useCallback(
    (patch: Record<string, string | undefined>, resetPage = true) => {
      setSearchParams(
        (current) => {
          const next = new URLSearchParams(current);
          for (const [key, value] of Object.entries(patch)) {
            if (!value) next.delete(key);
            else next.set(key, value);
          }
          if (resetPage) next.delete('page');
          return next;
        },
        { replace: true },
      );
    },
    [setSearchParams],
  );

  const countryName = countriesQuery.data?.find((item) => item.id === countryId)?.name;
  const totalPages = hotelsQuery.data ? Math.max(1, Math.ceil(hotelsQuery.data.total / hotelsQuery.data.pageSize)) : 1;

  useEffect(() => {
    if (!hotelsQuery.data) return;
    if (page > totalPages) patchParams({ page: String(totalPages) }, false);
  }, [hotelsQuery.data, page, totalPages, patchParams]);

  return (
    <PageTransition>
      <div className="mx-auto max-w-7xl overflow-x-hidden px-4 py-8 sm:px-6 lg:px-8">
        <nav className="mb-6 flex items-center gap-2 text-sm text-warm-gray">
          <Link to="/" className="transition-colors hover:text-primary">
            Главная
          </Link>
          <ChevronRight size={14} />
          <span className="text-dark">Каталог отелей</span>
        </nav>

        <h1 className="font-heading text-2xl font-bold text-dark sm:text-3xl">Каталог отелей</h1>
        <p className="mt-2 text-sm text-warm-gray">Выберите страну и город вылета, чтобы увидеть отели и цену «от».</p>

        <div className="mt-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          <Select
            label="Страна"
            placeholder="Выберите страну"
            value={countryId}
            onChange={(value) => patchParams({ countryId: value, resortId: undefined })}
            options={(countriesQuery.data ?? []).map((item) => ({ value: item.id, label: item.name }))}
          />
          <Select
            label="Город вылета"
            placeholder="Выберите город вылета"
            value={departureCityId}
            onChange={(value) => patchParams({ departureCityId: value })}
            options={(citiesQuery.data ?? []).map((item) => ({ value: item.id, label: item.name }))}
          />
          <Select
            label="Курорт"
            placeholder="Все курорты"
            value={effectiveResortId}
            disabled={!countryId}
            onChange={(value) => patchParams({ resortId: value || undefined })}
            options={[
              { value: '', label: 'Все курорты' },
              ...countryResorts.map((item) => ({ value: item.id, label: item.name })),
            ]}
          />
          <div>
            <p className="mb-1.5 text-xs font-medium text-primary">Неделя вылета</p>
            <DateField
              id="catalog-week"
              ariaLabel="Неделя вылета"
              value={weekFrom || undefined}
              onChange={(value) => patchParams({ weekFrom: value })}
            />
          </div>
          <Select
            label="Продолжительность"
            placeholder="Любая"
            value={nightsBucket}
            onChange={(value) => patchParams({ nightsBucket: value || undefined })}
            options={[{ value: '', label: 'Любая' }, ...NIGHTS_BUCKETS.map((item) => ({ value: item.value, label: item.label }))]}
          />
          <Select
            label="Звёзды"
            placeholder="Любые"
            value={stars}
            onChange={(value) => patchParams({ stars: value || undefined })}
            options={[
              { value: '', label: 'Любые' },
              { value: '3', label: '3' },
              { value: '4', label: '4' },
              { value: '5', label: '5' },
            ]}
          />
        </div>

        <div className="mt-8">
          {!canLoad && (
            <p className="text-sm text-warm-gray">Укажите страну и город вылета.</p>
          )}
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
          {canLoad && hotelsQuery.data && hotelsQuery.data.items.length === 0 && hotelsQuery.data.total === 0 && (
            <p className="text-sm text-warm-gray">{EMPTY_CATALOG_RESULTS}</p>
          )}
          {canLoad && hotelsQuery.data && hotelsQuery.data.items.length === 0 && hotelsQuery.data.total > 0 && (
            <div className="space-y-4">
              <p className="text-sm text-warm-gray">На этой странице отелей нет.</p>
              <Button variant="secondary" onClick={() => patchParams({ page: String(totalPages) }, false)}>
                К последней странице
              </Button>
            </div>
          )}
          {canLoad && hotelsQuery.data && hotelsQuery.data.items.length > 0 && (
            <>
              <p className="mb-4 text-sm text-warm-gray">Найдено отелей: {hotelsQuery.data.total}</p>
              <div className="grid grid-cols-1 gap-6 sm:grid-cols-2 lg:grid-cols-3">
                {hotelsQuery.data.items.map((hotel) => (
                  <HotelCard
                    key={hotel.hotelId}
                    hotel={hotel}
                    priceFrom={hotel.priceFrom}
                    countryName={countryName}
                  />
                ))}
              </div>
              {totalPages > 1 && (
                <div className="mt-8 flex flex-wrap items-center justify-center gap-3">
                  <Button
                    variant="secondary"
                    disabled={page <= 1}
                    onClick={() => patchParams({ page: String(page - 1) }, false)}
                  >
                    Предыдущая страница
                  </Button>
                  <span className="text-sm text-warm-gray">
                    {page} / {totalPages}
                  </span>
                  <Button
                    variant="secondary"
                    disabled={page >= totalPages}
                    onClick={() => patchParams({ page: String(page + 1) }, false)}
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
