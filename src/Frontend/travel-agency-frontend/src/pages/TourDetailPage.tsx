import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { ChevronRight, Heart, MapPin } from 'lucide-react';
import clsx from 'clsx';
import { PageTransition } from '@/components/common';
import { Button, Modal, Skeleton, StarRating } from '@/components/ui';
import HotelSearchPanel from '@/components/hotel/HotelSearchPanel';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { getSupplyHotel } from '@/api/supplyHotels';
import {
  actualizeSupplyOffer,
  readSupplySearch,
  startSupplySearch,
  type ActualizeResult,
  type SearchOffer,
  type SearchQuery,
} from '@/api/supplySearch';
import { createBooking } from '@/api/bookings';
import { httpStatus, isGuid } from '@/api/httpError';
import { useFavoritesStore } from '@/store/favoritesStore';
import { useAuthStore } from '@/store/authStore';
import { useUIStore } from '@/store/uiStore';
import { formatDate, formatFromMoney, formatMoney } from '@/utils/format';
import { availabilityLabel, daysBetween, nightsBucketLabel } from '@/utils/supplyLabels';
import { moscowToday } from '@/utils/homeCalendar';
import {
  catalogHrefFromHotel,
  hotelStateToParams,
  resetHotelSearch,
  resolveHotelState,
  weekRangeFromDate,
  type HotelSearchState,
} from '@/utils/hotelSearchQuery';

const POLL_MS = 1500;

type FieldErrors = Partial<Record<'dateFrom' | 'dateTo' | 'nights' | 'adults' | 'children' | 'country' | 'city', string>>;

function DetailSkeleton() {
  return (
    <div className="mx-auto max-w-7xl px-4 py-8 sm:px-6 lg:px-8">
      <Skeleton className="mb-6 h-4 w-48" />
      <Skeleton variant="rectangular" className="h-40 w-full md:h-64" />
      <Skeleton className="mt-6 h-8 w-3/4" />
    </div>
  );
}

function queryKey(state: HotelSearchState): string {
  return JSON.stringify({
    departureCityId: state.departureCityId,
    countryId: state.countryId,
    dateFrom: state.dateFrom,
    dateTo: state.dateTo,
    nightsFrom: state.nightsFrom,
    nightsTo: state.nightsTo,
    adults: state.adults,
    childAges: state.childAges,
    meals: state.meals,
  });
}

export default function TourDetailPage() {
  const { id = '' } = useParams<{ id: string }>();
  const [searchParams, setSearchParams] = useSearchParams();
  const navigate = useNavigate();
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const openAuthModal = useUIStore((s) => s.openAuthModal);
  const authIntent = useUIStore((s) => s.authIntent);
  const isAuthModalOpen = useUIStore((s) => s.isAuthModalOpen);
  const clearAuthIntent = useUIStore((s) => s.clearAuthIntent);
  const pendingGuestAction = useRef<{ kind: 'actualize' | 'book'; offerId: string } | null>(null);
  const { toggleFavorite, isFavorite } = useFavoritesStore();
  const today = moscowToday();

  const hotelQuery = useQuery({
    queryKey: ['supply', 'hotel', id, searchParams.get('departureCityId')],
    queryFn: () => getSupplyHotel(id, searchParams.get('departureCityId') || undefined),
    enabled: isGuid(id),
    placeholderData: (previous, previousQuery) =>
      previousQuery?.queryKey[2] === id ? previous : undefined,
  });
  const countriesQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'countries'],
    queryFn: () => getSupplyDictionary('countries'),
  });
  const citiesQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'departure-cities'],
    queryFn: () => getSupplyDictionary('departure-cities'),
  });
  const mealsQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'meals'],
    queryFn: () => getSupplyDictionary('meals'),
  });
  const resortsQuery = useQuery({
    queryKey: ['supply', 'dictionaries', 'resorts'],
    queryFn: () => getSupplyDictionary('resorts'),
  });

  const dictionariesReady =
    countriesQuery.isSuccess && citiesQuery.isSuccess && mealsQuery.isSuccess && resortsQuery.isSuccess;

  const state = useMemo(
    () =>
      resolveHotelState(
        searchParams,
        {
          countries: countriesQuery.data ?? [],
          cities: citiesQuery.data ?? [],
          resorts: resortsQuery.data ?? [],
          meals: mealsQuery.data ?? [],
        },
        hotelQuery.data?.country,
        today,
      ),
    [
      searchParams,
      countriesQuery.data,
      citiesQuery.data,
      resortsQuery.data,
      mealsQuery.data,
      hotelQuery.data?.country,
      today,
    ],
  );

  useEffect(() => {
    if (!dictionariesReady || !hotelQuery.data) return;
    const next = hotelStateToParams(state);
    if (next.toString() === searchParams.toString()) return;
    setSearchParams(next, { replace: true });
  }, [dictionariesReady, hotelQuery.data, searchParams, state, setSearchParams]);

  const [errors, setErrors] = useState<FieldErrors>({});
  const [offers, setOffers] = useState<SearchOffer[]>([]);
  const [progress, setProgress] = useState(0);
  const [searching, setSearching] = useState(false);
  const [searchError, setSearchError] = useState<string | null>(null);
  const [emptySearch, setEmptySearch] = useState(false);
  const [searchDone, setSearchDone] = useState(false);
  const submittedParty = useRef<{ adults: number; childAges: number[] } | null>(null);
  const [submittedKey, setSubmittedKey] = useState<string | null>(null);
  const searchGen = useRef(0);
  const actualizeGen = useRef(0);
  const cursorRef = useRef<string | undefined>(undefined);
  const completedRef = useRef(false);
  const [actualizingId, setActualizingId] = useState<string | null>(null);
  const [selectedOfferId, setSelectedOfferId] = useState<string | null>(null);
  const [actualize, setActualize] = useState<ActualizeResult | null>(null);
  const [actualizeError, setActualizeError] = useState<string | null>(null);
  const [priceConfirm, setPriceConfirm] = useState(false);
  const [comment, setComment] = useState('');
  const [bookingOffer, setBookingOffer] = useState<SearchOffer | null>(null);
  const [bookingOpen, setBookingOpen] = useState(false);
  const [bookingError, setBookingError] = useState<string | null>(null);
  const [unconfirmed, setUnconfirmed] = useState(false);
  const [createdBookingId, setCreatedBookingId] = useState<string | null>(null);
  const [bookingSubmitting, setBookingSubmitting] = useState(false);
  const submitting = useRef(false);
  const [weeksOpen, setWeeksOpen] = useState(false);

  useEffect(() => {
    return () => {
      searchGen.current += 1;
    };
  }, []);

  const hotel = hotelQuery.data;
  const favorite = hotel ? isFavorite(hotel.hotelId) : false;
  const selectedOffer = offers.find((offer) => offer.offerId === selectedOfferId) ?? null;
  const stale = Boolean(submittedKey && submittedKey !== queryKey(state) && (offers.length > 0 || searchDone));

  function applyState(next: HotelSearchState, replace = false) {
    setSearchParams(hotelStateToParams(next), { replace });
  }

  function validate(current: HotelSearchState): SearchQuery | null {
    const next: FieldErrors = {};
    if (!current.countryId) next.country = 'Выберите страну';
    if (!current.departureCityId) next.city = 'Выберите город вылета';
    if (!current.dateFrom || current.dateFrom < today) next.dateFrom = 'Дата вылета не раньше сегодняшнего дня';
    if (!current.dateTo || current.dateTo < current.dateFrom) next.dateTo = 'Дата «по» должна быть не раньше даты «с»';
    if (current.dateFrom && daysBetween(today, current.dateFrom) > 365) next.dateFrom = 'Дата не дальше 365 дней';
    if (current.dateTo && daysBetween(today, current.dateTo) > 365) next.dateTo = 'Дата не дальше 365 дней';
    if (
      !Number.isInteger(current.nightsFrom) ||
      !Number.isInteger(current.nightsTo) ||
      current.nightsFrom < 1 ||
      current.nightsTo > 30 ||
      current.nightsFrom > current.nightsTo
    ) {
      next.nights = 'Число ночей от 1 до 30';
    }
    if (!Number.isInteger(current.adults) || current.adults < 1 || current.adults > 6) next.adults = 'Взрослых от 1 до 6';
    if (current.childAges.some((age) => !Number.isInteger(age) || age < 0 || age > 17)) {
      next.children = 'Возраст ребёнка от 0 до 17';
    }
    if (current.childAges.length > 3) next.children = 'Не больше трёх детей';
    setErrors(next);
    if (Object.keys(next).length > 0) return null;
    return {
      departureCityId: current.departureCityId,
      countryId: current.countryId,
      resortIds: [],
      hotelIds: [id],
      dateFrom: current.dateFrom,
      dateTo: current.dateTo,
      nightsFrom: current.nightsFrom,
      nightsTo: current.nightsTo,
      adults: current.adults,
      childAges: current.childAges,
      meals: current.meals,
    };
  }

  async function poll(searchId: string, gen: number) {
    while (searchGen.current === gen) {
      try {
        const page = await readSupplySearch(searchId, cursorRef.current);
        if (searchGen.current !== gen) return;
        if (page.cursor) cursorRef.current = page.cursor;
        setProgress(page.progress);
        if (page.offers.length > 0) {
          setOffers((current) => {
            const seen = new Set(current.map((item) => item.offerId));
            const extra = page.offers.filter((item) => !seen.has(item.offerId));
            return extra.length === 0 ? current : [...current, ...extra];
          });
        }
        if (page.completed) {
          completedRef.current = true;
          setSearching(false);
          setSearchDone(true);
          setOffers((current) => {
            setEmptySearch(current.length === 0);
            return current;
          });
          return;
        }
        await new Promise((resolve) => setTimeout(resolve, POLL_MS));
      } catch (error) {
        if (searchGen.current !== gen) return;
        setSearching(false);
        if (httpStatus(error) === 404) {
          setSearchError('Сессия поиска устарела. Повторите поиск.');
        } else {
          setSearchError('Не удалось получить предложения. Повторите поиск.');
        }
        return;
      }
    }
  }

  async function runSearch(current = state) {
    const query = validate(current);
    if (!query) return;
    const gen = ++searchGen.current;
    submittedParty.current = { adults: query.adults, childAges: query.childAges };
    setSubmittedKey(queryKey(current));
    setOffers([]);
    setProgress(0);
    setSearchError(null);
    setEmptySearch(false);
    setSearchDone(false);
    actualizeGen.current += 1;
    setActualizingId(null);
    setActualize(null);
    setSelectedOfferId(null);
    setBookingOffer(null);
    setBookingOpen(false);
    setPriceConfirm(false);
    setSearching(true);
    cursorRef.current = undefined;
    completedRef.current = false;
    applyState(current, true);
    try {
      const started = await startSupplySearch(query);
      if (searchGen.current !== gen) return;
      await poll(started.searchId, gen);
    } catch {
      if (searchGen.current !== gen) return;
      setSearching(false);
      setSearchError('Не удалось начать поиск. Повторите поиск.');
    }
  }

  function onReset() {
    searchGen.current += 1;
    setOffers([]);
    setEmptySearch(false);
    setSearchError(null);
    setSearchDone(false);
    setSearching(false);
    setSubmittedKey(null);
    applyState(resetHotelSearch(state, today));
  }

  async function onActualize(offer: SearchOffer) {
    if (stale) return;
    if (!isAuthenticated) {
      pendingGuestAction.current = { kind: 'actualize', offerId: offer.offerId };
      openAuthModal('login', { type: 'request', tourId: id, offerId: offer.offerId });
      return;
    }
    const gen = ++actualizeGen.current;
    setSelectedOfferId(offer.offerId);
    setActualize(null);
    setActualizeError(null);
    setPriceConfirm(false);
    setActualizingId(offer.offerId);
    setBookingOpen(false);
    try {
      const result = await actualizeSupplyOffer(offer.offerId);
      if (actualizeGen.current !== gen) return;
      setActualize(result);
      if (result.status === 'PriceChanged' || result.status === 'NotAvailable' || result.availability === 'none') {
        setBookingOpen(false);
      }
    } catch (error) {
      if (actualizeGen.current !== gen) return;
      const status = httpStatus(error);
      if (status === 404) setActualizeError('предложение устарело, повторите поиск');
      else if (status === 429) setActualizeError('Превышен лимит уточнений, попробуйте позже');
      else setActualizeError('Не удалось уточнить цену. Можно повторить.');
    } finally {
      if (actualizeGen.current === gen) setActualizingId(null);
    }
  }

  function offerBlocked(offer: SearchOffer): boolean {
    if (stale) return true;
    if (offer.availability === 'none') return true;
    if (actualizingId === offer.offerId) return true;
    if (selectedOfferId !== offer.offerId || !actualize) return false;
    return actualize.status === 'NotAvailable' || actualize.availability === 'none';
  }

  function onBook(offer: SearchOffer) {
    if (stale) return;
    if (!isAuthenticated) {
      pendingGuestAction.current = { kind: 'book', offerId: offer.offerId };
      openAuthModal('login', { type: 'request', tourId: id, offerId: offer.offerId });
      return;
    }
    setSelectedOfferId(offer.offerId);
    if (offerBlocked(offer)) return;
    if (selectedOfferId === offer.offerId && actualize?.status === 'PriceChanged' && !priceConfirm) {
      return;
    }
    setBookingOffer(offer);
    setBookingError(null);
    setUnconfirmed(false);
    setCreatedBookingId(null);
    setBookingOpen(true);
  }

  async function submitBooking() {
    const offer = bookingOffer ?? selectedOffer;
    if (!offer || submitting.current) return;
    if (offerBlocked(offer)) {
      setBookingOpen(false);
      return;
    }
    if (selectedOfferId === offer.offerId && actualize?.status === 'PriceChanged' && !priceConfirm) {
      setBookingOpen(false);
      return;
    }
    const party = submittedParty.current;
    if (!party) return;
    submitting.current = true;
    setBookingSubmitting(true);
    setBookingError(null);
    try {
      const booking = await createBooking({
        offerId: offer.offerId,
        party,
        comment: comment.trim() || undefined,
      });
      if (booking.offer && booking.offer.priceConfirmed === false) {
        setUnconfirmed(true);
        setCreatedBookingId(booking.id);
        setBookingError(null);
        return;
      }
      navigate(`/dashboard/bookings/${booking.id}`);
    } catch (error) {
      if (httpStatus(error) === 409) {
        setBookingError('предложение устарело, повторите поиск');
      } else {
        setBookingError('Не удалось создать заявку');
      }
    } finally {
      submitting.current = false;
      setBookingSubmitting(false);
    }
  }

  useEffect(() => {
    if (!isAuthenticated || isAuthModalOpen) return;
    if (authIntent?.type !== 'request' || authIntent.tourId !== id) return;
    const offerId = authIntent.offerId;
    const offer = offers.find((item) => item.offerId === offerId) ?? null;
    if (!offer) return;
    const pending = pendingGuestAction.current;
    pendingGuestAction.current = null;
    clearAuthIntent();
    if (pending?.kind === 'actualize' || !pending) {
      void onActualize(offer);
      return;
    }
    onBook(offer);
  }, [isAuthenticated, isAuthModalOpen, authIntent, id, offers, clearAuthIntent]);

  if (!isGuid(id) || (hotelQuery.isError && httpStatus(hotelQuery.error) === 404)) {
    return (
      <PageTransition>
        <div className="flex min-h-[60vh] flex-col items-center justify-center gap-4 px-4 text-center">
          <h1 className="font-heading text-2xl font-bold text-dark">Отель не найден</h1>
          <Link to={catalogHrefFromHotel(searchParams)}>
            <Button variant="primary">Вернуться в каталог</Button>
          </Link>
        </div>
      </PageTransition>
    );
  }

  if (hotelQuery.isLoading) return <DetailSkeleton />;

  if (hotelQuery.isError || !hotel) {
    return (
      <PageTransition>
        <div role="alert" className="flex min-h-[60vh] flex-col items-center justify-center gap-4 px-4 text-center">
          <h1 className="font-heading text-2xl font-bold text-dark">Не удалось загрузить отель</h1>
          <Button variant="secondary" onClick={() => hotelQuery.refetch()}>
            Повторить
          </Button>
        </div>
      </PageTransition>
    );
  }

  const minPrice = hotel.weeks.reduce<number | null>((min, week) => {
    if (min == null || week.amountRub < min) return week.amountRub;
    return min;
  }, null);

  const sortedOffers = [...offers].sort((left, right) => {
    if (state.sort === 'date') return left.departureDate.localeCompare(right.departureDate) || left.priceRub - right.priceRub;
    return left.priceRub - right.priceRub || left.departureDate.localeCompare(right.departureDate);
  });

  const catalogBack = catalogHrefFromHotel(searchParams);

  return (
    <PageTransition>
      <div className="mx-auto max-w-7xl overflow-x-hidden px-4 py-6 sm:px-6 lg:px-8">
        <nav className="mb-4 flex flex-wrap items-center gap-2 text-sm text-warm-gray">
          <Link to="/" className="hover:text-primary">Главная</Link>
          <ChevronRight size={14} />
          <Link to={catalogBack} className="hover:text-primary">Каталог</Link>
          <ChevronRight size={14} />
          <span className="text-dark">{hotel.name}</span>
        </nav>

        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            {hotel.stars != null && hotel.stars > 0 && <StarRating rating={hotel.stars} />}
            <h1 className="mt-2 font-heading text-2xl font-bold text-dark sm:text-3xl">{hotel.name}</h1>
            <p className="mt-2 flex items-center gap-1.5 text-sm text-warm-gray">
              <MapPin size={15} className="text-terracotta" />
              {hotel.country}, {hotel.resort}
            </p>
            {minPrice != null && (
              <p className="mt-2 font-heading text-xl font-bold text-primary">{formatFromMoney(minPrice, 'RUB')}</p>
            )}
          </div>
          <button
            type="button"
            onClick={() => {
              if (!isAuthenticated) {
                openAuthModal('login', { type: 'favorite', tourId: hotel.hotelId });
                return;
              }
              toggleFavorite(hotel.hotelId, {
                hotelId: hotel.hotelId,
                name: hotel.name,
                country: hotel.country,
                resort: hotel.resort,
                stars: hotel.stars,
                missing: false,
              });
            }}
            aria-label={favorite ? 'Убрать из избранного' : 'Добавить в избранное'}
            className={clsx(
              'flex min-h-11 items-center gap-2 rounded-[12px] px-4 py-2.5 text-sm font-medium',
              favorite ? 'bg-red-50 text-red-500' : 'text-warm-gray hover:bg-sand',
            )}
          >
            <Heart size={18} className={favorite ? 'fill-red-500 text-red-500' : ''} />
            {favorite ? 'В избранном' : 'Добавить в избранное'}
          </button>
        </div>

        <section className="mt-4">
          <h2 className="mb-3 font-heading text-xl font-bold text-dark">Поиск предложений</h2>
          {(countriesQuery.isError || citiesQuery.isError || mealsQuery.isError) && (
            <div role="alert" className="mb-3 rounded-[16px] border border-terracotta/30 bg-terracotta/5 px-4 py-3 text-sm">
              <p>Не удалось загрузить справочники</p>
              <Button
                className="mt-3"
                variant="secondary"
                size="sm"
                onClick={() => {
                  void countriesQuery.refetch();
                  void citiesQuery.refetch();
                  void mealsQuery.refetch();
                }}
              >
                Повторить
              </Button>
            </div>
          )}
          <HotelSearchPanel
            value={state}
            cities={citiesQuery.data ?? []}
            meals={mealsQuery.data ?? []}
            countryName={hotel.country}
            onChange={(next) => applyState(next)}
            onSearch={(next) => void runSearch(next && 'countryId' in next ? next : state)}
            onReset={onReset}
          />
          {errors.city && <p className="mt-2 text-sm text-terracotta">{errors.city}</p>}
          {errors.country && <p className="mt-2 text-sm text-terracotta">{errors.country}</p>}
          {errors.dateFrom && <p className="mt-2 text-sm text-terracotta">{errors.dateFrom}</p>}
          {errors.dateTo && <p className="mt-2 text-sm text-terracotta">{errors.dateTo}</p>}
          {errors.nights && <p className="mt-2 text-sm text-terracotta">{errors.nights}</p>}
          {errors.children && <p className="mt-2 text-sm text-terracotta">{errors.children}</p>}
        </section>

        <div className="mt-4 h-40 w-full rounded-[16px] bg-sand md:h-64" aria-hidden="true" />

        <section className="mt-8">
          <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
            <h2 className="font-heading text-xl font-bold text-dark">Предложения</h2>
            {offers.length > 0 && (
              <label className="text-sm text-dark">
                Сортировка предложений
                <select
                  aria-label="Сортировка предложений"
                  className="ml-2 min-h-11 rounded-[12px] border border-sand px-3"
                  value={state.sort}
                  onChange={(event) => applyState({ ...state, sort: event.target.value === 'date' ? 'date' : 'price' })}
                >
                  <option value="price">Сначала дешевле</option>
                  <option value="date">Сначала ранний вылет</option>
                </select>
              </label>
            )}
          </div>
          {searching && (
            <p className="text-sm text-warm-gray">
              Идёт поиск: {progress}%. Уже получено предложений: {offers.length}
            </p>
          )}
          {searchDone && !searching && !searchError && <p className="text-sm text-warm-gray">Найдено предложений: {offers.length}</p>}
          {stale && (
            <p className="mt-2 text-sm text-terracotta">Условия изменены. Нажмите «Найти предложения»</p>
          )}
          {searchError && (
            <div role="alert" className="rounded-[16px] border border-terracotta/30 bg-terracotta/5 px-4 py-3 text-sm">
              <p>{searchError}</p>
              <Button className="mt-3" variant="secondary" size="sm" onClick={() => void runSearch()}>
                Повторить поиск
              </Button>
            </div>
          )}
          {emptySearch && !searching && !searchError && (
            <div className="space-y-3">
              <p className="text-sm text-warm-gray">На выбранные даты предложений не нашлось. Измените условия или сбросьте их.</p>
              <Button variant="secondary" onClick={onReset}>
                Сбросить
              </Button>
            </div>
          )}
          <div className="mt-4 space-y-3">
            {sortedOffers.map((offer) => (
              <div key={offer.offerId} className="rounded-[16px] bg-white p-4 shadow-card">
                <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
                  <div>
                    <p className="font-medium text-dark">{offer.roomName}</p>
                    <p className="text-sm text-warm-gray">
                      {formatDate(offer.departureDate)} · {offer.nights} ноч. · {offer.meal}
                    </p>
                    <p className="text-sm text-warm-gray">
                      {offer.flightIncluded ? 'перелёт включён' : 'без перелёта'} · {availabilityLabel(offer.availability)}
                    </p>
                    <p className="mt-1 font-heading text-lg font-bold text-primary">{formatMoney(offer.priceRub, 'RUB')}</p>
                  </div>
                  <div className="flex flex-wrap gap-2">
                    <Button variant="secondary" disabled={stale} onClick={() => void onActualize(offer)}>
                      Уточнить цену
                    </Button>
                    <Button variant="terracotta" disabled={offerBlocked(offer)} onClick={() => onBook(offer)}>
                      Оставить заявку
                    </Button>
                  </div>
                </div>
                {selectedOfferId === offer.offerId && actualize && (
                  <div className="mt-3 space-y-1 text-sm">
                    {actualize.priceRub != null && <p>Уточнённая цена: {formatMoney(actualize.priceRub, 'RUB')}</p>}
                    {actualize.status === 'PriceChanged' && (
                      <p>
                        прежняя цена {formatMoney(offer.priceRub, 'RUB')}, новая цена{' '}
                        {actualize.priceRub != null ? formatMoney(actualize.priceRub, 'RUB') : 'нет данных'}
                      </p>
                    )}
                    {actualize.status === 'PriceChanged' && !priceConfirm && (
                      <Button size="sm" onClick={() => setPriceConfirm(true)}>
                        Подтвердить новую цену
                      </Button>
                    )}
                    {actualize.status === 'PriceChanged' && priceConfirm && <p>Новая цена подтверждена</p>}
                    <p>{availabilityLabel(actualize.availability)}</p>
                    {actualize.flights.map((flight) => (
                      <p key={flight.flightNumber}>
                        {flight.carrier} {flight.flightNumber}: {flight.fromAirport} → {flight.toAirport}
                      </p>
                    ))}
                    {actualize.surcharges.map((item) => (
                      <p key={item.name}>
                        {item.name}: {formatMoney(item.amount, item.currency)}
                      </p>
                    ))}
                    {actualize.status === 'Failed' && <p>Уточнение не удалось, можно повторить.</p>}
                  </div>
                )}
                {selectedOfferId === offer.offerId && actualizeError && (
                  <p className="mt-2 text-sm text-terracotta">{actualizeError}</p>
                )}
              </div>
            ))}
          </div>
        </section>

        <section className="mt-8">
          <button
            type="button"
            className="flex min-h-11 w-full items-center justify-between rounded-[16px] bg-white px-4 py-3 text-left shadow-card"
            aria-expanded={weeksOpen}
            onClick={() => setWeeksOpen((open) => !open)}
          >
            <span className="font-heading text-lg font-bold text-dark">Цены «от» по неделям</span>
            <span className="text-sm text-warm-gray">{weeksOpen ? 'Свернуть' : 'Показать'}</span>
          </button>
          {weeksOpen && (
            <div className="mt-3">
              {hotel.weeks.length === 0 ? (
                <p className="text-sm text-warm-gray">Сохранённых цен пока нет. Запустите поиск на свои даты.</p>
              ) : (
                <div className="overflow-x-auto">
                  <table className="min-w-full text-left text-sm">
                    <thead>
                      <tr className="text-warm-gray">
                        <th className="py-2 pr-4 font-medium">Неделя</th>
                        <th className="py-2 pr-4 font-medium">Ночи</th>
                        <th className="py-2 pr-4 font-medium">Питание</th>
                        <th className="py-2 font-medium">Цена</th>
                      </tr>
                    </thead>
                    <tbody>
                      {hotel.weeks.map((week) => (
                        <tr key={`${week.week}-${week.nightsBucket}-${week.departureCityId}`} className="border-t border-sand">
                          <td className="py-2 pr-4">
                            <button
                              type="button"
                              className="text-left text-primary"
                              onClick={() => {
                                const meal = (mealsQuery.data ?? []).find((item) => item.name === week.meal);
                                const nights =
                                  week.nightsBucket === 1
                                    ? { from: 6, to: 8 }
                                    : week.nightsBucket === 2
                                      ? { from: 9, to: 11 }
                                      : { from: 12, to: 14 };
                                const range = weekRangeFromDate(week.week);
                                const dateFrom = range.monday < today ? today : range.monday;
                                const dateTo = range.sunday < dateFrom ? dateFrom : range.sunday;
                                applyState({
                                  ...state,
                                  weekFrom: range.monday,
                                  dateFrom,
                                  dateTo,
                                  nightsFrom: nights.from,
                                  nightsTo: nights.to,
                                  meals: meal ? [meal.id] : state.meals,
                                });
                              }}
                            >
                              {formatDate(week.week)}
                            </button>
                          </td>
                          <td className="py-2 pr-4">{nightsBucketLabel(week.nightsBucket)}</td>
                          <td className="py-2 pr-4">{week.meal}</td>
                          <td className="py-2">{formatFromMoney(week.amountRub, 'RUB')}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}
        </section>

        <Modal isOpen={bookingOpen && bookingOffer != null} onClose={() => setBookingOpen(false)} title="Заявка на предложение">
          {bookingOffer && (
            <>
              <p className="text-sm text-warm-gray">
                {bookingOffer.roomName}, {formatDate(bookingOffer.departureDate)}, {bookingOffer.nights} ноч.
              </p>
              <label className="mt-4 block text-sm text-dark">
                Комментарий
                <textarea
                  aria-label="Комментарий"
                  className="mt-1 w-full rounded-[12px] border border-sand px-3 py-2"
                  value={comment}
                  onChange={(event) => setComment(event.target.value)}
                />
              </label>
              {bookingError && (
                <p className="mt-2 text-sm text-terracotta">
                  {bookingError}{' '}
                  {bookingError.includes('устарело') ? (
                    <button type="button" className="font-medium text-primary" onClick={() => void runSearch()}>
                      Повторить поиск
                    </button>
                  ) : null}
                </p>
              )}
              {unconfirmed && (
                <p className="mt-2 text-sm text-amber-800">
                  Цена не подтверждена
                  {createdBookingId ? (
                    <>
                      {' '}
                      <Link to={`/dashboard/bookings/${createdBookingId}`} className="font-medium text-primary">
                        Открыть заявку
                      </Link>
                    </>
                  ) : null}
                </p>
              )}
              <div className="mt-4 flex gap-3">
                <Button onClick={() => void submitBooking()} disabled={bookingSubmitting || unconfirmed}>
                  Отправить заявку
                </Button>
                <Button variant="secondary" onClick={() => setBookingOpen(false)}>
                  Отмена
                </Button>
              </div>
            </>
          )}
        </Modal>
      </div>
    </PageTransition>
  );
}
