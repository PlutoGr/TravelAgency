export const EMPTY_USERS_TEXT =
  'Пользователи не найдены. Измените запрос или сбросьте фильтр';

export const ROLE_OPTIONS = [
  { value: 'Client', label: 'Клиент' },
  { value: 'Manager', label: 'Менеджер' },
  { value: 'Admin', label: 'Админ' },
] as const;

export type AdminRole = (typeof ROLE_OPTIONS)[number]['value'];

export const STATUS_OPTIONS = [
  { value: '', label: 'Все статусы' },
  { value: 'Active', label: 'Активен' },
  { value: 'Blocked', label: 'Заблокирован' },
] as const;

export function roleLabel(role: string): string {
  return ROLE_OPTIONS.find((option) => option.value === role)?.label ?? role;
}

export function statusLabel(status: string): string {
  if (status === 'Blocked') return 'Заблокирован';
  if (status === 'Active') return 'Активен';
  return status;
}

export function userDisplayName(user: { firstName: string; lastName: string }): string {
  return `${user.firstName} ${user.lastName}`.trim();
}

export function roleChangeConfirm(
  name: string,
  role: string,
  currentRole?: string,
  unfinishedCount?: number | null,
): string {
  const next =
    role === 'Client' ? 'клиентом' : role === 'Manager' ? 'менеджером без прав' : 'администратором';
  let text = `${name} станет ${next}.`;
  if (currentRole === 'Manager' && role === 'Client') {
    text += ' Все права менеджера будут сняты.';
    if (typeof unfinishedCount === 'number') {
      text += ` Его заявки (${unfinishedCount}) вернутся в очередь, их закрепление и возврат попадут в журнал.`;
    }
  } else if (currentRole === 'Manager') {
    text += ' Все права менеджера будут сняты.';
  }
  if (currentRole === 'Client' && role === 'Manager') {
    text +=
      ' Он будет видеть только своих клиентов и заявки и новых клиентов без заявки. Права можно выдать сразу после смены роли.';
  }
  return text;
}

export function blockConfirm(name: string, role: string, unfinishedCount?: number | null): string {
  let text = `Заблокировать ${name}?`;
  if (role === 'Manager' && typeof unfinishedCount === 'number') {
    text += ` Заявки менеджера (${unfinishedCount}) вернутся в очередь, запись попадёт в журнал. Сессии будут завершены сразу.`;
  } else if (role === 'Manager') {
    text += ' Сессии будут завершены сразу.';
  }
  return text;
}

export const QUEUE_WITHOUT_HANDLER_TEXT =
  'В очереди есть заявки, а менеджеров с правом «Брать заявки из очереди» нет. Пока очередь обрабатывает администратор.';

export const UNFINISHED_COUNT_ERROR = 'Не удалось получить число заявок. Подтверждение недоступно.';

export function rightsCountLabel(user: {
  role: string;
  rightsCount?: number;
}): string {
  if (user.role === 'Admin') return 'все права';
  if (user.role === 'Client') return 'не настраиваются';
  return `${user.rightsCount ?? 0} из 9`;
}

export interface AdminUser {
  id: string;
  firstName: string;
  lastName: string;
  email: string;
  phone: string | null;
  role: AdminRole | string;
  status: 'Active' | 'Blocked' | string;
  createdAt: string;
  lastLoginAt: string | null;
  blockedAt: string | null;
  blockReason: string | null;
  rights: string[];
  rightsCount: number;
  isSenior: boolean;
  hasNoRights: boolean;
}

export interface AdminUserList {
  items: AdminUser[];
  total: number;
  page: number;
  pageSize: number;
  queueWithoutHandler?: boolean | null;
}

export interface UserAdminAuditItem {
  id: string;
  action: 'RoleChanged' | 'Blocked' | 'Unblocked' | 'RightsChanged' | 'BookingsReturnedToQueue' | string;
  oldRole: string | null;
  newRole: string | null;
  reason: string | null;
  actorUserId: string;
  actorName: string;
  createdAt: string;
  grantedRights?: string[];
  revokedRights?: string[];
}

export interface UnfinishedBookingsCount {
  count: number;
}

export interface AdminUserDetails {
  user: AdminUser;
  audit: UserAdminAuditItem[];
}

export interface AdminUserMutation {
  user: AdminUser;
  message: string;
}

export interface AdminUserQuery {
  q?: string;
  role?: string;
  status?: string;
  page?: number;
  senior?: boolean;
}

export const BLOCKED_LOGIN_PREFIX = 'Доступ к аккаунту ограничен. Свяжитесь с поддержкой';
