import { describe, expect, it, vi } from 'vitest';
import { addCalendarDays } from '@/utils/homeCalendar';
import {
  defaultDepartureRange,
  formatLogAction,
  formatLogActor,
  parseLogDetails,
  validateDirectionForm,
} from './showcase';

vi.mock('@/utils/homeCalendar', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/utils/homeCalendar')>();
  return { ...actual, moscowToday: () => '2026-06-15' };
});

describe('правила формы направления витрины', () => {
  it('по умолчанию даты с сегодня по сегодня плюс 14 дней', () => {
    expect(defaultDepartureRange()).toEqual({ from: '2026-06-15', to: '2026-06-29' });
  });

  it('отклоняет окончание раньше начала, диапазон больше 92 дней и длинную заметку', () => {
    const today = '2026-06-15';
    expect(
      validateDirectionForm({
        countryId: 'c1',
        departureCityId: 'd1',
        resortId: null,
        departureFrom: today,
        departureTo: addCalendarDays(today, -1),
        validUntil: null,
        note: '',
        enabled: true,
        countryText: 'Турция',
        cityText: 'Москва',
        resortText: '',
        editing: false,
      }).departureTo,
    ).toMatch(/раньше/);

    expect(
      validateDirectionForm({
        countryId: 'c1',
        departureCityId: 'd1',
        resortId: null,
        departureFrom: today,
        departureTo: addCalendarDays(today, 93),
        validUntil: null,
        note: '',
        enabled: true,
        countryText: 'Турция',
        cityText: 'Москва',
        resortText: '',
        editing: false,
      }).departureTo,
    ).toMatch(/92/);

    expect(
      validateDirectionForm({
        countryId: 'c1',
        departureCityId: 'd1',
        resortId: null,
        departureFrom: today,
        departureTo: addCalendarDays(today, 14),
        validUntil: null,
        note: 'я'.repeat(301),
        enabled: true,
        countryText: 'Турция',
        cityText: 'Москва',
        resortText: '',
        editing: false,
      }).note,
    ).toMatch(/300/);
  });

  it('свободный текст без выбора из справочника не проходит проверку', () => {
    const errors = validateDirectionForm({
      countryId: null,
      departureCityId: null,
      resortId: null,
      departureFrom: '2026-06-15',
      departureTo: '2026-06-29',
      validUntil: null,
      note: '',
      enabled: true,
      countryText: 'Тур',
      cityText: 'Мос',
      resortText: '',
      editing: false,
    });
    expect(errors.countryId).toMatch(/списка/);
    expect(errors.departureCityId).toMatch(/списка/);
  });
});

describe('журнал витрины', () => {
  it('читает camelCase и PascalCase и не показывает сырой JSON', () => {
    const camel = parseLogDetails(
      JSON.stringify({
        suggestionId: null,
        before: { countryId: 'c1', departureCityId: 'd1', enabled: true },
        after: { countryId: 'c1', departureCityId: 'd1', enabled: false },
      }),
    );
    expect(camel?.after && typeof camel.after === 'object' && !Array.isArray(camel.after) ? camel.after.enabled : undefined).toBe(false);

    const pascal = parseLogDetails(
      JSON.stringify({
        before: { CountryId: 'c1', DepartureCityId: 'd1', Enabled: true },
        after: { CountryId: 'c1', DepartureCityId: 'd1', Enabled: false },
      }),
    );
    expect(pascal?.after && typeof pascal.after === 'object' && !Array.isArray(pascal.after) ? pascal.after.enabled : undefined).toBe(false);

    expect(parseLogDetails('{broken')).toBeNull();
    expect(formatLogAction('expired', '{broken', {})).toBe('expired');
    expect(formatLogAction('expired', '{broken', {})).not.toContain('{');
  });

  it('подписывает систему, роль и текущего пользователя', () => {
    expect(formatLogActor({ actorId: null, actorRole: 'system' }, 'me')).toBe('Система');
    expect(formatLogActor({ actorId: 'other', actorRole: 'Admin' }, 'me')).toBe('Администратор');
    expect(formatLogActor({ actorId: 'other', actorRole: 'Manager' }, 'me')).toBe('Менеджер');
    expect(formatLogActor({ actorId: 'me', actorRole: 'Manager' }, 'me')).toBe('Вы');
  });
});
