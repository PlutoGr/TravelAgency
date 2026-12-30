import { createElement, type ReactNode } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { AppRoutes } from '@/App';
import type { User } from '@/types';
import { RIGHT } from '@/domain/rights';
import { useAuthStore } from '@/store/authStore';
import { useFavoritesStore } from '@/store/favoritesStore';
import { useUIStore } from '@/store/uiStore';
import { listShowcaseDirections, listShowcaseSuggestions } from '@/api/showcase';
import { getSupplyDictionary } from '@/api/supplyDictionaries';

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

vi.mock('@/api/showcase', () => ({
  listShowcaseDirections: vi.fn(),
  listShowcaseSuggestions: vi.fn(),
  createShowcaseDirection: vi.fn(),
  updateShowcaseDirection: vi.fn(),
  reorderShowcaseDirections: vi.fn(),
  enableShowcaseDirection: vi.fn(),
  disableShowcaseDirection: vi.fn(),
  acceptShowcaseSuggestion: vi.fn(),
  rejectShowcaseSuggestion: vi.fn(),
  listShowcaseLog: vi.fn(),
  showcaseErrorMessage: (_error: unknown, fallback: string) => fallback,
  showcaseErrorStatus: () => 0,
}));

vi.mock('@/api/supplyDictionaries', () => ({
  getSupplyDictionary: vi.fn(),
}));

vi.mock('@/api/chat', () => ({
  ensureChatConnected: vi.fn().mockResolvedValue(undefined),
  getConversation: vi.fn(),
  getMyConversation: vi.fn(),
  getUnread: vi.fn().mockResolvedValue({ mine: 0, all: 0, total: 0 }),
  isCanceled: () => false,
  listConversations: vi.fn().mockResolvedValue({ items: [], nextCursor: null }),
  sendConversationMessage: vi.fn(),
  sendMyMessage: vi.fn(),
  subscribeChat: vi.fn().mockReturnValue(() => undefined),
}));

function person(role: User['role'], rights: string[] = []): User {
  return {
    id: `${role}-1`,
    email: `${role}@example.com`,
    firstName: 'Тест',
    lastName: 'Пользователь',
    phone: '',
    role,
    rights,
    createdAt: '2026-01-01T00:00:00Z',
  };
}

function LocationProbe() {
  const location = useLocation();
  return <div data-testid="location">{`${location.pathname}${location.search}`}</div>;
}

function renderAt(url: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[url]}>
        <LocationProbe />
        <AppRoutes />
      </MemoryRouter>
    </QueryClientProvider>,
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

describe('ТК-1 доступ к вкладке «Витрина»', () => {
  beforeEach(() => {
    signIn(null);
    useUIStore.setState({
      isAuthModalOpen: false,
      authModalTab: 'login',
      authIntent: null,
      isMobileMenuOpen: false,
    });
    useFavoritesStore.setState({ count: 0 });
    vi.mocked(listShowcaseDirections).mockReset();
    vi.mocked(listShowcaseSuggestions).mockReset();
    vi.mocked(getSupplyDictionary).mockReset();
    vi.mocked(listShowcaseDirections).mockResolvedValue({ items: [], budgets: [] });
    vi.mocked(listShowcaseSuggestions).mockResolvedValue([]);
    vi.mocked(getSupplyDictionary).mockResolvedValue([]);
  });

  it('администратор видит пункт «Витрина» и открывает страницу', async () => {
    signIn(person('admin'));
    renderAt('/manager/showcase');

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Витрина' })).toBeInTheDocument();
    });
    expect(screen.getAllByText('Витрина').length).toBeGreaterThan(0);
    expect(listShowcaseDirections).toHaveBeenCalled();
  });

  it('менеджер с правом showcase видит пункт и страницу', async () => {
    signIn(person('manager', [RIGHT.showcase]));
    renderAt('/manager');

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Дашборд менеджера' })).toBeInTheDocument();
    });
    expect(screen.getAllByText('Витрина').length).toBeGreaterThan(0);
  });

  it('менеджер без права не видит пункт, прямой адрес открывает «Нет доступа», запросы не уходят', async () => {
    signIn(person('manager', []));
    renderAt('/manager/showcase');

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Нет доступа к этому разделу' })).toBeInTheDocument();
    });
    expect(screen.queryByRole('heading', { name: 'Витрина' })).not.toBeInTheDocument();
    expect(screen.queryByText('Витрина')).not.toBeInTheDocument();
    expect(listShowcaseDirections).not.toHaveBeenCalled();
    expect(listShowcaseSuggestions).not.toHaveBeenCalled();
    expect(getSupplyDictionary).not.toHaveBeenCalled();
  });

  it('клиент не входит в кабинет менеджера и не вызывает методы витрины', async () => {
    signIn(person('client'));
    renderAt('/manager/showcase');

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Главная страница' })).toBeInTheDocument();
    });
    expect(listShowcaseDirections).not.toHaveBeenCalled();
    expect(listShowcaseSuggestions).not.toHaveBeenCalled();
  });
});
