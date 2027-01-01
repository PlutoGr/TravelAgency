import { addCalendarDays, moscowToday, parseCalendarIso, weekStartMonday } from '@/utils/homeCalendar';
import { NIGHTS_BUCKETS, normalizePlace } from '@/utils/supplyLabels';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';

export const WEEK_ANY = 'any';
export const QUICK_COUNTRY_NAMES = ['Турция', 'Египет', 'ОАЭ', 'Таиланд', 'Мальдивы', 'Кипр'] as const;
export const DEFAULT_ADULTS = 2;
export const DEFAULT_NIGHTS = 7;

export const CATALOG_QUERY_KEYS = [
  'countryId',
  'departureCityId',
  'resortId',
  'weekFrom',
  'nightsBucket',
  'stars',
  'page',
  'adults',
  'childAges',
  'meals',
] as const;

export const HOTEL_QUERY_KEYS = [
  ...CATALOG_QUERY_KEYS,
  'dateFrom',
  'dateTo',
  'nightsFrom',
  'nightsTo',
  'sort',
] as const;

export type CatalogSearchState = {
  countryId: string;
  departureCityId: string;
  resortId: string;
  weekFrom: string;
  nightsBucket: string;
  stars: string;
  page: number;
  adults: number;
  childAges: number[];
  meals: string[];
};

export type HotelSearchState = CatalogSearchState & {
  dateFrom: string;
  dateTo: string;
  nightsFrom: number;
  nightsTo: number;
  sort: 'price' | 'date';
};

export function weekRangeFromDate(iso: string): { monday: string; sunday: string } {
  const monday = weekStartMonday(iso);
  return { monday, sunday: addCalendarDays(monday, 6) };
}

export function nearestCatalogWeek(today = moscowToday()): {
  monday: string;
  sunday: string;
  displayFrom: string;
} {
  const weekday = weekdayIndex(today);
  if (weekday === 6) {
    const monday = addCalendarDays(today, 1);
    return { monday, sunday: addCalendarDays(monday, 6), displayFrom: monday };
  }
  const monday = addCalendarDays(today, -weekday);
  return { monday, sunday: addCalendarDays(monday, 6), displayFrom: today };
}

function weekdayIndex(iso: string): number {
  const parts = parseCalendarIso(iso);
  if (!parts) return 0;
  const day = new Date(parts.year, parts.month - 1, parts.day).getDay();
  return day === 0 ? 6 : day - 1;
}

export function nightsFromBucket(bucket: string): { from: number; to: number } {
  if (bucket === '1') return { from: 6, to: 8 };
  if (bucket === '2') return { from: 9, to: 11 };
  if (bucket === '3') return { from: 12, to: 14 };
  return { from: DEFAULT_NIGHTS, to: DEFAULT_NIGHTS };
}

export function bucketFromNights(from: number, to: number): string {
  if (from === 6 && to === 8) return '1';
  if (from === 9 && to === 11) return '2';
  if (from === 12 && to === 14) return '3';
  return '';
}

function read(params: URLSearchParams, key: string): string {
  return params.get(key)?.trim() ?? '';
}

function parseIds(value: string): string[] {
  if (!value) return [];
  return value
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean);
}

function parseAges(value: string): number[] {
  return parseIds(value)
    .map((item) => Number(item))
    .filter((age) => Number.isInteger(age) && age >= 0 && age <= 17)
    .slice(0, 3);
}

function knownId(items: SupplyDictionaryItem[], id: string): boolean {
  return Boolean(id) && items.some((item) => item.id === id);
}

function findByName(items: SupplyDictionaryItem[], name: string): SupplyDictionaryItem | undefined {
  const needle = normalizePlace(name);
  return items.find((item) => normalizePlace(item.name) === needle);
}

export function defaultCityId(cities: SupplyDictionaryItem[]): string {
  return findByName(cities, 'Москва')?.id ?? cities[0]?.id ?? '';
}

export function defaultCountryId(countries: SupplyDictionaryItem[]): string {
  return findByName(countries, 'Турция')?.id ?? countries[0]?.id ?? '';
}

export function quickCountries(countries: SupplyDictionaryItem[]): SupplyDictionaryItem[] {
  const picked: SupplyDictionaryItem[] = [];
  const used = new Set<string>();
  for (const name of QUICK_COUNTRY_NAMES) {
    const match = findByName(countries, name);
    if (!match || used.has(match.id)) continue;
    picked.push(match);
    used.add(match.id);
  }
  for (const country of countries) {
    if (picked.length >= 6) break;
    if (used.has(country.id)) continue;
    picked.push(country);
    used.add(country.id);
  }
  return picked.slice(0, 6);
}

function validWeekFrom(value: string, today: string): string {
  if (value === WEEK_ANY) return WEEK_ANY;
  if (!parseCalendarIso(value)) return nearestCatalogWeek(today).monday;
  const range = weekRangeFromDate(value);
  if (range.sunday < today) return nearestCatalogWeek(today).monday;
  return range.monday;
}

export function resolveCatalogState(
  params: URLSearchParams,
  dictionaries: {
    countries: SupplyDictionaryItem[];
    cities: SupplyDictionaryItem[];
    resorts: SupplyDictionaryItem[];
    meals: SupplyDictionaryItem[];
  },
  today = moscowToday(),
): CatalogSearchState {
  const countryId = knownId(dictionaries.countries, read(params, 'countryId'))
    ? read(params, 'countryId')
    : defaultCountryId(dictionaries.countries);
  const departureCityId = knownId(dictionaries.cities, read(params, 'departureCityId'))
    ? read(params, 'departureCityId')
    : defaultCityId(dictionaries.cities);
  const resortRaw = read(params, 'resortId');
  const resortOk =
    Boolean(resortRaw) &&
    dictionaries.resorts.some((item) => item.id === resortRaw && item.parentId === countryId);
  const nightsRaw = read(params, 'nightsBucket');
  const starsRaw = read(params, 'stars');
  const adultsRaw = Number(read(params, 'adults') || String(DEFAULT_ADULTS));
  const mealIds = parseIds(read(params, 'meals')).filter((id) => knownId(dictionaries.meals, id));
  const pageRaw = Number(read(params, 'page') || '1');

  return {
    countryId,
    departureCityId,
    resortId: resortOk ? resortRaw : '',
    weekFrom: validWeekFrom(read(params, 'weekFrom'), today),
    nightsBucket: nightsRaw === '1' || nightsRaw === '2' || nightsRaw === '3' ? nightsRaw : '',
    stars: starsRaw === '3' || starsRaw === '4' || starsRaw === '5' ? starsRaw : '',
    page: Number.isInteger(pageRaw) && pageRaw > 0 ? pageRaw : 1,
    adults: Number.isInteger(adultsRaw) && adultsRaw >= 1 && adultsRaw <= 6 ? adultsRaw : DEFAULT_ADULTS,
    childAges: parseAges(read(params, 'childAges')),
    meals: mealIds,
  };
}

export function catalogStateToParams(state: CatalogSearchState): URLSearchParams {
  const params = new URLSearchParams();
  if (state.countryId) params.set('countryId', state.countryId);
  if (state.departureCityId) params.set('departureCityId', state.departureCityId);
  if (state.resortId) params.set('resortId', state.resortId);
  if (state.weekFrom) params.set('weekFrom', state.weekFrom);
  if (state.nightsBucket) params.set('nightsBucket', state.nightsBucket);
  if (state.stars) params.set('stars', state.stars);
  if (state.page > 1) params.set('page', String(state.page));
  if (state.adults !== DEFAULT_ADULTS) params.set('adults', String(state.adults));
  if (state.childAges.length > 0) params.set('childAges', state.childAges.join(','));
  if (state.meals.length > 0) params.set('meals', state.meals.join(','));
  return params;
}

export function catalogParamsNeedFill(current: URLSearchParams, state: CatalogSearchState): boolean {
  const next = catalogStateToParams(state);
  for (const key of ['countryId', 'departureCityId', 'weekFrom'] as const) {
    if ((current.get(key) ?? '') !== (next.get(key) ?? '')) return true;
  }
  if (read(current, 'countryId') && !knownEqual(current, next, 'countryId')) return true;
  if (read(current, 'resortId') && read(current, 'resortId') !== state.resortId) return true;
  if (read(current, 'stars') && read(current, 'stars') !== state.stars) return true;
  if (read(current, 'nightsBucket') && read(current, 'nightsBucket') !== state.nightsBucket) return true;
  if (read(current, 'weekFrom') && read(current, 'weekFrom') !== state.weekFrom) return true;
  if (read(current, 'departureCityId') && read(current, 'departureCityId') !== state.departureCityId) return true;
  return false;
}

function knownEqual(current: URLSearchParams, next: URLSearchParams, key: string): boolean {
  return (current.get(key) ?? '') === (next.get(key) ?? '');
}

function validHotelDate(value: string, today: string): string | null {
  if (!parseCalendarIso(value)) return null;
  if (value < today) return null;
  if (value > addCalendarDays(today, 365)) return null;
  return value;
}

export function resolveHotelState(
  params: URLSearchParams,
  dictionaries: {
    countries: SupplyDictionaryItem[];
    cities: SupplyDictionaryItem[];
    resorts: SupplyDictionaryItem[];
    meals: SupplyDictionaryItem[];
  },
  hotelCountryName: string | undefined,
  today = moscowToday(),
): HotelSearchState {
  const catalog = resolveCatalogState(params, dictionaries, today);
  const urlCountry = read(params, 'countryId');
  const hotelCountryId =
    dictionaries.countries.find((item) => normalizePlace(item.name) === normalizePlace(hotelCountryName ?? ''))?.id ?? '';
  const matchedCountry = knownId(dictionaries.countries, urlCountry)
    ? urlCountry
    : hotelCountryId || catalog.countryId;
  const nearest = nearestCatalogWeek(today);
  const week = catalog.weekFrom === WEEK_ANY ? nearest : weekRangeFromDate(catalog.weekFrom);
  const nights = nightsFromBucket(catalog.nightsBucket);
  const dateFrom = validHotelDate(read(params, 'dateFrom'), today) ?? (week.monday < today ? today : week.monday);
  const dateToRaw = validHotelDate(read(params, 'dateTo'), today);
  const dateTo = dateToRaw && dateToRaw >= dateFrom ? dateToRaw : week.sunday < dateFrom ? dateFrom : week.sunday;
  const nightsFromRaw = read(params, 'nightsFrom');
  const nightsToRaw = read(params, 'nightsTo');
  const nightsFrom = nightsFromRaw === '' ? nights.from : Number(nightsFromRaw);
  const nightsTo = nightsToRaw === '' ? nights.to : Number(nightsToRaw);
  const sort = read(params, 'sort') === 'date' ? 'date' : 'price';

  return {
    ...catalog,
    countryId: matchedCountry || catalog.countryId,
    dateFrom,
    dateTo,
    nightsFrom,
    nightsTo,
    sort,
  };
}

export function hotelStateToParams(state: HotelSearchState): URLSearchParams {
  const params = catalogStateToParams(state);
  params.set('dateFrom', state.dateFrom);
  params.set('dateTo', state.dateTo);
  params.set('nightsFrom', String(state.nightsFrom));
  params.set('nightsTo', String(state.nightsTo));
  if (state.adults === DEFAULT_ADULTS) params.set('adults', String(state.adults));
  if (state.sort !== 'price') params.set('sort', state.sort);
  return params;
}

export function hotelHref(hotelId: string, catalog: CatalogSearchState, today = moscowToday()): string {
  const nearest = nearestCatalogWeek(today);
  const week = catalog.weekFrom === WEEK_ANY ? nearest : weekRangeFromDate(catalog.weekFrom);
  const nights = catalog.nightsBucket ? nightsFromBucket(catalog.nightsBucket) : { from: DEFAULT_NIGHTS, to: DEFAULT_NIGHTS };
  const dateFrom = week.monday < today ? today : week.monday;
  const dateTo = week.sunday < dateFrom ? dateFrom : week.sunday;
  const params = hotelStateToParams({
    ...catalog,
    dateFrom,
    dateTo,
    nightsFrom: nights.from,
    nightsTo: nights.to,
    sort: 'price',
  });
  return `/tours/${hotelId}?${params.toString()}`;
}

export function catalogHrefFromHotel(params: URLSearchParams): string {
  const next = new URLSearchParams();
  for (const key of CATALOG_QUERY_KEYS) {
    const value = params.get(key);
    if (value) next.set(key, value);
  }
  const query = next.toString();
  return query ? `/tours?${query}` : '/tours';
}

const CARD_MONTHS = ['янв', 'фев', 'мар', 'апр', 'мая', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'] as const;

function pad2(value: number): string {
  return String(value).padStart(2, '0');
}

/** Короткая дата для свёрнутой карточки: на 1024 значение остаётся в двух строках. */
export function formatFilterCardDate(dateFrom: string, dateTo?: string): string {
  const from = parseCalendarIso(dateFrom);
  if (!from) return '';
  const to = dateTo ? parseCalendarIso(dateTo) : null;
  const month = CARD_MONTHS[from.month - 1];
  if (!to || (to.year === from.year && to.month === from.month && to.day === from.day)) {
    return `${from.day} ${month}`;
  }
  if (from.year !== to.year) {
    return `${pad2(from.day)}.${pad2(from.month)}.${String(from.year).slice(-2)}–${pad2(to.day)}.${pad2(to.month)}.${String(to.year).slice(-2)}`;
  }
  if (from.month !== to.month) {
    return `${from.day} ${month} – ${to.day} ${CARD_MONTHS[to.month - 1]}`;
  }
  return `${from.day}–${to.day} ${month}`;
}

export function catalogSummary(weekFrom: string, nightsBucket: string): string {
  const nights = NIGHTS_BUCKETS.find((item) => item.value === nightsBucket)?.label ?? 'любая длит.';
  if (weekFrom === WEEK_ANY) return `Любые даты\n${nights}`;
  const range = weekRangeFromDate(weekFrom);
  const today = moscowToday();
  const from = range.monday < today && range.sunday >= today ? today : range.monday;
  return `${formatFilterCardDate(from, range.sunday)}\n${nights}`;
}

export function hotelSummary(dateFrom: string, dateTo: string, nightsFrom: number, nightsTo: number): string {
  const dates = formatFilterCardDate(dateFrom, dateTo) || 'Выберите даты';
  const nights = nightsFrom === nightsTo ? `${nightsFrom} ноч.` : `${nightsFrom}–${nightsTo} ноч.`;
  return `${dates}\n${nights}`;
}

export function mealsLabel(mealIds: string[], options: SupplyDictionaryItem[]): string {
  if (mealIds.length === 0) return 'любое питание';
  const names = options.filter((item) => mealIds.includes(item.id)).map((item) => item.name);
  return names.length > 0 ? names.join(', ') : 'любое питание';
}

export function starsLabel(stars: string): string {
  return stars ? `${stars}★` : 'любые звёзды';
}

export function guestsLabel(adults: number, childAges: number[]): string {
  const adultWord = adults === 1 ? 'взрослый' : adults < 5 ? 'взрослых' : 'взрослых';
  const adultText = `${adults} ${adultWord}`;
  if (childAges.length === 0) return adultText;
  const count = childAges.length;
  const childWord = count === 1 ? 'ребёнок' : count < 5 ? 'ребёнка' : 'детей';
  return `${adultText}, ${count} ${childWord}`;
}

export function resetCatalogExtras(state: CatalogSearchState, today = moscowToday()): CatalogSearchState {
  return {
    ...state,
    resortId: '',
    weekFrom: nearestCatalogWeek(today).monday,
    nightsBucket: '',
    stars: '',
    page: 1,
    adults: DEFAULT_ADULTS,
    childAges: [],
    meals: [],
  };
}

export function resetHotelSearch(state: HotelSearchState, today = moscowToday()): HotelSearchState {
  const week = nearestCatalogWeek(today);
  return {
    ...state,
    resortId: state.resortId,
    weekFrom: week.monday,
    nightsBucket: '',
    dateFrom: week.displayFrom,
    dateTo: week.sunday,
    nightsFrom: DEFAULT_NIGHTS,
    nightsTo: DEFAULT_NIGHTS,
    adults: DEFAULT_ADULTS,
    childAges: [],
    meals: [],
    sort: 'price',
    page: 1,
  };
}
