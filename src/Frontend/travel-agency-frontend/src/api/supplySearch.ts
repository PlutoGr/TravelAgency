import { apiClient } from './client';

export interface SearchQuery {
  departureCityId: string;
  countryId: string;
  resortIds: string[];
  hotelIds: string[];
  dateFrom: string;
  dateTo: string;
  nightsFrom: number;
  nightsTo: number;
  adults: number;
  childAges: number[];
  meals: string[];
  starsFrom?: number;
}

export interface SearchOffer {
  offerId: string;
  hotelId: string;
  hotelName: string;
  departureDate: string;
  nights: number;
  roomName: string;
  meal: string;
  flightIncluded: boolean;
  priceRub: number;
  availability: string;
  instantConfirm: boolean;
}

export interface SearchPage {
  progress: number;
  completed: boolean;
  offers: SearchOffer[];
  cursor: string;
}

export interface ActualizeFlight {
  direction: string;
  carrier: string;
  flightNumber: string;
  fromAirport: string;
  toAirport: string;
  departsAtLocal: string;
  arrivesAtLocal: string;
}

export interface ActualizeSurcharge {
  amount: number;
  currency: string;
  name: string;
}

export interface ActualizeResult {
  status: string;
  priceRub: number | null;
  flights: ActualizeFlight[];
  surcharges: ActualizeSurcharge[];
  availability: string;
  flightAvailability: string | null;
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

function mapOffer(raw: unknown): SearchOffer {
  const dto = asRecord(raw) ?? {};
  return {
    offerId: asString(dto.offerId),
    hotelId: asString(dto.hotelId),
    hotelName: asString(dto.hotelName),
    departureDate: asString(dto.departureDate),
    nights: asNumber(dto.nights),
    roomName: asString(dto.roomName),
    meal: asString(dto.meal),
    flightIncluded: dto.flightIncluded === true,
    priceRub: asNumber(dto.priceRub),
    availability: asString(dto.availability),
    instantConfirm: dto.instantConfirm === true,
  };
}

export async function startSupplySearch(query: SearchQuery): Promise<{ searchId: string; status: number }> {
  const response = await apiClient.post<unknown>('/supply/searches', query);
  const dto = asRecord(response.data) ?? {};
  return { searchId: asString(dto.searchId), status: response.status };
}

export async function readSupplySearch(searchId: string, after?: string): Promise<SearchPage> {
  const suffix = after ? `?after=${encodeURIComponent(after)}` : '';
  const { data } = await apiClient.get<unknown>(`/supply/searches/${searchId}${suffix}`);
  const dto = asRecord(data) ?? {};
  return {
    progress: asNumber(dto.progress),
    completed: dto.completed === true,
    offers: Array.isArray(dto.offers) ? dto.offers.map(mapOffer) : [],
    cursor: asString(dto.cursor),
  };
}

export async function actualizeSupplyOffer(offerId: string): Promise<ActualizeResult> {
  const { data } = await apiClient.post<unknown>(`/supply/offers/${offerId}/actualize`);
  const dto = asRecord(data) ?? {};
  const flights = Array.isArray(dto.flights) ? dto.flights : [];
  const surcharges = Array.isArray(dto.surcharges) ? dto.surcharges : [];
  return {
    status: asString(dto.status),
    priceRub: typeof dto.priceRub === 'number' ? dto.priceRub : null,
    flights: flights.map((flight) => {
      const row = asRecord(flight) ?? {};
      return {
        direction: asString(row.direction),
        carrier: asString(row.carrier),
        flightNumber: asString(row.flightNumber),
        fromAirport: asString(row.fromAirport),
        toAirport: asString(row.toAirport),
        departsAtLocal: asString(row.departsAtLocal),
        arrivesAtLocal: asString(row.arrivesAtLocal),
      };
    }),
    surcharges: surcharges.map((item) => {
      const row = asRecord(item) ?? {};
      return {
        amount: asNumber(row.amount),
        currency: asString(row.currency),
        name: asString(row.name),
      };
    }),
    availability: asString(dto.availability),
    flightAvailability: typeof dto.flightAvailability === 'string' ? dto.flightAvailability : null,
  };
}
