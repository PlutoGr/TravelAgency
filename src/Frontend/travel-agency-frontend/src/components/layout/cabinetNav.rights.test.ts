import { describe, expect, it } from 'vitest';
import { ALL_RIGHTS, RIGHT, SENIOR_MANAGER_SET } from '@/domain/rights';
import { cabinetChrome } from './cabinetNav';

describe('меню кабинета смотрит снимок прав', () => {
  it('менеджер без прав не видит «Менеджеры» и «Администрирование»', () => {
    const chrome = cabinetChrome('/manager', 'manager', []);
    expect(chrome.items.map((item) => item.label)).toEqual([
      'Дашборд',
      'Бронирования',
      'Сообщения',
      'Туры',
      'Клиенты',
    ]);
    expect(chrome.otherSections.map((item) => item.label)).toEqual(['Личный кабинет']);
  });

  it('право 7 добавляет «Менеджеры» в панель менеджера', () => {
    const chrome = cabinetChrome('/manager', 'manager', SENIOR_MANAGER_SET);
    expect(chrome.items.map((item) => item.label)).toContain('Менеджеры');
    expect(chrome.items.find((item) => item.label === 'Менеджеры')?.path).toBe('/manager/managers');
    expect(chrome.otherSections.map((item) => item.label)).toEqual(['Личный кабинет']);
  });

  it('право 8 открывает «Пользователи» и «Администрирование», без настроек сайта', () => {
    const panel = cabinetChrome('/manager', 'manager', [RIGHT.manageStaff]);
    expect(panel.otherSections.map((item) => item.label)).toEqual([
      'Личный кабинет',
      'Администрирование',
    ]);

    const admin = cabinetChrome('/admin/users', 'manager', [RIGHT.manageStaff]);
    expect(admin.title).toBe('Администрирование');
    expect(admin.items.map((item) => item.label)).toEqual(['Пользователи']);
    expect(admin.otherSections.map((item) => item.path)).toEqual(['/dashboard', '/manager']);
  });

  it('право 9 открывает «Настройки сайта»', () => {
    const admin = cabinetChrome('/admin/settings', 'manager', [RIGHT.siteSettings]);
    expect(admin.items.map((item) => item.label)).toEqual(['Настройки сайта']);
  });

  it('администратор по-прежнему видит все пункты администрирования', () => {
    const admin = cabinetChrome('/admin/users', 'admin', ALL_RIGHTS);
    expect(admin.items.map((item) => item.label)).toEqual([
      'Пользователи',
      'Сообщения',
      'Настройки сайта',
    ]);
    expect(cabinetChrome('/manager', 'admin', ALL_RIGHTS).items.map((item) => item.label)).toContain(
      'Менеджеры',
    );
    expect(cabinetChrome('/manager', 'admin', ALL_RIGHTS).items.map((item) => item.label)).toContain(
      'Витрина',
    );
  });

  it('право 5 добавляет «Витрина» в панель менеджера', () => {
    const chrome = cabinetChrome('/manager', 'manager', [RIGHT.showcase]);
    expect(chrome.items.map((item) => item.label)).toContain('Витрина');
    expect(chrome.items.find((item) => item.label === 'Витрина')?.path).toBe('/manager/showcase');
  });
});
