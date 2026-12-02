import { Briefcase, Heart, LayoutDashboard, Map, Settings, User, Users } from 'lucide-react';
import { hasAtLeastRole } from '@/domain/roles';
import type { SidebarItem } from './Sidebar';

/** Пункты личного кабинета. Сайдбар — источник названий и переходов. */
export const CLIENT_CABINET_NAV: SidebarItem[] = [
  { icon: LayoutDashboard, label: 'Главная', path: '/dashboard' },
  { icon: Briefcase, label: 'Мои бронирования', path: '/dashboard/bookings' },
  { icon: Heart, label: 'Избранное', path: '/dashboard/favorites' },
  { icon: User, label: 'Профиль', path: '/dashboard/profile' },
];

/** Пункты панели менеджера. */
export const MANAGER_CABINET_NAV: SidebarItem[] = [
  { icon: LayoutDashboard, label: 'Дашборд', path: '/manager' },
  { icon: Briefcase, label: 'Бронирования', path: '/manager/bookings' },
  { icon: Map, label: 'Туры', path: '/manager/tours' },
  { icon: Users, label: 'Клиенты', path: '/manager/clients' },
];

/** Дополнительный пункт сайдбара менеджера для администратора. */
export const ADMIN_SECTION_NAV: SidebarItem = {
  icon: Settings,
  label: 'Администрирование',
  path: '/admin',
};

/** Пункты кабинета администратора. */
export const ADMIN_CABINET_NAV: SidebarItem[] = [
  { icon: LayoutDashboard, label: 'Панель менеджера', path: '/manager' },
  { icon: Users, label: 'Пользователи', path: '/admin/users' },
  { icon: Settings, label: 'Настройки сайта', path: '/admin/settings' },
];

/** Переход в личный кабинет. В меню шапки чужого кабинета, не в его сайдбаре. */
export const CLIENT_CABINET_LINK: SidebarItem = {
  icon: LayoutDashboard,
  label: 'Личный кабинет',
  path: '/dashboard',
};

const MANAGER_PANEL_LINK: SidebarItem = {
  icon: LayoutDashboard,
  label: 'Панель менеджера',
  path: '/manager',
};

export type CabinetKind = 'client' | 'manager' | 'admin';

/** Кабинет текущего экрана. Остальной сайт использует меню личного кабинета. */
export function cabinetKind(pathname: string): CabinetKind {
  if (pathname === '/admin' || pathname.startsWith('/admin/')) return 'admin';
  if (pathname === '/manager' || pathname.startsWith('/manager/')) return 'manager';
  return 'client';
}

/** Заголовок левой колонки текущего кабинета. */
export function cabinetTitle(pathname: string): string {
  const kind = cabinetKind(pathname);
  if (kind === 'admin') return 'Администрирование';
  if (kind === 'manager') return 'Панель менеджера';
  return 'Личный кабинет';
}

/** Пункты текущего кабинета: те же названия и адреса, что в левой колонке. */
export function headerCabinetItems(pathname: string, role: string | null | undefined): SidebarItem[] {
  const kind = cabinetKind(pathname);
  if (kind === 'admin') return ADMIN_CABINET_NAV;
  if (kind === 'manager') {
    return hasAtLeastRole(role, 'admin')
      ? [...MANAGER_CABINET_NAV, ADMIN_SECTION_NAV]
      : MANAGER_CABINET_NAV;
  }
  return CLIENT_CABINET_NAV;
}

/**
 * То, что уже было только в меню шапки: «Выход» рисует шапка сама.
 * На чужом кабинете остаётся переход в другой кабинет, не его пункты.
 */
export function headerExtraItems(pathname: string, role: string | null | undefined): SidebarItem[] {
  if (cabinetKind(pathname) !== 'client') return [CLIENT_CABINET_LINK];
  const extras: SidebarItem[] = [];
  if (hasAtLeastRole(role, 'manager')) extras.push(MANAGER_PANEL_LINK);
  if (hasAtLeastRole(role, 'admin')) extras.push(ADMIN_SECTION_NAV);
  return extras;
}
