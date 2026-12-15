import { createElement } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import type { User } from '@/types';
import { useAuthStore } from '@/store/authStore';
import MessagesPage from './MessagesPage';

vi.mock('@/components/chat/MessagesSection', () => ({
  default: ({ audience }: { audience: string }) => createElement('h1', null, `Переписка ${audience}`),
}));

function person(role: User['role']): User {
  return {
    id: `${role}-1`,
    email: `${role}@example.com`,
    firstName: 'Тест',
    lastName: 'Пользователь',
    phone: '',
    role,
    createdAt: '2026-01-01T00:00:00Z',
  };
}

function LocationProbe() {
  const location = useLocation();
  return <div data-testid="location">{`${location.pathname}${location.search}${location.hash}`}</div>;
}

function Back() {
  const navigate = useNavigate();
  return (
    <button type="button" onClick={() => navigate(-1)}>
      Назад
    </button>
  );
}

function renderAt(url: string) {
  return render(
    <MemoryRouter initialEntries={['/dashboard', url]} initialIndex={1}>
      <LocationProbe />
      <Back />
      <Routes>
        <Route path="/dashboard" element={<h1>Кабинет</h1>} />
        <Route path="/dashboard/messages" element={<MessagesPage />} />
        <Route path="/manager/messages" element={<MessagesPage />} />
        <Route path="/admin/messages" element={<MessagesPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

function signIn(role: User['role'] | null) {
  useAuthStore.setState({
    user: role ? person(role) : null,
    isAuthenticated: role !== null,
    isLoading: false,
  });
}

describe('MessagesPage', () => {
  beforeEach(() => {
    signIn(null);
  });

  it('менеджер с /dashboard/messages попадает в свои сообщения, назад не возвращает этот адрес', async () => {
    const user = userEvent.setup();
    signIn('manager');
    const plain = renderAt('/dashboard/messages');
    expect(plain.getByTestId('location').textContent).toBe('/manager/messages');
    expect(plain.getByRole('heading', { name: 'Переписка staff' })).toBeInTheDocument();
    plain.unmount();

    renderAt('/dashboard/messages?chat=c1#thread');

    expect(screen.getByTestId('location').textContent).toBe('/manager/messages?chat=c1#thread');
    expect(screen.getByRole('heading', { name: 'Переписка staff' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Переписка client' })).not.toBeInTheDocument();
    expect(screen.queryByText('Сообщения клиентов')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Назад' }));
    expect(screen.getByTestId('location').textContent).toBe('/dashboard');
    expect(screen.getByRole('heading', { name: 'Кабинет' })).toBeInTheDocument();
  });

  it('администратор с параметром заявки попадает в свои сообщения', () => {
    signIn('admin');
    renderAt('/dashboard/messages?booking=b1');

    expect(screen.getByTestId('location').textContent).toBe('/admin/messages?booking=b1');
    expect(screen.getByRole('heading', { name: 'Переписка staff' })).toBeInTheDocument();
    expect(screen.queryByText('Сообщения клиентов')).not.toBeInTheDocument();
    expect(screen.queryByText('Открыть сообщения')).not.toBeInTheDocument();
  });

  it('клиент остаётся на своей переписке', () => {
    signIn('client');
    renderAt('/dashboard/messages');

    expect(screen.getByTestId('location').textContent).toBe('/dashboard/messages');
    expect(screen.getByRole('heading', { name: 'Переписка client' })).toBeInTheDocument();
  });

  it.each(['/manager/messages', '/admin/messages'])('%s открывается как переписка сотрудника', (url) => {
    signIn(url.startsWith('/admin') ? 'admin' : 'manager');
    renderAt(url);

    expect(screen.getByTestId('location').textContent).toBe(url);
    expect(screen.getByRole('heading', { name: 'Переписка staff' })).toBeInTheDocument();
  });

  it('без известной роли не уводит и не показывает клиентскую переписку', () => {
    signIn(null);
    renderAt('/dashboard/messages');

    expect(screen.getByTestId('location').textContent).toBe('/dashboard/messages');
    expect(screen.queryByRole('heading', { name: /Переписка/ })).not.toBeInTheDocument();
    expect(screen.queryByText('Сообщения клиентов')).not.toBeInTheDocument();
  });
});
