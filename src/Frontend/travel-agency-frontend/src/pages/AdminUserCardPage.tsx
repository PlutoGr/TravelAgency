import { useEffect, useRef, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { format, parseISO } from 'date-fns';
import { ru } from 'date-fns/locale';
import toast from 'react-hot-toast';
import { PageTransition } from '@/components/common';
import RightsEditor from '@/components/admin/RightsEditor';
import { UserMarks } from '@/components/admin/UserMarks';
import { Button, Modal } from '@/components/ui';
import {
  adminUserErrorMessage,
  blockAdminUser,
  changeAdminUserRole,
  getAdminUser,
  getUnfinishedBookings,
  unblockAdminUser,
} from '@/api/adminUsers';
import {
  ROLE_OPTIONS,
  UNFINISHED_COUNT_ERROR,
  blockConfirm,
  roleChangeConfirm,
  roleLabel,
  statusLabel,
  userDisplayName,
  type AdminUser,
  type UserAdminAuditItem,
} from '@/domain/adminUsers';
import {
  canBlockTargetStaff,
  canChangeTargetStaff,
  canManageStaffRights,
  rightTitle,
  roleChangeReturnsBookings,
} from '@/domain/rights';
import { useAuthStore } from '@/store/authStore';

function formatStamp(value: string | null): string {
  if (!value) return 'нет данных';
  const date = parseISO(value);
  if (Number.isNaN(date.getTime())) return 'нет данных';
  return format(date, 'd MMM yyyy, HH:mm', { locale: ru });
}

function auditText(item: UserAdminAuditItem): string {
  if (item.action === 'RoleChanged') {
    return `Роль: ${roleLabel(item.oldRole ?? '')} → ${roleLabel(item.newRole ?? '')}`;
  }
  if (item.action === 'Blocked') {
    return `Блокировка. Причина: ${item.reason ?? ''}`;
  }
  if (item.action === 'Unblocked') return 'Разблокировка';
  if (item.action === 'RightsChanged') {
    const granted = (item.grantedRights ?? []).map((code) => `«${rightTitle(code)}»`);
    const revoked = (item.revokedRights ?? []).map((code) => `«${rightTitle(code)}»`);
    const parts: string[] = [];
    if (granted.length) parts.push(`включено ${granted.join(', ')}`);
    if (revoked.length) parts.push(`выключено ${revoked.join(', ')}`);
    return parts.length ? `Права: ${parts.join('; ')}` : 'Права изменены';
  }
  if (item.action === 'BookingsReturnedToQueue') {
    return item.reason ? item.reason[0].toUpperCase() + item.reason.slice(1) : 'Возвращено в очередь';
  }
  return item.action;
}

export default function AdminUserCardPage() {
  const { userId = '' } = useParams();
  const actor = useAuthStore((state) => state.user);
  const currentUserId = actor?.id ?? '';
  const [user, setUser] = useState<AdminUser | null>(null);
  const [audit, setAudit] = useState<UserAdminAuditItem[]>([]);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [pendingRole, setPendingRole] = useState<string | null>(null);
  const [blockOpen, setBlockOpen] = useState(false);
  const [unblockOpen, setUnblockOpen] = useState(false);
  const [reason, setReason] = useState('');
  const [reasonError, setReasonError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [unfinished, setUnfinished] = useState<number | null>(null);
  const [unfinishedError, setUnfinishedError] = useState(false);
  const [unfinishedLoading, setUnfinishedLoading] = useState(false);
  const unfinishedRequest = useRef(0);

  useEffect(() => {
    let cancelled = false;
    getAdminUser(userId)
      .then((details) => {
        if (cancelled) return;
        setLoadError(null);
        setUser(details.user);
        setAudit(details.audit);
      })
      .catch(() => {
        if (!cancelled) setLoadError('Не удалось загрузить карточку');
      });
    return () => {
      cancelled = true;
    };
  }, [userId]);

  const isSelf = user !== null && currentUserId.toLowerCase() === user.id.toLowerCase();
  const name = user ? userDisplayName(user) : '';
  const canStaff = user
    ? canChangeTargetStaff(actor?.role, actor?.rights, currentUserId, user)
    : false;
  const canBlock = user
    ? canBlockTargetStaff(actor?.role, actor?.rights, currentUserId, user)
    : false;
  const showStaff = canManageStaffRights(actor?.role, actor?.rights);

  async function loadUnfinished(target: AdminUser) {
    const requestId = ++unfinishedRequest.current;
    if (target.role !== 'Manager') {
      setUnfinished(null);
      setUnfinishedError(false);
      setUnfinishedLoading(false);
      return;
    }
    setUnfinishedLoading(true);
    setUnfinishedError(false);
    setUnfinished(null);
    try {
      const result = await getUnfinishedBookings(target.id);
      if (requestId !== unfinishedRequest.current) return;
      setUnfinished(result.count);
      setUnfinishedError(false);
    } catch {
      if (requestId !== unfinishedRequest.current) return;
      setUnfinishedError(true);
    } finally {
      if (requestId === unfinishedRequest.current) setUnfinishedLoading(false);
    }
  }

  async function refreshCard(id: string) {
    const details = await getAdminUser(id);
    setUser(details.user);
    setAudit(details.audit);
  }

  async function confirmRole() {
    if (!user || !pendingRole) return;
    if (
      roleChangeReturnsBookings(user.role, pendingRole) &&
      (unfinishedLoading || unfinishedError || unfinished === null)
    ) {
      return;
    }
    setSaving(true);
    try {
      const saved = await changeAdminUserRole(user.id, pendingRole);
      setUser(saved.user);
      setPendingRole(null);
      toast.success(saved.message);
      await refreshCard(user.id);
    } catch (error) {
      toast.error(adminUserErrorMessage(error, 'Не удалось изменить роль'));
    } finally {
      setSaving(false);
    }
  }

  async function confirmBlock() {
    if (!user) return;
    if (user.role === 'Manager' && (unfinishedLoading || unfinishedError || unfinished === null)) return;
    const trimmed = reason.trim();
    if (!trimmed) {
      setReasonError('Укажите причину блокировки');
      return;
    }
    if (trimmed.length > 500) {
      setReasonError('Причина не длиннее 500 символов');
      return;
    }
    setSaving(true);
    try {
      const saved = await blockAdminUser(user.id, trimmed);
      setUser(saved.user);
      setBlockOpen(false);
      setReason('');
      setReasonError(null);
      toast.success(saved.message);
      await refreshCard(user.id);
    } catch (error) {
      toast.error(adminUserErrorMessage(error, 'Не удалось заблокировать пользователя'));
    } finally {
      setSaving(false);
    }
  }

  async function confirmUnblock() {
    if (!user) return;
    setSaving(true);
    try {
      const saved = await unblockAdminUser(user.id);
      setUser(saved.user);
      setUnblockOpen(false);
      toast.success(saved.message);
      await refreshCard(user.id);
    } catch (error) {
      toast.error(adminUserErrorMessage(error, 'Не удалось разблокировать пользователя'));
    } finally {
      setSaving(false);
    }
  }

  const roleConfirmBlocked =
    Boolean(user && pendingRole && roleChangeReturnsBookings(user.role, pendingRole)) &&
    (unfinishedLoading || unfinishedError || unfinished === null);
  const blockConfirmBlocked =
    user?.role === 'Manager' && (unfinishedLoading || unfinishedError || unfinished === null);

  return (
    <PageTransition>
      <Link to="/admin/users" className="text-sm font-medium text-primary hover:underline">
        К списку пользователей
      </Link>
      <h1 className="mt-3 font-heading text-2xl font-bold text-dark sm:text-3xl">
        {user ? name : 'Карточка пользователя'}
      </h1>
      {user && (
        <div className="mt-2">
          <UserMarks role={user.role} isSenior={user.isSenior} hasNoRights={user.hasNoRights} />
        </div>
      )}
      {loadError && (
        <p role="alert" className="mt-4 text-sm text-red-500">
          {loadError}
        </p>
      )}

      {user && (
        <div className="mt-6 max-w-3xl space-y-6">
          <section className="rounded-[16px] border border-sand bg-white p-5 sm:p-6">
            <dl className="grid gap-3 text-sm sm:grid-cols-2">
              <div>
                <dt className="text-warm-gray">Email</dt>
                <dd>{user.email}</dd>
              </div>
              <div>
                <dt className="text-warm-gray">Телефон</dt>
                <dd>{user.phone || 'нет данных'}</dd>
              </div>
              <div>
                <dt className="text-warm-gray">Статус</dt>
                <dd>{statusLabel(user.status)}</dd>
              </div>
              <div>
                <dt className="text-warm-gray">Последний вход</dt>
                <dd>{formatStamp(user.lastLoginAt)}</dd>
              </div>
              <div>
                <dt className="text-warm-gray">Регистрация</dt>
                <dd>{formatStamp(user.createdAt)}</dd>
              </div>
              {user.status === 'Blocked' && (
                <>
                  <div>
                    <dt className="text-warm-gray">Дата блокировки</dt>
                    <dd>{formatStamp(user.blockedAt)}</dd>
                  </div>
                  <div className="sm:col-span-2">
                    <dt className="text-warm-gray">Причина</dt>
                    <dd>{user.blockReason}</dd>
                  </div>
                </>
              )}
            </dl>

            {showStaff && (
              <>
                <label className="mt-6 block text-sm font-medium text-dark" htmlFor="user-role">
                  Роль
                </label>
                <select
                  id="user-role"
                  className="mt-1 w-full max-w-xs rounded-xl border border-sand bg-white px-3 py-2 text-sm"
                  value={pendingRole ?? user.role}
                  disabled={!canStaff}
                  onChange={(event) => {
                    const next = event.target.value;
                    if (next === user.role) {
                      setPendingRole(null);
                      return;
                    }
                    setPendingRole(next);
                    if (roleChangeReturnsBookings(user.role, next)) void loadUnfinished(user);
                    else {
                      unfinishedRequest.current += 1;
                      setUnfinished(null);
                      setUnfinishedError(false);
                      setUnfinishedLoading(false);
                    }
                  }}
                >
                  {ROLE_OPTIONS.filter((option) => actor?.role === 'admin' || option.value !== 'Admin').map(
                    (option) => (
                      <option key={option.value} value={option.value}>
                        {option.label}
                      </option>
                    ),
                  )}
                </select>

                <div className="mt-4 flex flex-wrap gap-2">
                  {user.status === 'Blocked' ? (
                    <Button
                      type="button"
                      variant="secondary"
                      disabled={!canBlock}
                      onClick={() => setUnblockOpen(true)}
                    >
                      Разблокировать
                    </Button>
                  ) : (
                    <Button
                      type="button"
                      variant="danger"
                      disabled={isSelf || !canBlock}
                      onClick={() => {
                        setBlockOpen(true);
                        void loadUnfinished(user);
                      }}
                    >
                      Заблокировать
                    </Button>
                  )}
                </div>
              </>
            )}
          </section>

          {user.role === 'Admin' && (
            <section className="rounded-[16px] border border-sand bg-white p-5 sm:p-6">
              <h2 className="font-heading text-lg font-semibold text-dark">Права</h2>
              <p className="mt-3 text-sm text-dark">
                У администратора есть все права. Они не настраиваются и их нельзя отнять. Роль администратора
                меняет только администратор, и сайт всегда остаётся хотя бы с одним активным администратором.
              </p>
            </section>
          )}

          {user.role === 'Client' && (
            <section className="rounded-[16px] border border-sand bg-white p-5 sm:p-6">
              <h2 className="font-heading text-lg font-semibold text-dark">Права менеджера</h2>
              <p className="mt-3 text-sm text-warm-gray">
                Права настраиваются у менеджеров. Чтобы выдать права, сначала назначьте роль «Менеджер».
              </p>
            </section>
          )}

          {user.role === 'Manager' && (
            <RightsEditor
              key={`${user.id}:${(user.rights ?? []).join(',')}`}
              user={user}
              actorId={currentUserId}
              actorRole={actor?.role}
              actorRights={actor?.rights}
              showPresets={actor?.role === 'admin'}
              onSaved={(saved) => {
                setUser(saved);
                void refreshCard(saved.id);
              }}
            />
          )}

          <section className="rounded-[16px] border border-sand bg-white p-5 sm:p-6">
            <h2 className="font-heading text-lg font-semibold text-dark">Журнал</h2>
            {audit.length === 0 ? (
              <p className="mt-3 text-sm text-warm-gray">Записей пока нет</p>
            ) : (
              <ul className="mt-3 space-y-3 text-sm">
                {audit.map((item) => (
                  <li key={item.id} className="border-b border-sand pb-3 last:border-0">
                    <p>{auditText(item)}</p>
                    <p className="text-warm-gray">
                      {item.actorName}, {formatStamp(item.createdAt)}
                    </p>
                  </li>
                ))}
              </ul>
            )}
          </section>
        </div>
      )}

      <Modal
        isOpen={pendingRole !== null}
        onClose={() => setPendingRole(null)}
        title="Смена роли"
        size="sm"
      >
        <p>
          {user && pendingRole
            ? roleChangeConfirm(name, pendingRole, user.role, unfinished)
            : ''}
        </p>
        {user?.role === 'Manager' && unfinishedLoading && (
          <p className="mt-2 text-sm text-warm-gray">Считаем незавершённые заявки…</p>
        )}
        {unfinishedError && (
          <p role="alert" className="mt-2 text-sm text-red-500">
            {UNFINISHED_COUNT_ERROR}
          </p>
        )}
        <div className="mt-4 flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={() => setPendingRole(null)}>
            Отмена
          </Button>
          <Button
            type="button"
            isLoading={saving}
            disabled={roleConfirmBlocked}
            onClick={() => void confirmRole()}
          >
            Подтвердить
          </Button>
        </div>
      </Modal>

      <Modal isOpen={blockOpen} onClose={() => setBlockOpen(false)} title="Блокировка" size="sm">
        <p>{user ? blockConfirm(name, user.role, unfinished) : ''}</p>
        {user?.role === 'Manager' && unfinishedLoading && (
          <p className="mt-2 text-sm text-warm-gray">Считаем незавершённые заявки…</p>
        )}
        {unfinishedError && (
          <p role="alert" className="mt-2 text-sm text-red-500">
            {UNFINISHED_COUNT_ERROR}
          </p>
        )}
        <label className="mt-4 block text-sm font-medium text-dark" htmlFor="block-reason">
          Причина
        </label>
        <textarea
          id="block-reason"
          className="mt-1 w-full rounded-xl border border-sand px-3 py-2 text-sm"
          maxLength={500}
          rows={4}
          value={reason}
          onChange={(event) => {
            setReason(event.target.value);
            setReasonError(null);
          }}
        />
        {reasonError && (
          <p role="alert" className="mt-2 text-sm text-red-500">
            {reasonError}
          </p>
        )}
        <div className="mt-4 flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={() => setBlockOpen(false)}>
            Отмена
          </Button>
          <Button
            type="button"
            variant="danger"
            isLoading={saving}
            disabled={blockConfirmBlocked}
            onClick={() => void confirmBlock()}
          >
            Подтвердить
          </Button>
        </div>
      </Modal>

      <Modal isOpen={unblockOpen} onClose={() => setUnblockOpen(false)} title="Разблокировка" size="sm">
        <p>Разблокировать {name}? Старые сессии не восстановятся.</p>
        <div className="mt-4 flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={() => setUnblockOpen(false)}>
            Отмена
          </Button>
          <Button type="button" isLoading={saving} onClick={() => void confirmUnblock()}>
            Подтвердить
          </Button>
        </div>
      </Modal>
    </PageTransition>
  );
}
