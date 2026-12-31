export const FIXED_NOW = '2026-06-15T12:00:00.000Z';

export const COUNTRY_TR = '11111111-1111-4111-8111-111111111111';
export const COUNTRY_EG = '22222222-2222-4222-8222-222222222222';
export const CITY_MOW = '33333333-3333-4333-8333-333333333333';
export const CITY_LED = '33333333-3333-4333-8333-333333333334';
export const RESORT_ANTALYA = '44444444-4444-4444-8444-444444444444';
export const RESORT_HURGHADA = '55555555-5555-4555-8555-555555555555';
export const HOTEL_WITH_PRICE = 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa';
export const HOTEL_NO_PRICE = 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb';
export const OFFER_1 = 'cccccccc-cccc-4ccc-8ccc-cccccccccccc';
export const OFFER_2 = 'dddddddd-dddd-4ddd-8ddd-dddddddddddd';
export const MEAL_AI = 'eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee';
export const MEAL_BB = 'eeeeeeee-eeee-4eee-8eee-eeeeeeeeeee2';
export const SEARCH_ID = 'ffffffff-ffff-4fff-8fff-ffffffffffff';
export const BOOKING_OFFER = '12121212-1212-4121-8121-121212121212';
export const BOOKING_REMOVED = '13131313-1313-4131-8131-131313131313';

export const countries = [
  { id: COUNTRY_TR, name: 'Турция', parentId: null },
  { id: COUNTRY_EG, name: 'Египет', parentId: null },
];

export const departureCities = [
  { id: CITY_MOW, name: 'Москва', parentId: null },
  { id: CITY_LED, name: 'Санкт-Петербург', parentId: null },
];

export const resorts = [
  { id: RESORT_ANTALYA, name: 'Анталья', parentId: COUNTRY_TR },
  { id: RESORT_HURGHADA, name: 'Хургада', parentId: COUNTRY_EG },
];

export const meals = [
  { id: MEAL_AI, name: 'Всё включено', parentId: null },
  { id: MEAL_BB, name: 'Завтрак', parentId: null },
];

export function hotelListItem(overrides: Record<string, unknown> = {}) {
  return {
    hotelId: HOTEL_WITH_PRICE,
    name: 'Sunrise Resort',
    resort: 'Анталья',
    stars: 5,
    priceFrom: {
      amountRub: 89000,
      meal: 'AI',
      week: '2026-06-15',
      nightsBucket: 1,
      receivedAt: '2026-06-15T08:00:00Z',
    },
    ...overrides,
  };
}

export function hotelCard(overrides: Record<string, unknown> = {}) {
  return {
    hotelId: HOTEL_WITH_PRICE,
    name: 'Sunrise Resort',
    country: 'Турция',
    resort: 'Анталья',
    stars: 5,
    weeks: [
      {
        week: '2026-06-15',
        departureCityId: CITY_MOW,
        nightsBucket: 1,
        amountRub: 89000,
        meal: 'AI',
        receivedAt: '2026-06-15T08:00:00Z',
      },
    ],
    ...overrides,
  };
}

export function searchOffer(overrides: Record<string, unknown> = {}) {
  return {
    offerId: OFFER_1,
    hotelId: HOTEL_WITH_PRICE,
    hotelName: 'Sunrise Resort',
    departureDate: '2026-06-22',
    nights: 7,
    roomName: 'Standard',
    meal: 'AI',
    flightIncluded: true,
    priceRub: 120000,
    availability: 'available',
    instantConfirm: true,
    ...overrides,
  };
}

export function offerBookingDto(overrides: Record<string, unknown> = {}) {
  return {
    id: BOOKING_OFFER,
    clientId: '11111111-1111-1111-1111-111111111111',
    tourId: null,
    comment: 'Нужен тихий номер',
    status: 0,
    createdAt: '2026-06-15T12:00:00Z',
    updatedAt: null,
    proposals: [],
    clientName: null,
    clientEmail: null,
    clientPhone: null,
    subject: {
      kind: 'offer',
      title: 'Sunrise Resort',
      startDate: '2026-06-22',
      endDate: '2026-06-29',
      nights: 7,
      removed: false,
    },
    offer: {
      schemaVersion: 1,
      offerId: OFFER_1,
      hotel: {
        hotelId: HOTEL_WITH_PRICE,
        name: 'Sunrise Resort',
        country: 'Турция',
        resort: 'Анталья',
        stars: 5,
      },
      departureCity: 'Москва',
      departureDate: '2026-06-22',
      returnDate: '2026-06-29',
      nights: 7,
      adults: 2,
      childAges: [],
      roomName: 'Standard',
      mealCode: 'AI',
      mealName: 'Всё включено',
      flightIncluded: true,
      flights: [
        {
          direction: 'outbound',
          carrier: 'SU',
          number: 'SU2140',
          fromAirport: 'SVO',
          toAirport: 'AYT',
          departsAtLocal: '2026-06-22T08:00:00',
          arrivesAtLocal: '2026-06-22T12:00:00',
        },
      ],
      priceRub: '120000',
      priceOriginal: '120000',
      currencyOriginal: 'RUB',
      surcharges: [],
      hotelAvailability: 'available',
      flightAvailability: 'available',
      instantConfirm: true,
      priceConfirmed: true,
      receivedAt: '2026-06-15T12:00:00Z',
      actualizedAt: '2026-06-15T12:01:00Z',
    },
    ...overrides,
  };
}

export function removedTourBookingDto() {
  return {
    id: BOOKING_REMOVED,
    clientId: '11111111-1111-1111-1111-111111111111',
    tourId: '99999999-9999-9999-9999-999999999999',
    comment: null,
    status: 0,
    createdAt: '2026-05-01T00:00:00Z',
    updatedAt: null,
    proposals: [],
    clientName: 'Анна Смирнова',
    clientEmail: 'anna@example.com',
    clientPhone: null,
    subject: {
      kind: 'tour',
      title: 'Солнечная Греция — Санторини',
      startDate: '2026-07-01',
      endDate: '2026-07-08',
      nights: 7,
      removed: true,
      removedText: 'тур снят с продажи',
    },
  };
}

export function addDaysIso(base: string, days: number): string {
  const date = new Date(`${base}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}
