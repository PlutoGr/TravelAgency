import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import ProtectedRoute from './ProtectedRoute';
import { useAuthStore } from '@/store/authStore';

vi.mock('@/api/auth', () => ({
  loginRequest: vi.fn(),
  registerRequest: vi.fn(),
  logout: vi.fn(),
  getMe: vi.fn(),
  updateProfile: vi.fn(),
}));

describe('ProtectedRoute unread profile', () => {
  beforeEach(() => {
    useAuthStore.setState({
      user: null,
      isAuthenticated: false,
      isLoading: false,
      profileUnread: true,
    });
  });

  it('shows a retry instead of treating the visitor as a guest', async () => {
    const user = userEvent.setup();
    const retry = vi.fn();
    useAuthStore.setState({ retryProfile: retry });

    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <Routes>
          <Route element={<ProtectedRoute />}>
            <Route path="dashboard" element={<div>Кабинет</div>} />
          </Route>
          <Route path="/" element={<div>Главная</div>} />
        </Routes>
      </MemoryRouter>,
    );

    expect(screen.getByRole('alert')).toHaveTextContent('Не удалось прочитать профиль');
    expect(screen.queryByText('Кабинет')).not.toBeInTheDocument();
    expect(screen.queryByText('Главная')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(retry).toHaveBeenCalledOnce();
  });
});
