import { apiClient } from './client';

export interface PriceFromPublic {
  amountRub: number;
  meal: string;
  week: string;
  nightsBucket: number;
  receivedAt: string;
}

export interface HotelListItem {
  hotelId: string;
  name: string;
  resort: string;
  stars: number | null;
  priceFrom: PriceFromPublic | null;
}

export interface HotelListResponse {
  items: HotelListItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface HotelWeekPrice {
  week: string;
  departureCityId: string;
  nightsBucket: number;
  amountRub: number;
  meal: string;
  receivedAt: string;
}

export interface HotelCard {
  hotelId: string;
  name: string;
  country: string;
  resort: string;
  stars: number | null;
  weeks: HotelWeekPrice[];
}

export interface HotelListQuery {
  countryId: string;
  departureCityId: string;
  resortId?: string;
  weekFrom?: string;
  nightsBucket?: number;
  stars?: number;
  page?: number;
  pageSize?: number;
}

function asRecord(value: unknown): Record<string, unknown> | null {
  if (value !== null && typeof value === 'object' && !Array.isArray(value)) {
    return value as Record<string, unknown>;
  }
  return null;
}

function asString(value: unknown): string {
  return typeof value === 'string' ? value : '';
}

function asNumber(value: unknown): number {
  return typeof value === 'number' && Number.isFinite(value) ? value : 0;
}

function asNullableNumber(value: unknown): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

function mapPriceFrom(raw: unknown): PriceFromPublic | null {
  const dto = asRecord(raw);
  if (!dto) return null;
  return {
    amountRub: asNumber(dto.amountRub),
    meal: asString(dto.meal),
    week: asString(dto.week),
    nightsBucket: asNumber(dto.nightsBucket),
    receivedAt: asString(dto.receivedAt),
  };
}

export function mapHotelListItem(raw: unknown): HotelListItem {
  const dto = asRecord(raw) ?? {};
  return {
    hotelId: asString(dto.hotelId),
    name: asString(dto.name),
    resort: asString(dto.resort),
    stars: asNullableNumber(dto.stars),
    priceFrom: dto.priceFrom == null ? null : mapPriceFrom(dto.priceFrom),
  };
}

export function mapHotelCard(raw: unknown): HotelCard {
  const dto = asRecord(raw) ?? {};
  const weeks = Array.isArray(dto.weeks) ? dto.weeks : [];
  return {
    hotelId: asString(dto.hotelId),
    name: asString(dto.name),
    country: asString(dto.country),
    resort: asString(dto.resort),
    stars: asNullableNumber(dto.stars),
    weeks: weeks.map((week) => {
      const row = asRecord(week) ?? {};
      return {
        week: asString(row.week),
        departureCityId: asString(row.departureCityId),
        nightsBucket: asNumber(row.nightsBucket),
        amountRub: asNumber(row.amountRub),
        meal: asString(row.meal),
        receivedAt: asString(row.receivedAt),
      };
    }),
  };
}

export async function listSupplyHotels(query: HotelListQuery): Promise<HotelListResponse> {
  const params = new URLSearchParams();
  params.set('countryId', query.countryId);
  params.set('departureCityId', query.departureCityId);
  if (query.resortId) params.set('resortId', query.resortId);
  if (query.weekFrom) params.set('weekFrom', query.weekFrom);
  if (query.nightsBucket) params.set('nightsBucket', String(query.nightsBucket));
  if (query.stars) params.set('stars', String(query.stars));
  params.set('page', String(query.page ?? 1));
  params.set('pageSize', String(query.pageSize ?? 20));
  const { data } = await apiClient.get<unknown>(`/supply/hotels?${params.toString()}`);
  const dto = asRecord(data) ?? {};
  const items = Array.isArray(dto.items) ? dto.items.map(mapHotelListItem) : [];
  return {
    items,
    total: asNumber(dto.total),
    page: asNumber(dto.page) || 1,
    pageSize: asNumber(dto.pageSize) || 20,
  };
}

export async function getSupplyHotel(hotelId: string, departureCityId?: string): Promise<HotelCard> {
  const suffix = departureCityId ? `?departureCityId=${encodeURIComponent(departureCityId)}` : '';
  const { data } = await apiClient.get<unknown>(`/supply/hotels/${hotelId}${suffix}`);
  return mapHotelCard(data);
}
