import { describe, expect, it } from 'vitest';
import { nearestCatalogWeek, weekRangeFromDate } from './hotelSearchQuery';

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
