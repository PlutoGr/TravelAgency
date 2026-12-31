import type {
  Booking,
  BookingOfferSnapshot,
  BookingProposal,
  BookingStaffInfo,
  BookingStatus,
  BookingSubject,
  BookingTourSnapshot,
} from '@/types';
import { apiClient } from './client';

/** Backend BookingStatus enum: New=0, InProgress=1, ProposalSent=2, Confirmed=3, Closed=4, Cancelled=5 */
type BackendBookingStatus = 0 | 1 | 2 | 3 | 4 | 5;

const BACKEND_TO_FRONTEND_STATUS: Record<BackendBookingStatus, BookingStatus> = {
  0: 'new',
  1: 'in_progress',
  2: 'proposal_sent',
  3: 'confirmed',
  4: 'closed',
  5: 'cancelled',
};

const FRONTEND_TO_BACKEND_STATUS: Record<BookingStatus, BackendBookingStatus> = {
  new: 0,
  in_progress: 1,
  proposal_sent: 2,
  confirmed: 3,
  closed: 4,
  cancelled: 5,
};

function asRecord(value: unknown): Record<string, unknown> | null {
  if (value !== null && typeof value === 'object' && !Array.isArray(value)) {
    return value as Record<string, unknown>;
  }
  return null;
}

function asString(value: unknown): string {
  return typeof value === 'string' ? value : '';
}

function asNullableString(value: unknown): string | null {
  if (value == null) return null;
  return typeof value === 'string' ? value : null;
}

function asNumber(value: unknown): number {
  if (typeof value === 'number' && Number.isFinite(value)) return value;
  if (typeof value === 'string' && value.trim() !== '') {
    const parsed = Number(value);
    if (Number.isFinite(parsed)) return parsed;
  }
  return 0;
}

function asNullableNumber(value: unknown): number | null {
  if (value == null) return null;
  if (typeof value === 'number' && Number.isFinite(value)) return value;
  return null;
}

function mapStatus(value: unknown): BookingStatus {
  if (typeof value !== 'number' || !Number.isInteger(value)) return 'new';
  return BACKEND_TO_FRONTEND_STATUS[value as BackendBookingStatus] ?? 'new';
}

function mapSnapshot(raw: unknown): BookingTourSnapshot {
  const dto = asRecord(raw) ?? {};
  return {
    tourId: asString(dto.tourId),
    title: asString(dto.title),
    description: asString(dto.description),
    price: asNumber(dto.price),
    currency: asString(dto.currency),
    durationDays: asNumber(dto.durationDays),
    snapshotTakenAt: asString(dto.snapshotTakenAt),
  };
}

function mapProposal(raw: unknown): BookingProposal {
  const dto = asRecord(raw) ?? {};
  return {
    id: asString(dto.id),
    bookingId: asString(dto.bookingId),
    managerId: asString(dto.managerId),
    tourSnapshot: mapSnapshot(dto.tourSnapshot),
    notes: asNullableString(dto.notes),
    isConfirmed: dto.isConfirmed === true,
    createdAt: asString(dto.createdAt),
  };
}

export function mapBookingSubject(raw: unknown): BookingSubject | null {
  const dto = asRecord(raw);
  if (!dto) return null;
  const removedText = asNullableString(dto.removedText);
  return {
    kind: asString(dto.kind) || 'tour',
    title: asString(dto.title),
    startDate: asNullableString(dto.startDate),
    endDate: asNullableString(dto.endDate),
    nights: asNullableNumber(dto.nights),
    removed: dto.removed === true,
    ...(removedText ? { removedText } : {}),
  };
}

function mapOffer(raw: unknown): BookingOfferSnapshot | null {
  const dto = asRecord(raw);
  if (!dto) return null;
  const hotel = asRecord(dto.hotel) ?? {};
  const flights = Array.isArray(dto.flights) ? dto.flights : [];
  const surcharges = Array.isArray(dto.surcharges) ? dto.surcharges : [];
  const childAges = Array.isArray(dto.childAges)
    ? dto.childAges.filter((age): age is number => typeof age === 'number')
    : [];
  return {
    schemaVersion: asNumber(dto.schemaVersion),
    offerId: asString(dto.offerId),
    hotel: {
      hotelId: asString(hotel.hotelId),
      name: asString(hotel.name),
      country: asString(hotel.country),
      resort: asString(hotel.resort),
      stars: asNullableNumber(hotel.stars),
    },
    departureCity: asString(dto.departureCity),
    departureDate: asString(dto.departureDate),
    returnDate: asString(dto.returnDate),
    nights: asNumber(dto.nights),
    adults: asNumber(dto.adults),
    childAges,
    roomName: asString(dto.roomName),
    mealCode: asString(dto.mealCode),
    mealName: asString(dto.mealName),
    flightIncluded: dto.flightIncluded === true,
    flights: flights.map((flight) => {
      const row = asRecord(flight) ?? {};
      return {
        direction: asString(row.direction),
        carrier: asString(row.carrier),
        number: asString(row.number),
        fromAirport: asString(row.fromAirport),
        toAirport: asString(row.toAirport),
        departsAtLocal: asString(row.departsAtLocal),
        arrivesAtLocal: asString(row.arrivesAtLocal),
      };
    }),
    priceRub: typeof dto.priceRub === 'string' ? dto.priceRub : String(dto.priceRub ?? ''),
    priceOriginal: asNullableString(dto.priceOriginal),
    currencyOriginal: asNullableString(dto.currencyOriginal),
    surcharges: surcharges.map((item) => {
      const row = asRecord(item) ?? {};
      return { name: asString(row.name), amountRub: asString(row.amountRub) };
    }),
    hotelAvailability: asString(dto.hotelAvailability),
    flightAvailability: asString(dto.flightAvailability),
    instantConfirm: dto.instantConfirm === true,
    priceConfirmed: dto.priceConfirmed === true,
    receivedAt: asString(dto.receivedAt),
    actualizedAt: asNullableString(dto.actualizedAt),
  };
}

function mapStaff(raw: unknown): BookingStaffInfo | null {
  const dto = asRecord(raw);
  if (!dto) return null;
  return {
    sourceCode: asString(dto.sourceCode),
    sourceName: asString(dto.sourceName),
    operatorCode: asString(dto.operatorCode),
    operatorName: asString(dto.operatorName),
    sourceOfferRef: asString(dto.sourceOfferRef),
    sourceTourUrl: asNullableString(dto.sourceTourUrl),
  };
}

/**
 * Единственная точка, где сырой JSON брони становится моделью экрана.
 * Ожидается camelCase-тело BookingDto (System.Text.Json в ASP.NET Core).
 */
export function mapBookingDto(raw: unknown): Booking {
  const dto = asRecord(raw);
  if (!dto) {
    throw new Error('BookingDto: ожидался объект');
  }

  const proposals = Array.isArray(dto.proposals) ? dto.proposals.map(mapProposal) : [];
  const tourId = asNullableString(dto.tourId);

  return {
    id: asString(dto.id),
    clientId: asString(dto.clientId),
    tourId: tourId && tourId.length > 0 ? tourId : null,
    comment: asNullableString(dto.comment),
    status: mapStatus(dto.status),
    createdAt: asString(dto.createdAt),
    updatedAt: asNullableString(dto.updatedAt),
    proposals,
    clientName: asNullableString(dto.clientName),
    clientEmail: asNullableString(dto.clientEmail),
    clientPhone: asNullableString(dto.clientPhone),
    assignedManagerId: blankToNull(dto.assignedManagerId),
    assignedManagerName: asNullableString(dto.assignedManagerName),
    subject: mapBookingSubject(dto.subject),
    offer: mapOffer(dto.offer),
    staff: mapStaff(dto.staff),
  };
}

function blankToNull(value: unknown): string | null {
  if (typeof value !== 'string') return null;
  const trimmed = value.trim();
  return trimmed === '' ? null : trimmed;
}

/** Название предмета заявки: сохранённый subject, без Catalog. */
export function bookingTourTitle(booking: Pick<Booking, 'subject'>): string {
  const title = booking.subject?.title?.trim();
  return title || 'Заявка';
}

export function bookingRemovedText(booking: Pick<Booking, 'subject'>): string | null {
  if (!booking.subject?.removed) return null;
  return booking.subject.removedText?.trim() || 'тур снят с продажи';
}

function mapList(data: unknown): Booking[] {
  const items = Array.isArray(data) ? data : [];
  return items.map(mapBookingDto);
}

export interface CreateBookingParams {
  offerId: string;
  party?: { adults: number; childAges: number[] };
  comment?: string;
}

export async function createBooking(params: CreateBookingParams): Promise<Booking> {
  const body: Record<string, unknown> = { offerId: params.offerId };
  if (params.party) body.party = params.party;
  if (params.comment) body.comment = params.comment;
  const { data } = await apiClient.post<unknown>('/bookings', body);
  return mapBookingDto(data);
}

export async function getMyBookings(status?: BookingStatus): Promise<Booking[]> {
  const { data } = await apiClient.get<unknown>('/bookings/my');
  let bookings = mapList(data);
  if (status) {
    bookings = bookings.filter((booking) => booking.status === status);
  }
  return bookings;
}

export async function getBookingById(id: string): Promise<Booking> {
  const { data } = await apiClient.get<unknown>(`/bookings/${id}`);
  return mapBookingDto(data);
}

export async function updateBookingStatus(
  id: string,
  status: BookingStatus,
): Promise<Booking> {
  const backendStatus = FRONTEND_TO_BACKEND_STATUS[status] ?? 0;
  const { data } = await apiClient.patch<unknown>(`/bookings/${id}/status`, {
    newStatus: backendStatus,
  });
  return mapBookingDto(data);
}

export async function confirmProposal(
  bookingId: string,
  proposalId: string,
): Promise<Booking> {
  const { data } = await apiClient.post<unknown>(`/bookings/${bookingId}/confirm`, {
    proposalId,
  });
  return mapBookingDto(data);
}

export interface CreateProposalParams {
  notes?: string;
}

export async function createProposal(
  bookingId: string,
  params: CreateProposalParams = {},
): Promise<BookingProposal> {
  const { data } = await apiClient.post<unknown>(`/bookings/${bookingId}/proposal`, {
    notes: params.notes,
  });
  return mapProposal(data);
}

/** Предложение, которое клиент ещё может подтвердить. */
export function pendingProposal(booking: Booking): BookingProposal | undefined {
  return booking.proposals.find((proposal) => !proposal.isConfirmed);
}

/** Manager-only: returns all bookings. Requires manager role. */
export async function getAllBookings(filters?: {
  status?: BookingStatus;
  search?: string;
}): Promise<Booking[]> {
  const { data } = await apiClient.get<unknown>('/bookings');
  let bookings = mapList(data);
  if (filters?.status) {
    bookings = bookings.filter((booking) => booking.status === filters.status);
  }
  return bookings;
}
