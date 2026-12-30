import { createElement, type ReactNode } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { AppRoutes } from '@/App';
import type { User } from '@/types';
import { RIGHT } from '@/domain/rights';
import { useAuthStore } from '@/store/authStore';
import { useFavoritesStore } from '@/store/favoritesStore';
import { useUIStore } from '@/store/uiStore';

vi.mock('framer-motion', async () => {
  const actual = await vi.importActual<typeof import('framer-motion')>('framer-motion');
  return {
    ...actual,
    AnimatePresence: ({ children }: { children?: ReactNode }) => children ?? null,
  };
});

vi.mock('@/pages/HomePage', () => ({
  default: () => createElement('h1', null, 'Главная страница'),
}));

vi.mock('@/pages/ManagerDashboardPage', () => ({
  default: () => createElement('h1', null, 'Дашборд менеджера'),
}));

vi.mock('@/pages/AdminUsersPage', () => ({
  default: () => createElement('h1', null, 'Пользователи'),
}));

vi.mock('@/pages/AdminSiteSettingsPage', () => ({
  default: () => createElement('h1', null, 'Настройки сайта'),
}));

vi.mock('@/pages/MessagesPage', () => ({
  default: () => createElement('h1', null, 'Сообщения'),
}));

vi.mock('@/api/showcase', () => ({
  listShowcaseSuggestions: vi.fn().mockResolvedValue([]),
  listShowcaseDirections: vi.fn().mockResolvedValue({ items: [], budgets: [] }),
}));

vi.mock('@/api/adminUsers', () => ({
  getAdminUsers: vi.fn().mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 }),
  getAdminUser: vi.fn(),
  changeAdminUserRole: vi.fn(),
  changeAdminUserRights: vi.fn(),
  getUnfinishedBookings: vi.fn(),
  blockAdminUser: vi.fn(),
  unblockAdminUser: vi.fn(),
  adminUserErrorMessage: () => 'Не удалось выполнить действие',
}));

vi.mock('@/api/siteSettings', () => ({
  getAdminSiteSettings: vi.fn(),
  getSiteSettingsAudit: vi.fn().mockResolvedValue([]),
  updateSiteSettings: vi.fn(),
  getPublicSiteSettings: vi.fn(),
  siteSettingsFieldErrors: vi.fn().mockReturnValue({}),
}));

function person(role: User['role'], rights: string[] = []): User {
  return {
    id: `${role}-1`,
    email: `${role}@test.com`,
    firstName: 'Тест',
    lastName: 'Пользователь',
    phone: '',
    role,
    rights,
    createdAt: '2025-01-01T00:00:00Z',
  };
}

function LocationProbe() {
  const location = useLocation();
  return <div data-testid="location">{`${location.pathname}${location.search}`}</div>;
}

function renderAt(url: string) {
  return render(
    <MemoryRouter initialEntries={[url]}>
      <LocationProbe />
      <AppRoutes />
    </MemoryRouter>,
  );
}

function signIn(user: User | null) {
  useAuthStore.setState({
    user,
    isAuthenticated: user !== null,
    isLoading: false,
    profileUnread: false,
  });
}

describe('доступ по праву', () => {
  beforeEach(() => {
    signIn(null);
    useUIStore.setState({
      isAuthModalOpen: false,
      authModalTab: 'login',
      authIntent: null,
      isMobileMenuOpen: false,
    });
    useFavoritesStore.setState({ count: 0 });
  });

  it('прямой адрес закрытого раздела открывает «Нет доступа» внутри кабинета', async () => {
    signIn(person('manager', []));
    renderAt('/admin/users');

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Нет доступа к этому разделу' })).toBeInTheDocument();
    });
    expect(screen.getByTestId('location')).toHaveTextContent('/admin/users');
    expect(screen.queryByRole('heading', { name: 'Главная страница' })).not.toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Пользователи' })).not.toBeInTheDocument();
    expect(screen.getByText(/Права выдаёт администратор или главный менеджер/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'На дашборд' })).toHaveAttribute('href', '/manager');
    expect(screen.getByText('Панель менеджера')).toBeInTheDocument();
  });

  it('менеджер с правом 8 открывает «Пользователи», без права 9 не открывает настройки', async () => {
    signIn(person('manager', [RIGHT.manageStaff]));
    const usersView = renderAt('/admin/users');

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Пользователи' })).toBeInTheDocument();
    });
    expect(screen.getByText('Администрирование')).toBeInTheDocument();
    usersView.unmount();

    renderAt('/admin/settings');
    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Нет доступа к этому разделу' })).toBeInTheDocument();
    });
    expect(screen.queryByRole('heading', { name: 'Настройки сайта' })).not.toBeInTheDocument();
  });

  it('менеджер без права 7 по прямому адресу «Менеджеры» видит «Нет доступа»', async () => {
    signIn(person('manager', []));
    renderAt('/manager/managers');

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Нет доступа к этому разделу' })).toBeInTheDocument();
    });
    expect(screen.getByText(/Раздел «Менеджеры» вам не включён/)).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Менеджеры' })).not.toBeInTheDocument();
  });

  it('администратор открывает закрытый для менеджера раздел', async () => {
    signIn(person('admin', []));
    renderAt('/admin/settings');

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Настройки сайта' })).toBeInTheDocument();
    });
    expect(screen.queryByRole('heading', { name: 'Нет доступа к этому разделу' })).not.toBeInTheDocument();
  });

  it('клиент по-прежнему не входит в кабинет менеджера', async () => {
    signIn(person('client', []));
    renderAt('/manager');

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Главная страница' })).toBeInTheDocument();
    });
    expect(screen.queryByRole('heading', { name: 'Нет доступа к этому разделу' })).not.toBeInTheDocument();
  });
});
