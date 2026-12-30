import type { ReactNode } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { LayoutDashboard } from 'lucide-react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import * as authApi from '@/api/auth';
import Header from './Header';
import Footer from './Footer';
import Sidebar from './Sidebar';
import { cabinetChrome } from './cabinetNav';
import { EMPTY_SITE_SETTINGS } from '@/domain/siteSettings';
import { useAuthStore } from '@/store/authStore';
import { useFavoritesStore } from '@/store/favoritesStore';
import { useSiteSettingsStore } from '@/store/siteSettingsStore';
import { useUIStore } from '@/store/uiStore';

// Exit-анимация меню держит пункты в DOM после закрытия. В тесте смотрим
// состояние меню, а не длительность transition.
vi.mock('@/api/showcase', () => ({
  listShowcaseSuggestions: vi.fn().mockResolvedValue([]),
}));

vi.mock('framer-motion', async () => {
  const actual = await vi.importActual<typeof import('framer-motion')>('framer-motion');
  return {
    ...actual,
    AnimatePresence: ({ children }: { children?: ReactNode }) => children ?? null,
  };
});

function LocationProbe() {
  const location = useLocation();
  return (
    <div data-testid="location">{`${location.pathname}${location.hash}`}</div>
  );
}

function renderHeader(path = '/') {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route
          path="*"
          element={
            <>
              <Header />
              <div id="reviews" />
              <div id="contacts" />
              <LocationProbe />
            </>
          }
        />
      </Routes>
    </MemoryRouter>,
  );
}

function menuToggle(): HTMLElement {
  const icon = document.querySelector('button svg.lucide-menu');
  const button = icon?.closest('button');
  if (!(button instanceof HTMLElement)) {
    throw new Error('кнопка мобильного меню не найдена');
  }
  return button;
}

function locationText(): string {
  return screen.getByTestId('location').textContent ?? '';
}

describe('Header', () => {
  beforeEach(() => {
    useUIStore.setState({
      isMobileMenuOpen: false,
      isAuthModalOpen: false,
      authModalTab: 'login',
    });
    useAuthStore.setState({
      user: null,
      isAuthenticated: false,
      isLoading: false,
      profileUnread: false,
    });
    useFavoritesStore.setState({ count: 0 });
    useSiteSettingsStore.setState({ settings: EMPTY_SITE_SETTINGS });
    window.history.pushState({}, '', '/');
    HTMLElement.prototype.scrollIntoView = vi.fn();
  });

  it('keeps retry on an unread profile and does not offer guest login', () => {
    useAuthStore.setState({
      user: null,
      isAuthenticated: false,
      isLoading: false,
      profileUnread: true,
    });
    renderHeader();

    expect(screen.getByRole('button', { name: 'Повторить' })).toBeEnabled();
    expect(screen.queryByRole('button', { name: 'Войти' })).not.toBeInTheDocument();
  });

  it('disables retry while the unread profile is still being read', () => {
    useAuthStore.setState({
      user: null,
      isAuthenticated: false,
      isLoading: true,
      profileUnread: true,
    });
    renderHeader();

    expect(screen.getByRole('button', { name: 'Повторить' })).toBeDisabled();
    expect(screen.queryByRole('button', { name: 'Войти' })).not.toBeInTheDocument();
  });

  it('does not show directions and keeps tours, reviews and contacts', async () => {
    const user = userEvent.setup();
    renderHeader();

    expect(screen.queryByRole('button', { name: 'Направления' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Туры' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Отзывы' })).toHaveAttribute('href', '/#reviews');
    expect(screen.getByRole('link', { name: 'Контакты' })).toHaveAttribute('href', '/#contacts');

    await user.click(menuToggle());

    expect(screen.queryByRole('button', { name: 'Направления' })).not.toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'Туры' })).toHaveLength(2);
    expect(screen.getAllByRole('link', { name: 'Отзывы' })).toHaveLength(2);
    expect(screen.getAllByRole('link', { name: 'Контакты' })).toHaveLength(2);
    for (const link of screen.getAllByRole('link', { name: 'Отзывы' })) {
      expect(link).toHaveAttribute('href', '/#reviews');
    }
    for (const link of screen.getAllByRole('link', { name: 'Контакты' })) {
      expect(link).toHaveAttribute('href', '/#contacts');
    }
  });

  it('navigates tours, reviews and contacts from the desktop menu', async () => {
    const user = userEvent.setup();
    renderHeader('/start');

    await user.click(screen.getByRole('button', { name: 'Туры' }));
    expect(locationText()).toBe('/tours');

    await user.click(screen.getByRole('link', { name: 'Отзывы' }));
    expect(locationText()).toBe('/#reviews');

    await user.click(screen.getByRole('link', { name: 'Контакты' }));
    expect(locationText()).toBe('/#contacts');
    expect(HTMLElement.prototype.scrollIntoView).not.toHaveBeenCalled();
  });

  it('navigates from the mobile menu and closes it', async () => {
    const user = userEvent.setup();
    window.history.pushState({}, '', '/start');
    renderHeader('/start');

    await user.click(menuToggle());
    const tours = screen.getAllByRole('button', { name: 'Туры' });
    await user.click(tours[tours.length - 1]);

    expect(locationText()).toBe('/tours');
    expect(useUIStore.getState().isMobileMenuOpen).toBe(false);
    await waitFor(() => {
      expect(screen.getAllByRole('button', { name: 'Туры' })).toHaveLength(1);
    });
  });
});

function signIn(role: 'client' | 'manager' | 'admin') {
  useAuthStore.setState({
    user: {
      id: 'user-1',
      email: 'marina@example.com',
      firstName: 'Марина',
      lastName: 'Иванова',
      phone: '',
      role,
      createdAt: '2026-01-01T00:00:00Z',
    },
    isAuthenticated: true,
    isLoading: false,
  });
}

function setPhone(phone: string | null) {
  useSiteSettingsStore.setState({
    settings: { ...EMPTY_SITE_SETTINGS, supportPhone: phone },
  });
}

function favoriteLinks(): HTMLElement[] {
  return screen.getAllByRole('link').filter((link) => link.getAttribute('href') === '/dashboard/favorites');
}

describe('Header pointer', () => {
  beforeEach(() => {
    useUIStore.setState({
      isMobileMenuOpen: false,
      isAuthModalOpen: false,
      authModalTab: 'login',
    });
    useAuthStore.setState({
      user: null,
      isAuthenticated: false,
      isLoading: false,
      profileUnread: false,
    });
    useFavoritesStore.setState({ count: 3 });
    useSiteSettingsStore.setState({ settings: EMPTY_SITE_SETTINGS });
    window.history.pushState({}, '', '/');
    HTMLElement.prototype.scrollIntoView = vi.fn();
  });

  it('ТК-10 на широкой полосе курсор ссылки только у нажимаемых пунктов', async () => {
    const user = userEvent.setup();
    renderHeader();

    expect(screen.getByRole('link', { name: 'TravelAgency' })).toHaveClass('cursor-pointer');
    expect(screen.getByRole('button', { name: 'Туры' })).toHaveClass('cursor-pointer');
    expect(screen.getByRole('link', { name: 'Отзывы' })).toHaveClass('cursor-pointer');
    expect(screen.getByRole('link', { name: 'Контакты' })).toHaveClass('cursor-pointer');
    expect(screen.getByRole('button', { name: 'Войти' })).toHaveClass('cursor-pointer');
    const hearts = favoriteLinks();
    expect(hearts).toHaveLength(2);
    for (const heart of hearts) {
      expect(heart).toHaveClass('cursor-pointer');
      expect(heart).toHaveTextContent('3');
    }
    expect(screen.queryByRole('button', { name: 'Профиль' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Профиль' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Туры' }));
    expect(locationText()).toBe('/tours');
  });

  it('ТК-10 телефон со ссылкой получает курсор, телефон без вызова остаётся текстом', async () => {
    const user = userEvent.setup();
    setPhone('+79991234567');
    const view = renderHeader();
    const tel = screen.getByRole('link', { name: '+79991234567' });
    expect(tel).toHaveAttribute('href', 'tel:+79991234567');
    expect(tel).toHaveClass('cursor-pointer');
    view.unmount();

    setPhone('12345');
    renderHeader();
    const plain = screen.getByText('12345');
    expect(plain.tagName).toBe('SPAN');
    expect(plain).not.toHaveClass('cursor-pointer');
    expect(document.querySelector('a[href^="tel:"]')).toBeNull();
    await user.click(menuToggle());
    const phones = screen.getAllByText('12345');
    expect(phones).toHaveLength(2);
    for (const phone of phones) {
      expect(phone.tagName).toBe('SPAN');
      expect(phone).not.toHaveClass('cursor-pointer');
    }
  });

  it('ТК-10 зона вошедшего показывает короткое имя и открывает прежнее меню', async () => {
    const user = userEvent.setup();
    signIn('client');
    renderHeader();

    const zone = screen.getByRole('button', { name: /Марина/ });
    expect(zone).toHaveClass('cursor-pointer');
    expect(zone).toHaveTextContent('Марина');
    expect(zone.textContent).not.toContain('Иванова');
    expect(screen.queryByRole('button', { name: 'Профиль' })).not.toBeInTheDocument();

    await user.click(zone);
    expect(screen.getByRole('button', { name: 'Главная' })).toHaveClass('cursor-pointer');
    expect(screen.getByRole('button', { name: 'Мои бронирования' })).toHaveClass('cursor-pointer');
    expect(screen.getByRole('button', { name: 'Сообщения' })).toHaveClass('cursor-pointer');
    expect(screen.getByRole('button', { name: 'Избранное' })).toHaveClass('cursor-pointer');
    expect(screen.getByRole('button', { name: 'Профиль' })).toHaveClass('cursor-pointer');
    expect(screen.getByRole('button', { name: 'Выход' })).toHaveClass('cursor-pointer');
    expect(screen.queryByRole('button', { name: 'Панель менеджера' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Администрирование' })).not.toBeInTheDocument();
    expect(screen.queryByText('Другие разделы')).not.toBeInTheDocument();
    const email = screen.getByText('marina@example.com');
    expect(email.tagName).toBe('P');
    expect(email).not.toHaveClass('cursor-pointer');
    expect(email.closest('button')).toBeNull();

    await user.click(favoriteLinks()[0]);
    expect(locationText()).toBe('/dashboard/favorites');
  });

  it.each([
    ['manager', 'Панель менеджера'],
    ['admin', 'Администрирование'],
  ] as const)('ТК-11 пункт %s есть только у своей роли и с курсором ссылки', async (role, label) => {
    const user = userEvent.setup();
    signIn(role);
    renderHeader();
    await user.click(screen.getByRole('button', { name: /Марина/ }));
    expect(screen.getByRole('button', { name: label })).toHaveClass('cursor-pointer');
    if (role === 'manager') {
      expect(screen.queryByRole('button', { name: 'Администрирование' })).not.toBeInTheDocument();
    } else {
      expect(screen.getByRole('button', { name: 'Панель менеджера' })).toHaveClass('cursor-pointer');
    }
    await user.click(screen.getByRole('button', { name: 'Главная' }));
    expect(locationText()).toBe('/dashboard');
  });

  it('на панели менеджера меню шапки повторяет сайдбар и оставляет переход в кабинет', async () => {
    const user = userEvent.setup();
    signIn('manager');
    renderHeader('/manager/bookings');
    await user.click(screen.getByRole('button', { name: /Марина/ }));
    const menu = screen.getByRole('group', { name: 'Меню кабинета' });
    expect(within(menu).getByText('Другие разделы')).toBeInTheDocument();
    expect(within(menu).getAllByRole('button').map((button) => button.textContent?.trim())).toEqual([
      'Дашборд',
      'Бронирования',
      'Сообщения',
      'Туры',
      'Клиенты',
      'Личный кабинет',
      'Выход',
    ]);
    for (const label of ['Дашборд', 'Бронирования', 'Сообщения', 'Туры', 'Клиенты', 'Личный кабинет', 'Выход']) {
      expect(within(menu).getByRole('button', { name: label })).toHaveClass('cursor-pointer');
    }
    expect(within(menu).queryByRole('button', { name: 'Главная' })).not.toBeInTheDocument();
    expect(within(menu).queryByRole('button', { name: 'Профиль' })).not.toBeInTheDocument();
    expect(within(menu).queryByRole('button', { name: 'Избранное' })).not.toBeInTheDocument();
    expect(within(menu).queryByRole('button', { name: 'Администрирование' })).not.toBeInTheDocument();
    await user.click(within(menu).getByRole('button', { name: 'Клиенты' }));
    expect(locationText()).toBe('/manager/clients');
  });

  it('в администрировании меню шапки повторяет сайдбар этого кабинета', async () => {
    const user = userEvent.setup();
    signIn('admin');
    renderHeader('/admin/users');
    await user.click(screen.getByRole('button', { name: /Марина/ }));
    const menu = screen.getByRole('group', { name: 'Меню кабинета' });
    expect(within(menu).getByText('Другие разделы')).toBeInTheDocument();
    expect(within(menu).getAllByRole('button').map((button) => button.textContent?.trim())).toEqual([
      'Пользователи',
      'Сообщения',
      'Настройки сайта',
      'Личный кабинет',
      'Панель менеджера',
      'Выход',
    ]);
    expect(within(menu).queryByRole('button', { name: 'Администрирование' })).not.toBeInTheDocument();
    expect(within(menu).queryByRole('button', { name: 'Избранное' })).not.toBeInTheDocument();
    expect(within(menu).queryByRole('button', { name: 'Главная' })).not.toBeInTheDocument();
    expect(within(menu).queryByRole('button', { name: 'Дашборд' })).not.toBeInTheDocument();
    await user.click(within(menu).getByRole('button', { name: 'Настройки сайта' }));
    expect(locationText()).toBe('/admin/settings');
  });

  it('ТК-11 узкое меню и выход держат курсор, почта и блок имени остаются текстом', async () => {
    const logout = vi.spyOn(authApi, 'logout').mockResolvedValue(undefined);
    const user = userEvent.setup();
    signIn('admin');
    setPhone('+79991234567');
    renderHeader('/start');

    const toggle = menuToggle();
    expect(toggle).toHaveClass('cursor-pointer');
    await user.click(toggle);
    expect(screen.getByText('Другие разделы')).toBeInTheDocument();
    for (const label of ['Туры', 'Главная', 'Мои бронирования', 'Избранное', 'Профиль', 'Панель менеджера', 'Администрирование', 'Выход']) {
      const buttons = screen.getAllByRole('button', { name: label });
      expect(buttons.length).toBeGreaterThan(0);
      for (const button of buttons) expect(button).toHaveClass('cursor-pointer');
    }
    expect(screen.queryByRole('button', { name: 'Сообщения' })).not.toBeInTheDocument();
    for (const label of ['Отзывы', 'Контакты']) {
      for (const link of screen.getAllByRole('link', { name: label })) {
        expect(link).toHaveClass('cursor-pointer');
      }
    }
    for (const tel of screen.getAllByRole('link', { name: '+79991234567' })) {
      expect(tel).toHaveAttribute('href', 'tel:+79991234567');
      expect(tel).toHaveClass('cursor-pointer');
    }
    const email = screen.getByText('marina@example.com');
    expect(email.tagName).toBe('P');
    expect(email).not.toHaveClass('cursor-pointer');
    const fullName = screen.getByText('Марина Иванова');
    expect(fullName.closest('button')).toBeNull();
    expect(fullName).not.toHaveClass('cursor-pointer');

    await user.click(screen.getByRole('button', { name: 'Выход' }));
    expect(locationText()).toBe('/');
    expect(logout).toHaveBeenCalled();
    logout.mockRestore();
  });

  it('ТК-12 боковое меню и подвал не получают курсор ссылки этого среза', () => {
    render(
      <MemoryRouter>
        <Sidebar title="Кабинет" items={[{ icon: LayoutDashboard, label: 'Обзор', path: '/dashboard' }]} />
        <Footer />
      </MemoryRouter>,
    );

    const sidebar = document.querySelector('aside');
    expect(sidebar).not.toBeNull();
    expect(sidebar).toHaveClass('lg:rounded-[16px]', 'lg:shadow-card', 'bg-white');
    expect(sidebar?.className.split(' ')).not.toContain('border-r');
    expect(within(sidebar as HTMLElement).getByRole('link', { name: 'Обзор' })).toHaveClass('rounded-xl');
    expect(sidebar?.querySelector('.cursor-pointer')).toBeNull();
    expect(sidebar?.querySelector('button')).toBeNull();
    expect(document.querySelector('button svg.lucide-menu')).toBeNull();

    const footer = document.querySelector('footer');
    expect(footer?.querySelector('.cursor-pointer')).toBeNull();
    const subscribe = within(footer as HTMLElement).getByRole('button', { name: /Подписаться/ });
    expect(subscribe.className).toContain('disabled:cursor-not-allowed');
    expect(subscribe.className.split(' ')).not.toContain('cursor-pointer');
    expect(subscribe).toBeDisabled();
  });

  it('администратор на панели менеджера видит администрирование в блоке, без избранного', async () => {
    const user = userEvent.setup();
    signIn('admin');
    renderHeader('/manager');
    await user.click(screen.getByRole('button', { name: /Марина/ }));
    const menu = screen.getByRole('group', { name: 'Меню кабинета' });
    expect(within(menu).getByText('Другие разделы')).toBeInTheDocument();
    expect(within(menu).getAllByRole('button').map((button) => button.textContent?.trim())).toEqual([
      'Дашборд',
      'Бронирования',
      'Сообщения',
      'Туры',
      'Клиенты',
      'Витрина',
      'Менеджеры',
      'Личный кабинет',
      'Администрирование',
      'Выход',
    ]);
    expect(within(menu).queryByRole('button', { name: 'Избранное' })).not.toBeInTheDocument();
  });

  it.each(['manager', 'admin'] as const)(
    '%s в личном кабинете не видит «Сообщения» в меню шапки',
    async (role) => {
      const user = userEvent.setup();
      signIn(role);
      renderHeader('/dashboard');
      await user.click(screen.getByRole('button', { name: /Марина/ }));
      const menu = screen.getByRole('group', { name: 'Меню кабинета' });
      expect(within(menu).queryByRole('button', { name: 'Сообщения' })).not.toBeInTheDocument();
      expect(within(menu).getAllByRole('button').map((button) => button.textContent?.trim())).toEqual([
        'Главная',
        'Мои бронирования',
        'Избранное',
        'Профиль',
        'Панель менеджера',
        ...(role === 'admin' ? ['Администрирование'] : []),
        'Выход',
      ]);
    },
  );
});

describe('cabinetChrome', () => {
  it('один адрес держит один значок, блок зависит от роли и текущего кабинета', () => {
    const paths = [
      '/',
      '/dashboard',
      '/dashboard/bookings',
      '/dashboard/messages',
      '/manager',
      '/manager/clients',
      '/manager/messages',
      '/manager/managers',
      '/admin',
      '/admin/settings',
      '/admin/messages',
    ];
    const roles = ['client', 'manager', 'admin'] as const;
    const iconByPath = new Map<string, unknown>();

    for (const role of roles) {
      for (const path of paths) {
        const chrome = cabinetChrome(path, role);
        for (const item of [...chrome.items, ...chrome.otherSections]) {
          const previous = iconByPath.get(item.path);
          if (previous === undefined) iconByPath.set(item.path, item.icon);
          else expect(item.icon).toBe(previous);
        }
      }
    }

    const sharedMessages = ['/dashboard/messages', '/manager/messages', '/admin/messages'];
    const uniqueIcons = [...iconByPath.entries()]
      .filter(([path]) => !sharedMessages.includes(path))
      .map(([, icon]) => icon);
    expect(new Set(uniqueIcons).size).toBe(uniqueIcons.length);
    const messageIcons = sharedMessages.map((path) => iconByPath.get(path));
    expect(new Set(messageIcons).size).toBe(1);
    expect(iconByPath.get('/dashboard')).not.toBe(iconByPath.get('/manager'));

    const personalLabels = ['Главная', 'Мои бронирования', 'Избранное', 'Профиль'];
    const clientLabels = ['Главная', 'Мои бронирования', 'Сообщения', 'Избранное', 'Профиль'];

    const clientHome = cabinetChrome('/dashboard', 'client');
    expect(clientHome.title).toBe('Личный кабинет');
    expect(clientHome.items.map((item) => item.label)).toEqual(clientLabels);
    expect(clientHome.items.find((item) => item.label === 'Сообщения')?.path).toBe('/dashboard/messages');
    expect(clientHome.otherSections).toEqual([]);
    expect(clientHome.items.some((item) => item.label === 'Избранное')).toBe(true);

    expect(cabinetChrome('/dashboard', 'manager').items.map((item) => item.label)).toEqual(personalLabels);
    expect(cabinetChrome('/dashboard/profile', 'admin').items.map((item) => item.label)).toEqual(personalLabels);
    expect(cabinetChrome('/dashboard', null).items.map((item) => item.label)).toEqual(clientLabels);
    expect(cabinetChrome('/dashboard', undefined).items.map((item) => item.label)).toEqual(clientLabels);

    const managerPanel = cabinetChrome('/manager', 'manager');
    expect(managerPanel.items.map((item) => item.label)).toEqual([
      'Дашборд',
      'Бронирования',
      'Сообщения',
      'Туры',
      'Клиенты',
    ]);
    expect(managerPanel.items.find((item) => item.label === 'Сообщения')?.path).toBe('/manager/messages');
    expect(managerPanel.otherSections.map((item) => item.label)).toEqual(['Личный кабинет']);
    expect(managerPanel.items.some((item) => item.label === 'Избранное')).toBe(false);
    expect(managerPanel.otherSections[0]?.icon).toBe(clientHome.items[0]?.icon);

    const adminOnDashboard = cabinetChrome('/dashboard', 'admin');
    expect(adminOnDashboard.items.map((item) => item.label)).toEqual(personalLabels);
    expect(adminOnDashboard.otherSections.map((item) => item.label)).toEqual([
      'Панель менеджера',
      'Администрирование',
    ]);
    expect(adminOnDashboard.otherSections[0]?.icon).toBe(managerPanel.items[0]?.icon);

    const adminHome = cabinetChrome('/admin/users', 'admin');
    expect(adminHome.title).toBe('Администрирование');
    expect(adminHome.items.map((item) => item.label)).toEqual(['Пользователи', 'Сообщения', 'Настройки сайта']);
    expect(adminHome.otherSections.map((item) => item.path)).toEqual(['/dashboard', '/manager']);
    expect(adminHome.otherSections.some((item) => item.path === '/admin')).toBe(false);

    expect(cabinetChrome('/tours', null).otherSections).toEqual([]);
  });
});
