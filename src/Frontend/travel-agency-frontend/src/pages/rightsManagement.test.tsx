import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import AdminUsersPage from './AdminUsersPage';
import AdminUserCardPage from './AdminUserCardPage';
import ManagerTeamPage from './ManagerTeamPage';
import ManagerTeamCardPage from './ManagerTeamCardPage';
import { RIGHT, SENIOR_MANAGER_SET } from '@/domain/rights';
import { useAuthStore } from '@/store/authStore';
import type { User } from '@/types';

const getAdminUsers = vi.fn();
const getAdminUser = vi.fn();
const changeAdminUserRights = vi.fn();
const changeAdminUserRole = vi.fn();
const blockAdminUser = vi.fn();
const unblockAdminUser = vi.fn();
const getUnfinishedBookings = vi.fn();

vi.mock('@/api/adminUsers', () => ({
  getAdminUsers: (...args: unknown[]) => getAdminUsers(...args),
  getAdminUser: (...args: unknown[]) => getAdminUser(...args),
  changeAdminUserRights: (...args: unknown[]) => changeAdminUserRights(...args),
  changeAdminUserRole: (...args: unknown[]) => changeAdminUserRole(...args),
  blockAdminUser: (...args: unknown[]) => blockAdminUser(...args),
  unblockAdminUser: (...args: unknown[]) => unblockAdminUser(...args),
  getUnfinishedBookings: (...args: unknown[]) => getUnfinishedBookings(...args),
  adminUserErrorMessage: (_error: unknown, fallback: string) => fallback,
}));

vi.mock('react-hot-toast', () => ({
  default: { error: vi.fn(), success: vi.fn() },
}));

const adminId = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const seniorId = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';
const annaId = 'cccccccc-cccc-cccc-cccc-cccccccccccc';
const mariaId = 'dddddddd-dddd-dddd-dddd-dddddddddddd';
const otherSeniorId = 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee';

function staff(overrides: Partial<User> = {}): User {
  return {
    id: adminId,
    email: 'admin@example.com',
    firstName: 'Павел',
    lastName: 'Громов',
    phone: '',
    role: 'admin',
    rights: [],
    createdAt: '2026-01-01T00:00:00.000Z',
    ...overrides,
  };
}

function signIn(user: User) {
  useAuthStore.setState({
    user,
    isAuthenticated: true,
    isLoading: false,
    profileUnread: false,
  });
}

function person(overrides: Record<string, unknown> = {}) {
  return {
    id: annaId,
    firstName: 'Анна',
    lastName: 'Орлова',
    email: 'anna@example.com',
    phone: null,
    role: 'Manager',
    status: 'Active',
    createdAt: '2026-10-01T10:00:00.000Z',
    lastLoginAt: null,
    blockedAt: null,
    blockReason: null,
    rights: [RIGHT.takeQueue, RIGHT.showcase],
    rightsCount: 2,
    isSenior: false,
    hasNoRights: false,
    ...overrides,
  };
}

function renderUsers() {
  return render(
    <MemoryRouter>
      <AdminUsersPage />
    </MemoryRouter>,
  );
}

function renderCard(userId = annaId) {
  return render(
    <MemoryRouter initialEntries={[`/admin/users/${userId}`]}>
      <Routes>
        <Route path="/admin/users/:userId" element={<AdminUserCardPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

function renderTeam(path = '/manager/managers') {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="/manager/managers" element={<ManagerTeamPage />} />
        <Route path="/manager/managers/:userId" element={<ManagerTeamCardPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

describe('экраны управления правами', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    signIn(staff());
    getUnfinishedBookings.mockResolvedValue({ count: 3 });
  });

  it('список пользователей показывает метки, число прав и фильтр главного менеджера', async () => {
    const actor = userEvent.setup();
    getAdminUsers.mockResolvedValue({
      items: [
        person({
          id: seniorId,
          firstName: 'Сергей',
          lastName: 'Ким',
          email: 'sergey@example.com',
          rights: [...SENIOR_MANAGER_SET],
          rightsCount: 5,
          isSenior: true,
        }),
        person({
          id: mariaId,
          firstName: 'Мария',
          lastName: 'Лебедева',
          email: 'maria@example.com',
          rights: [],
          rightsCount: 0,
          hasNoRights: true,
        }),
        person({
          id: 'ffffffff-ffff-ffff-ffff-ffffffffffff',
          firstName: 'Игорь',
          lastName: 'Петров',
          email: 'igor@example.com',
          role: 'Client',
          rights: [],
          rightsCount: 0,
          hasNoRights: false,
        }),
        person({
          id: adminId,
          firstName: 'Павел',
          lastName: 'Громов',
          email: 'admin@example.com',
          role: 'Admin',
          rights: [],
          rightsCount: 9,
        }),
      ],
      total: 4,
      page: 1,
      pageSize: 20,
      queueWithoutHandler: false,
    });

    renderUsers();

    expect(await screen.findByText('Сергей Ким')).toBeInTheDocument();
    expect(screen.getByText('Главный')).toBeInTheDocument();
    expect(screen.getByText('Без прав')).toBeInTheDocument();
    expect(screen.getByText('5 из 9')).toBeInTheDocument();
    expect(screen.getByText('0 из 9')).toBeInTheDocument();
    expect(screen.getByText('все права')).toBeInTheDocument();
    expect(screen.getByText('не настраиваются')).toBeInTheDocument();

    await actor.selectOptions(screen.getByLabelText('Фильтр по роли'), 'senior');
    await actor.click(screen.getByRole('button', { name: 'Найти' }));

    await waitFor(() => {
      expect(getAdminUsers).toHaveBeenCalledWith(expect.objectContaining({ senior: true, page: 1 }));
    });
  });

  it('подсказка очереди администратору появляется только когда нет менеджера с правом 3', async () => {
    getAdminUsers.mockResolvedValue({
      items: [person()],
      total: 1,
      page: 1,
      pageSize: 20,
      queueWithoutHandler: true,
    });
    renderUsers();

    expect(
      await screen.findByText(/В очереди есть заявки, а менеджеров с правом «Брать заявки из очереди» нет/),
    ).toBeInTheDocument();
  });

  it('менеджер с правом сотрудников не видит подсказку очереди', async () => {
    signIn(staff({ id: seniorId, role: 'manager', rights: [RIGHT.manageStaff] }));
    getAdminUsers.mockResolvedValue({
      items: [person()],
      total: 1,
      page: 1,
      pageSize: 20,
      queueWithoutHandler: true,
    });
    renderUsers();

    expect(await screen.findByText('Анна Орлова')).toBeInTheDocument();
    expect(
      screen.queryByText(/В очереди есть заявки, а менеджеров с правом «Брать заявки из очереди» нет/),
    ).not.toBeInTheDocument();
  });

  it('блок «Права» свёрнут, набор пачкает черновик, сохранение шлёт полный список', async () => {
    const actor = userEvent.setup();
    getAdminUser.mockResolvedValue({ user: person({ rights: [], rightsCount: 0, hasNoRights: true }), audit: [] });
    changeAdminUserRights.mockResolvedValue({
      user: person({ rights: [...SENIOR_MANAGER_SET], rightsCount: 5, isSenior: true }),
      message: 'Права изменены',
    });

    renderCard();

    expect(await screen.findByRole('heading', { name: 'Права' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Клиенты и чаты/ })).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('switch', { name: 'Клиенты других менеджеров' })).not.toBeInTheDocument();

    await actor.click(screen.getByRole('radio', { name: 'Главный менеджер' }));
    expect(screen.getByRole('status')).toHaveTextContent('Не сохранено');
    expect(screen.getByRole('button', { name: 'Сохранить' })).toBeInTheDocument();

    await actor.click(screen.getByRole('button', { name: 'Сохранить' }));
    expect(await screen.findByRole('heading', { name: 'Назначить главным менеджером?' })).toBeInTheDocument();
    await actor.click(screen.getByRole('button', { name: 'Подтвердить' }));

    await waitFor(() => {
      expect(changeAdminUserRights).toHaveBeenCalledWith(annaId, [...SENIOR_MANAGER_SET]);
    });
  });

  it('переключатель права помечает область «изменено» и отмена возвращает сохранённое', async () => {
    const actor = userEvent.setup();
    getAdminUser.mockResolvedValue({ user: person(), audit: [] });
    renderCard();

    await actor.click(await screen.findByRole('button', { name: /Клиенты и чаты/ }));
    await actor.click(screen.getByRole('switch', { name: 'Клиенты других менеджеров' }));

    expect(screen.getByRole('button', { name: /Клиенты и чаты/ })).toHaveTextContent('изменено');
    expect(screen.getByText('изменено')).toBeInTheDocument();

    await actor.click(screen.getByRole('button', { name: 'Отменить' }));
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
    expect(screen.getByRole('switch', { name: 'Клиенты других менеджеров' })).toHaveAttribute('aria-checked', 'false');
  });

  it('набор «Менеджер» не отмечен, пока черновик не пустой', async () => {
    getAdminUser.mockResolvedValue({
      user: person({
        rights: [RIGHT.othersClients, RIGHT.takeQueue, RIGHT.manageForeignBookings],
        rightsCount: 3,
      }),
      audit: [],
    });
    renderCard();

    expect(await screen.findByRole('radio', { name: 'Менеджер' })).toHaveAttribute('aria-checked', 'false');
    expect(screen.getByRole('radio', { name: 'Главный менеджер' })).toHaveAttribute('aria-checked', 'false');
  });

  it('пока число заявок не получено, подтверждение не пишет ноль', async () => {
    const actor = userEvent.setup();
    let release: (value: { count: number }) => void = () => undefined;
    getUnfinishedBookings.mockImplementation(
      () =>
        new Promise<{ count: number }>((resolve) => {
          release = resolve;
        }),
    );
    getAdminUser.mockResolvedValue({ user: person(), audit: [] });
    renderCard();

    await actor.selectOptions(await screen.findByLabelText('Роль'), 'Client');
    expect(screen.queryByText(/заявки \(0\)/)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Подтвердить' })).toBeDisabled();
    release({ count: 3 });
    expect(await screen.findByText(/Его заявки \(3\) вернутся в очередь/)).toBeInTheDocument();
  });

  it('повышение менеджера до администратора не говорит о возврате заявок', async () => {
    const actor = userEvent.setup();
    getAdminUser.mockResolvedValue({ user: person(), audit: [] });
    renderCard();

    await actor.selectOptions(await screen.findByLabelText('Роль'), 'Admin');
    expect(await screen.findByText(/станет администратором/)).toBeInTheDocument();
    expect(screen.queryByText(/вернутся в очередь/)).not.toBeInTheDocument();
    expect(getUnfinishedBookings).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: 'Подтвердить' })).toBeEnabled();
  });

  it('смена роли менеджера ждёт число заявок и показывает возврат в очередь', async () => {
    const actor = userEvent.setup();
    getAdminUser.mockResolvedValue({ user: person(), audit: [] });
    renderCard();

    await actor.selectOptions(await screen.findByLabelText('Роль'), 'Client');
    expect(await screen.findByText(/Его заявки \(3\) вернутся в очередь/)).toBeInTheDocument();
    expect(getUnfinishedBookings).toHaveBeenCalledWith(annaId);

    getUnfinishedBookings.mockRejectedValueOnce(new Error('unavailable'));
    await actor.click(screen.getByRole('button', { name: 'Отмена' }));
    await actor.selectOptions(screen.getByLabelText('Роль'), 'Client');
    expect(await screen.findByText(/Не удалось получить число заявок/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Подтвердить' })).toBeDisabled();
  });

  it('блокировка менеджера показывает число возвращаемых заявок', async () => {
    const actor = userEvent.setup();
    getAdminUser.mockResolvedValue({ user: person(), audit: [] });
    renderCard();

    await actor.click(await screen.findByRole('button', { name: 'Заблокировать' }));
    expect(await screen.findByText(/Заявки менеджера \(3\) вернутся в очередь/)).toBeInTheDocument();
  });

  it('раздел «Менеджеры» даёт править обычного менеджера и закрывает главного и себя', async () => {
    const actor = userEvent.setup();
    signIn(
      staff({
        id: seniorId,
        role: 'manager',
        firstName: 'Сергей',
        lastName: 'Ким',
        rights: [...SENIOR_MANAGER_SET],
      }),
    );
    getAdminUsers.mockResolvedValue({
      items: [
        person(),
        person({
          id: mariaId,
          firstName: 'Мария',
          lastName: 'Лебедева',
          rights: [],
          rightsCount: 0,
          hasNoRights: true,
        }),
        person({
          id: otherSeniorId,
          firstName: 'Дмитрий',
          lastName: 'Соколов',
          rights: [...SENIOR_MANAGER_SET],
          rightsCount: 5,
          isSenior: true,
        }),
        person({
          id: seniorId,
          firstName: 'Сергей',
          lastName: 'Ким',
          rights: [...SENIOR_MANAGER_SET],
          rightsCount: 5,
          isSenior: true,
        }),
      ],
      total: 4,
      page: 1,
      pageSize: 20,
    });
    getAdminUser.mockImplementation(async (id: string) => {
      if (id === otherSeniorId) {
        return {
          user: person({
            id: otherSeniorId,
            firstName: 'Дмитрий',
            lastName: 'Соколов',
            rights: [...SENIOR_MANAGER_SET],
            rightsCount: 5,
            isSenior: true,
          }),
          audit: [],
        };
      }
      if (id === seniorId) {
        return {
          user: person({
            id: seniorId,
            firstName: 'Сергей',
            lastName: 'Ким',
            rights: [...SENIOR_MANAGER_SET],
            rightsCount: 5,
            isSenior: true,
          }),
          audit: [],
        };
      }
      return { user: person(), audit: [] };
    });

    const list = renderTeam();
    expect(await screen.findByRole('heading', { name: 'Менеджеры' })).toBeInTheDocument();
    expect(screen.getByText('Только администратор')).toBeInTheDocument();
    expect(screen.getByText('Свои права менять нельзя')).toBeInTheDocument();
    expect(screen.getAllByRole('link', { name: 'Права' }).length).toBeGreaterThan(0);
    list.unmount();

    const anna = renderTeam(`/manager/managers/${annaId}`);
    expect(await screen.findByRole('heading', { name: 'Анна Орлова' })).toBeInTheDocument();
    await actor.click(screen.getByRole('button', { name: /Сайт и отзывы/ }));
    expect(screen.getByRole('switch', { name: 'Витрина туров' })).toBeDisabled();
    expect(screen.getAllByText('Нет у вас').length).toBeGreaterThan(0);
    await actor.click(screen.getByRole('button', { name: /Управление/ }));
    expect(screen.getByRole('switch', { name: 'Управлять правами менеджеров' })).toBeDisabled();
    expect(screen.getByText('Только администратор')).toBeInTheDocument();
    anna.unmount();

    const other = renderTeam(`/manager/managers/${otherSeniorId}`);
    expect(await screen.findByText('Права главного менеджера меняет только администратор.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Сохранить' })).not.toBeInTheDocument();
    other.unmount();

    renderTeam(`/manager/managers/${seniorId}`);
    expect(await screen.findByText('Свои права менять нельзя.')).toBeInTheDocument();
  });
});
