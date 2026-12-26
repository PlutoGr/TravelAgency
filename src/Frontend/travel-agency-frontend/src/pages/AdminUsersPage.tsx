import { useEffect, useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { format, parseISO } from 'date-fns';
import { ru } from 'date-fns/locale';
import { PageTransition } from '@/components/common';
import { UserMarks } from '@/components/admin/UserMarks';
import { Button, Input, Skeleton } from '@/components/ui';
import { getAdminUsers } from '@/api/adminUsers';
import {
  EMPTY_USERS_TEXT,
  QUEUE_WITHOUT_HANDLER_TEXT,
  ROLE_OPTIONS,
  STATUS_OPTIONS,
  rightsCountLabel,
  statusLabel,
  userDisplayName,
  type AdminUser,
} from '@/domain/adminUsers';
import { useAuthStore } from '@/store/authStore';

function formatStamp(value: string | null): string {
  if (!value) return 'нет данных';
  const date = parseISO(value);
  if (Number.isNaN(date.getTime())) return 'нет данных';
  return format(date, 'd MMM yyyy, HH:mm', { locale: ru });
}

export default function AdminUsersPage() {
  const role = useAuthStore((state) => state.user?.role);
  const [q, setQ] = useState('');
  const [roleFilter, setRoleFilter] = useState('');
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [applied, setApplied] = useState({ q: '', role: '', status: '', page: 1 });
  const [items, setItems] = useState<AdminUser[]>([]);
  const [total, setTotal] = useState(0);
  const [pageSize, setPageSize] = useState(20);
  const [queueHint, setQueueHint] = useState(false);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reload, setReload] = useState(0);

  useEffect(() => {
    let cancelled = false;
    const senior = applied.role === 'senior';
    getAdminUsers({
      q: applied.q || undefined,
      role: senior ? 'Manager' : applied.role || undefined,
      status: applied.status || undefined,
      page: applied.page,
      senior: senior || undefined,
    })
      .then((result) => {
        if (cancelled) return;
        setLoadError(null);
        setItems(result.items);
        setTotal(result.total);
        setPageSize(result.pageSize);
        setQueueHint(role === 'admin' && result.queueWithoutHandler === true);
      })
      .catch(() => {
        if (!cancelled) setLoadError('Не удалось загрузить пользователей');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [applied, reload, role]);

  const pages = Math.max(1, Math.ceil(total / pageSize));

  function search(event?: FormEvent) {
    event?.preventDefault();
    setPage(1);
    setLoading(true);
    setLoadError(null);
    setApplied({ q: q.trim(), role: roleFilter, status, page: 1 });
  }

  function resetFilters() {
    setQ('');
    setRoleFilter('');
    setStatus('');
    setPage(1);
    setLoading(true);
    setLoadError(null);
    setApplied({ q: '', role: '', status: '', page: 1 });
  }

  function goTo(nextPage: number) {
    setPage(nextPage);
    setLoading(true);
    setLoadError(null);
    setApplied((current) => ({ ...current, page: nextPage }));
  }

  return (
    <PageTransition>
      <h1 className="font-heading text-2xl font-bold text-dark sm:text-3xl">Пользователи</h1>
      <p className="mt-3 max-w-2xl text-sm text-warm-gray">
        Роли, права менеджеров и блокировка. У новых менеджеров прав нет, пока их не выдаст администратор
        или главный менеджер.
      </p>

      {queueHint && (
        <p role="status" className="mt-4 rounded-[16px] border border-sand bg-white px-4 py-3 text-sm text-dark">
          {QUEUE_WITHOUT_HANDLER_TEXT}
        </p>
      )}

      <form onSubmit={search} className="mt-6 grid gap-3 rounded-[16px] border border-sand bg-white p-4 sm:grid-cols-4">
        <Input label="Поиск" value={q} onChange={(event) => setQ(event.target.value)} placeholder="Имя, email или телефон" />
        <label className="block text-sm font-medium text-dark">
          Роль
          <select
            aria-label="Фильтр по роли"
            className="mt-1 w-full rounded-xl border border-sand bg-white px-3 py-2 text-sm"
            value={roleFilter}
            onChange={(event) => setRoleFilter(event.target.value)}
          >
            <option value="">Все роли</option>
            {ROLE_OPTIONS.map((option) => (
              <option key={option.value} value={option.value}>
                {option.label}
              </option>
            ))}
            <option value="senior">Главный менеджер</option>
          </select>
        </label>
        <label className="block text-sm font-medium text-dark">
          Статус
          <select
            aria-label="Фильтр по статусу"
            className="mt-1 w-full rounded-xl border border-sand bg-white px-3 py-2 text-sm"
            value={status}
            onChange={(event) => setStatus(event.target.value)}
          >
            {STATUS_OPTIONS.map((option) => (
              <option key={option.value || 'all'} value={option.value}>
                {option.label}
              </option>
            ))}
          </select>
        </label>
        <div className="flex items-end gap-2">
          <Button type="submit" size="sm">
            Найти
          </Button>
          <Button type="button" size="sm" variant="ghost" onClick={resetFilters}>
            Сбросить
          </Button>
        </div>
      </form>

      {loadError && (
        <div className="mt-4">
          <p role="alert" className="text-sm text-red-500">
            {loadError}
          </p>
          <Button
            type="button"
            size="sm"
            variant="secondary"
            className="mt-2"
            onClick={() => {
              setLoading(true);
              setLoadError(null);
              setReload((n) => n + 1);
            }}
          >
            Повторить
          </Button>
        </div>
      )}

      {loading && (
        <div className="mt-6 space-y-3" aria-hidden="true">
          <Skeleton className="h-12 w-full" />
          <Skeleton className="h-12 w-full" />
          <Skeleton className="h-12 w-full" />
        </div>
      )}

      {!loading && !loadError && items.length === 0 && (
        <p className="mt-6 text-sm text-warm-gray">{EMPTY_USERS_TEXT}</p>
      )}

      {!loading && !loadError && items.length > 0 && (
        <div className="mt-6 overflow-x-auto rounded-[16px] border border-sand bg-white">
          <table className="min-w-full text-left text-sm">
            <thead className="border-b border-sand text-warm-gray">
              <tr>
                <th className="px-4 py-3 font-medium">Имя</th>
                <th className="hidden px-4 py-3 font-medium sm:table-cell">Email</th>
                <th className="px-4 py-3 font-medium">Роль</th>
                <th className="px-4 py-3 font-medium">Права менеджера</th>
                <th className="px-4 py-3 font-medium">Статус</th>
                <th className="hidden px-4 py-3 font-medium lg:table-cell">Регистрация</th>
                <th className="hidden px-4 py-3 font-medium lg:table-cell">Последний вход</th>
              </tr>
            </thead>
            <tbody>
              {items.map((user) => (
                <tr key={user.id} className="border-b border-sand last:border-0">
                  <td className="px-4 py-3">
                    <Link className="font-medium text-primary hover:underline" to={`/admin/users/${user.id}`}>
                      {userDisplayName(user)}
                    </Link>
                  </td>
                  <td className="hidden px-4 py-3 sm:table-cell">{user.email}</td>
                  <td className="px-4 py-3">
                    <UserMarks role={user.role} isSenior={user.isSenior} hasNoRights={user.hasNoRights} />
                  </td>
                  <td className="px-4 py-3">{rightsCountLabel(user)}</td>
                  <td className="px-4 py-3">{statusLabel(user.status)}</td>
                  <td className="hidden px-4 py-3 lg:table-cell">{formatStamp(user.createdAt)}</td>
                  <td className="hidden px-4 py-3 lg:table-cell">{formatStamp(user.lastLoginAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <p className="mt-3 text-sm text-warm-gray">
        Главный менеджер: менеджер с правом «Управлять правами менеджеров». Отдельной роли нет.
      </p>

      {total > pageSize && (
        <div className="mt-4 flex items-center gap-3 text-sm">
          <Button type="button" size="sm" variant="secondary" disabled={page <= 1} onClick={() => goTo(page - 1)}>
            Назад
          </Button>
          <span>
            Страница {page} из {pages}
          </span>
          <Button type="button" size="sm" variant="secondary" disabled={page >= pages} onClick={() => goTo(page + 1)}>
            Далее
          </Button>
        </div>
      )}
    </PageTransition>
  );
}
