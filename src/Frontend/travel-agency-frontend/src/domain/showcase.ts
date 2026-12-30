import { addCalendarDays, moscowToday } from '@/utils/homeCalendar';
import { formatDate } from '@/utils/format';
import type { SupplyDictionaryItem } from '@/api/supplyDictionaries';

export const SHOWCASE_DEFAULT_SPAN_DAYS = 14;
export const SHOWCASE_MAX_SPAN_DAYS = 92;
export const SHOWCASE_MAX_NOTE = 300;
export const CHOOSE_FROM_LIST = 'Выберите вариант из списка подсказок.';

export interface DirectionFormValues {
  countryId: string | null;
  departureCityId: string | null;
  resortId: string | null;
  departureFrom: string;
  departureTo: string;
  validUntil: string | null;
  note: string;
  enabled: boolean;
  countryText: string;
  cityText: string;
  resortText: string;
  editing: boolean;
}

export type DirectionFormErrors = Partial<
  Record<'countryId' | 'departureCityId' | 'resortId' | 'departureFrom' | 'departureTo' | 'validUntil' | 'note', string>
>;

export interface LogSnapshot {
  countryId?: string;
  departureCityId?: string;
  resortId?: string | null;
  departureFrom?: string;
  departureTo?: string;
  enabled?: boolean;
  validUntil?: string | null;
  note?: string | null;
}

export interface ParsedLogDetails {
  suggestionId?: string | null;
  before?: LogSnapshot | string | string[] | null;
  after?: LogSnapshot | string | string[] | null;
}

export function defaultDepartureRange(today = moscowToday()): { from: string; to: string } {
  return { from: today, to: addCalendarDays(today, SHOWCASE_DEFAULT_SPAN_DAYS) };
}

function dayNumber(iso: string): number | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  if (!match) return null;
  return Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])) / 86_400_000;
}

export function validateDirectionForm(values: DirectionFormValues): DirectionFormErrors {
  const errors: DirectionFormErrors = {};
  if (!values.editing) {
    if (!values.countryId) errors.countryId = CHOOSE_FROM_LIST;
    if (!values.departureCityId) errors.departureCityId = CHOOSE_FROM_LIST;
  }
  if (values.resortText.trim() && !values.resortId) errors.resortId = CHOOSE_FROM_LIST;

  const fromDay = dayNumber(values.departureFrom);
  const toDay = dayNumber(values.departureTo);
  if (fromDay == null) errors.departureFrom = 'Выберите дату начала вылета.';
  if (toDay == null) errors.departureTo = 'Выберите дату окончания вылета.';
  if (fromDay != null && toDay != null) {
    if (toDay < fromDay) errors.departureTo = 'Дата окончания вылета не может быть раньше даты начала.';
    else if (toDay - fromDay > SHOWCASE_MAX_SPAN_DAYS) {
      errors.departureTo = 'Диапазон дат вылета не может превышать 92 дня.';
    }
  }
  if (values.note.length > SHOWCASE_MAX_NOTE) errors.note = 'Заметка не длиннее 300 знаков.';
  return errors;
}

function asRecord(value: unknown): Record<string, unknown> | null {
  return value && typeof value === 'object' && !Array.isArray(value) ? (value as Record<string, unknown>) : null;
}

function pick(record: Record<string, unknown>, camel: string, pascal: string): unknown {
  return camel in record ? record[camel] : record[pascal];
}

function readSnapshot(value: unknown): LogSnapshot | null {
  const record = asRecord(value);
  if (!record) return null;
  const countryId = pick(record, 'countryId', 'CountryId');
  const departureCityId = pick(record, 'departureCityId', 'DepartureCityId');
  const resortId = pick(record, 'resortId', 'ResortId');
  const departureFrom = pick(record, 'departureFrom', 'DepartureFrom');
  const departureTo = pick(record, 'departureTo', 'DepartureTo');
  const enabled = pick(record, 'enabled', 'Enabled');
  const validUntil = pick(record, 'validUntil', 'ValidUntil');
  const note = pick(record, 'note', 'Note');
  return {
    countryId: typeof countryId === 'string' ? countryId : undefined,
    departureCityId: typeof departureCityId === 'string' ? departureCityId : undefined,
    resortId: typeof resortId === 'string' ? resortId : resortId === null ? null : undefined,
    departureFrom: typeof departureFrom === 'string' ? departureFrom.slice(0, 10) : undefined,
    departureTo: typeof departureTo === 'string' ? departureTo.slice(0, 10) : undefined,
    enabled: typeof enabled === 'boolean' ? enabled : undefined,
    validUntil: typeof validUntil === 'string' ? validUntil.slice(0, 10) : validUntil === null ? null : undefined,
    note: typeof note === 'string' ? note : note === null ? null : undefined,
  };
}

export function parseLogDetails(raw: string): ParsedLogDetails | null {
  try {
    const parsed: unknown = JSON.parse(raw);
    const record = asRecord(parsed);
    if (!record) return null;
    const beforeRaw = pick(record, 'before', 'Before');
    const afterRaw = pick(record, 'after', 'After');
    const suggestionId = pick(record, 'suggestionId', 'SuggestionId');
    const readSide = (value: unknown): ParsedLogDetails['before'] => {
      if (value == null) return null;
      if (typeof value === 'string') return value;
      if (Array.isArray(value)) return value.filter((item): item is string => typeof item === 'string');
      return readSnapshot(value);
    };
    return {
      suggestionId: typeof suggestionId === 'string' ? suggestionId : null,
      before: readSide(beforeRaw),
      after: readSide(afterRaw),
    };
  } catch {
    return null;
  }
}

export function dictionaryName(
  items: readonly SupplyDictionaryItem[],
  id: string | null | undefined,
  fallback = 'направление',
): string {
  if (!id) return fallback;
  return items.find((item) => item.id === id)?.name ?? fallback;
}

export function directionTitle(
  countryId: string,
  cityId: string,
  countries: readonly SupplyDictionaryItem[],
  cities: readonly SupplyDictionaryItem[],
): string {
  return `${dictionaryName(countries, countryId, 'Страна')}, вылет из ${dictionaryName(cities, cityId, 'города')}`;
}

function snapshotTitle(
  snapshot: LogSnapshot | null | undefined,
  countries: readonly SupplyDictionaryItem[],
  cities: readonly SupplyDictionaryItem[],
): string {
  if (!snapshot?.countryId || !snapshot.departureCityId) return 'направление';
  return directionTitle(snapshot.countryId, snapshot.departureCityId, countries, cities);
}

export function formatLogActor(
  entry: { actorId: string | null; actorRole: string },
  currentUserId: string | undefined,
): string {
  if (!entry.actorId || entry.actorRole === 'system') return 'Система';
  if (currentUserId && entry.actorId.toLowerCase() === currentUserId.toLowerCase()) return 'Вы';
  const role = entry.actorRole.toLowerCase();
  if (role === 'admin') return 'Администратор';
  if (role === 'manager') return 'Менеджер';
  return 'Сотрудник';
}

export function formatLogAction(
  action: string,
  details: string,
  names: {
    countries?: readonly SupplyDictionaryItem[];
    cities?: readonly SupplyDictionaryItem[];
  },
): string {
  const parsed = parseLogDetails(details);
  if (!parsed) return action;
  const countries = names.countries ?? [];
  const cities = names.cities ?? [];
  const afterSnap = parsed.after && typeof parsed.after === 'object' && !Array.isArray(parsed.after) ? parsed.after : null;
  const beforeSnap =
    parsed.before && typeof parsed.before === 'object' && !Array.isArray(parsed.before) ? parsed.before : null;
  const title = snapshotTitle(afterSnap ?? beforeSnap, countries, cities);

  switch (action) {
    case 'created':
      return `Добавлено направление «${title}»`;
    case 'updated':
      return `Изменено направление «${title}»`;
    case 'enabled':
      return `Включено направление «${title}»`;
    case 'disabled':
      return `Выключено направление «${title}»`;
    case 'expired':
      return `Направление «${title}» отключено: истёк срок «актуально до»${
        beforeSnap?.validUntil ? ` ${formatDate(beforeSnap.validUntil, 'dd.MM.yyyy')}` : ''
      }`;
    case 'reordered':
      return 'Изменён порядок направлений';
    case 'suggestion_accepted':
      return `Принято предложение: «${title}»`;
    case 'suggestion_rejected':
      return 'Отклонено предложение';
    default:
      return action;
  }
}

export function formatDay(iso: string | null | undefined, empty = 'без срока'): string {
  if (!iso) return empty;
  return formatDate(iso, 'dd.MM.yyyy');
}

export function formatSharePercent(share: number): string {
  return `${Math.round(share * 100)}%`;
}

export function moveId(ids: string[], from: number, to: number): string[] {
  if (from === to || from < 0 || to < 0 || from >= ids.length || to >= ids.length) return ids;
  const next = [...ids];
  const [item] = next.splice(from, 1);
  next.splice(to, 0, item);
  return next;
}
