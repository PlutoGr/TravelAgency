import {
  Briefcase,
  CalendarCheck,
  ClipboardList,
  Contact,
  Heart,
  LayoutDashboard,
  LineChart,
  Map,
  MessageCircle,
  Settings,
  Shield,
  User,
  UserCog,
  Users,
  type LucideIcon,
} from 'lucide-react';
import { hasAtLeastRole, type AppRole } from '@/domain/roles';
import {
  canOpenAdminCabinet,
  canOpenAdminMessages,
  canOpenManagers,
  canOpenShowcase,
  canOpenSiteSettings,
  canOpenUsers,
} from '@/domain/rights';
import type { SidebarItem } from './Sidebar';

/** Значок `/dashboard`: «Главная» и «Личный кабинет». */
const DASHBOARD_ICON: LucideIcon = LayoutDashboard;

/** Значок `/manager`: «Дашборд» и «Панель менеджера». Не совпадает со значком `/dashboard`. */
const MANAGER_ICON: LucideIcon = ClipboardList;

const CLIENT_ITEMS: SidebarItem[] = [
  { icon: DASHBOARD_ICON, label: 'Главная', path: '/dashboard' },
  { icon: Briefcase, label: 'Мои бронирования', path: '/dashboard/bookings' },
  { icon: MessageCircle, label: 'Сообщения', path: '/dashboard/messages' },
  { icon: Heart, label: 'Избранное', path: '/dashboard/favorites' },
  { icon: User, label: 'Профиль', path: '/dashboard/profile' },
];

/** У сотрудника в личном кабинете нет пункта, который только уводит в его «Сообщения». */
function personalCabinetItems(role: string | null | undefined): SidebarItem[] {
  if (role === 'manager' || role === 'admin') {
    return CLIENT_ITEMS.filter((item) => item.path !== '/dashboard/messages');
  }
  return CLIENT_ITEMS;
}

const MANAGER_ITEMS: SidebarItem[] = [
  { icon: MANAGER_ICON, label: 'Дашборд', path: '/manager' },
  { icon: CalendarCheck, label: 'Бронирования', path: '/manager/bookings' },
  { icon: MessageCircle, label: 'Сообщения', path: '/manager/messages' },
  { icon: Map, label: 'Туры', path: '/manager/tours' },
  { icon: Contact, label: 'Клиенты', path: '/manager/clients' },
];

const MANAGERS_ITEM: SidebarItem = {
  icon: UserCog,
  label: 'Менеджеры',
  path: '/manager/managers',
};

const SHOWCASE_ITEM: SidebarItem = {
  icon: LineChart,
  label: 'Витрина',
  path: '/manager/showcase',
};

const ADMIN_ITEMS: SidebarItem[] = [
  { icon: Users, label: 'Пользователи', path: '/admin/users' },
  { icon: MessageCircle, label: 'Сообщения', path: '/admin/messages' },
  { icon: Settings, label: 'Настройки сайта', path: '/admin/settings' },
];

/** Другие кабинеты. Порядок фиксирован, значок тот же, что у этого адреса. */
const OTHER_CABINETS: { item: SidebarItem; minimum: AppRole }[] = [
  {
    minimum: 'client',
    item: { icon: DASHBOARD_ICON, label: 'Личный кабинет', path: '/dashboard' },
  },
  {
    minimum: 'manager',
    item: { icon: MANAGER_ICON, label: 'Панель менеджера', path: '/manager' },
  },
  {
    minimum: 'admin',
    item: { icon: Shield, label: 'Администрирование', path: '/admin' },
  },
];

type CabinetKind = 'client' | 'manager' | 'admin';

function cabinetKind(pathname: string): CabinetKind {
  if (pathname === '/admin' || pathname.startsWith('/admin/')) return 'admin';
  if (pathname === '/manager' || pathname.startsWith('/manager/')) return 'manager';
  return 'client';
}

export interface CabinetChrome {
  title: string;
  items: SidebarItem[];
  otherSections: SidebarItem[];
}

/**
 * Хром кабинета по адресу, роли и снимку прав: заголовок колонки, пункты текущего кабинета
 * и блок «Другие разделы». Шапка своего списка не держит. «Выход» сюда не входит.
 */
function managerItems(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): SidebarItem[] {
  const items = [...MANAGER_ITEMS];
  if (canOpenShowcase(role, rights)) items.push(SHOWCASE_ITEM);
  if (canOpenManagers(role, rights)) items.push(MANAGERS_ITEM);
  return items;
}

function adminItems(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): SidebarItem[] {
  return ADMIN_ITEMS.filter((item) => {
    if (item.path === '/admin/users') return canOpenUsers(role, rights);
    if (item.path === '/admin/settings') return canOpenSiteSettings(role, rights);
    if (item.path === '/admin/messages') return canOpenAdminMessages(role);
    return true;
  });
}

function canOpenOtherCabinet(
  path: string,
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
  minimum: AppRole,
): boolean {
  if (path === '/admin') return canOpenAdminCabinet(role, rights);
  return hasAtLeastRole(role, minimum);
}

export function cabinetChrome(
  pathname: string,
  role: string | null | undefined,
  rights?: readonly string[] | null,
): CabinetChrome {
  const kind = cabinetKind(pathname);
  const title =
    kind === 'admin'
      ? 'Администрирование'
      : kind === 'manager'
        ? 'Панель менеджера'
        : 'Личный кабинет';
  const items =
    kind === 'admin'
      ? adminItems(role, rights)
      : kind === 'manager'
        ? managerItems(role, rights)
        : personalCabinetItems(role);
  const otherSections = OTHER_CABINETS.filter(
    (entry) =>
      cabinetKind(entry.item.path) !== kind &&
      canOpenOtherCabinet(entry.item.path, role, rights, entry.minimum),
  ).map((entry) => entry.item);

  return { title, items, otherSections };
}

const MESSAGE_PATHS = new Set(['/dashboard/messages', '/manager/messages', '/admin/messages']);

/** Общий значок непрочитанного на пункте «Сообщения» текущего кабинета. */
export function messageNavBadge(
  path: string,
  role: string | null | undefined,
  unread: { clientCount: number; total: number },
): number {
  if (!MESSAGE_PATHS.has(path)) return 0;
  if (path === '/dashboard/messages') return role === 'client' ? unread.clientCount : 0;
  return role === 'manager' || role === 'admin' ? unread.total : 0;
}

export function withMessageBadges(
  items: SidebarItem[],
  role: string | null | undefined,
  unread: { clientCount: number; total: number },
): SidebarItem[] {
  return items.map((item) => {
    const badge = messageNavBadge(item.path, role, unread);
    return badge > 0 ? { ...item, badge } : item;
  });
}

export function withShowcaseBadge(items: SidebarItem[], count: number): SidebarItem[] {
  if (count <= 0) return items;
  return items.map((item) => (item.path === '/manager/showcase' ? { ...item, badge: count } : item));
}
