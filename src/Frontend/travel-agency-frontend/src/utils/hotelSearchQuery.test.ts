import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  catalogSummary,
  hotelSummary,
  nearestCatalogWeek,
  resolveHotelState,
  weekRangeFromDate,
} from './hotelSearchQuery';
import {
  CITY_MOW,
  COUNTRY_EG,
  COUNTRY_TR,
  countries,
  departureCities,
  meals,
  resorts,
} from '@/test/hotelCatalogFixtures';

describe('ближайшая неделя каталога', () => {
  it('в понедельник берёт текущую неделю', () => {
    expect(nearestCatalogWeek('2026-06-15')).toEqual({
      monday: '2026-06-15',
      sunday: '2026-06-21',
      displayFrom: '2026-06-15',
    });
  });

  it('в среду показывает диапазон от сегодня до воскресенья', () => {
    expect(nearestCatalogWeek('2026-06-17')).toEqual({
      monday: '2026-06-15',
      sunday: '2026-06-21',
      displayFrom: '2026-06-17',
    });
  });

  it('в воскресенье берёт следующую неделю', () => {
    expect(nearestCatalogWeek('2026-06-21')).toEqual({
      monday: '2026-06-22',
      sunday: '2026-06-28',
      displayFrom: '2026-06-22',
    });
  });

  it('дата внутри недели даёт понедельник этой недели', () => {
    expect(weekRangeFromDate('2026-06-24')).toEqual({ monday: '2026-06-22', sunday: '2026-06-28' });
  });
});

describe('подпись карточки «Когда»', () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it('в каталоге дата и длительность стоят на двух строках и помещаются в узкую карточку', () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date('2027-01-01T12:00:00.000Z'));
    expect(catalogSummary('2026-12-28', '')).toBe('1–3 янв\nлюбая длит.');
    expect(catalogSummary('any', '')).toBe('Любые даты\nлюбая длит.');
    expect(catalogSummary('2026-06-15', '1')).toBe('15–21 июн\n6–8 ночей');
  });

  it('на странице отеля дата и ночи стоят на двух строках', () => {
    expect(hotelSummary('2027-01-01', '2027-01-03', 7, 7)).toBe('1–3 янв\n7 ноч.');
    expect(hotelSummary('2026-12-28', '2027-01-03', 7, 14)).toBe('28.12.26–03.01.27\n7–14 ноч.');
  });
});

describe('страна страницы отеля', () => {
  it('без countryId берёт страну отеля, а не Турцию по умолчанию', () => {
    const state = resolveHotelState(
      new URLSearchParams(),
      { countries, cities: departureCities, resorts, meals },
      'Египет',
      '2026-06-15',
    );
    expect(state.countryId).toBe(COUNTRY_EG);
    expect(state.departureCityId).toBe(CITY_MOW);
    expect(COUNTRY_TR).not.toBe(COUNTRY_EG);
  });
});
