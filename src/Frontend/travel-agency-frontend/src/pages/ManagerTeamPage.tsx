import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { PageTransition } from '@/components/common';
import { UserMarks } from '@/components/admin/UserMarks';
import { Button, Skeleton } from '@/components/ui';
import { getAdminUsers } from '@/api/adminUsers';
import { rightsCountLabel, userDisplayName, type AdminUser } from '@/domain/adminUsers';
import { useAuthStore } from '@/store/authStore';

export default function ManagerTeamPage() {
  const currentUserId = useAuthStore((state) => state.user?.id ?? '');
  const [items, setItems] = useState<AdminUser[]>([]);
  const [page, setPage] = useState(1);
  const [total, setTotal] = useState(0);
  const [pageSize, setPageSize] = useState(20);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reload, setReload] = useState(0);

  useEffect(() => {
    let cancelled = false;
    getAdminUsers({ page, role: 'Manager' })
      .then((result) => {
        if (cancelled) return;
        setLoadError(null);
        setItems(result.items);
        setTotal(result.total);
        setPageSize(result.pageSize);
      })
      .catch(() => {
        if (!cancelled) setLoadError('Не удалось загрузить менеджеров');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [page, reload]);

  const pages = Math.max(1, Math.ceil(total / pageSize));

  return (
    <PageTransition>
      <h1 className="font-heading text-2xl font-bold text-dark sm:text-3xl">Менеджеры</h1>
      <p className="mt-3 max-w-2xl text-sm text-warm-gray">
        Раздел виден менеджерам с правом «Управлять правами менеджеров». Здесь включаются и выключаются
        права обычных менеджеров, только те, что есть у вас самих.
      </p>
      <p className="mt-4 rounded-[16px] border border-sand bg-white px-4 py-3 text-sm text-dark">
        Главных менеджеров и администратора меняет только администратор. Свои права менять нельзя.
      </p>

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
        </div>
      )}

      {!loading && !loadError && items.length === 0 && (
        <p className="mt-6 text-sm text-warm-gray">Менеджеры не найдены.</p>
      )}

      {!loading && !loadError && items.length > 0 && (
        <div className="mt-6 overflow-x-auto rounded-[16px] border border-sand bg-white">
          <table className="min-w-full text-left text-sm">
            <thead className="border-b border-sand text-warm-gray">
              <tr>
                <th className="px-4 py-3 font-medium">Имя</th>
                <th className="px-4 py-3 font-medium">Роль</th>
                <th className="px-4 py-3 font-medium">Права</th>
                <th className="px-4 py-3 font-medium" />
              </tr>
            </thead>
            <tbody>
              {items.map((user) => {
                const self = user.id.toLowerCase() === currentUserId.toLowerCase();
                const locked = self || user.isSenior;
                return (
                  <tr key={user.id} className="border-b border-sand last:border-0">
                    <td className="px-4 py-3">
                      <Link className="font-medium text-primary hover:underline" to={`/manager/managers/${user.id}`}>
                        {userDisplayName(user)}
                        {self ? ' (вы)' : ''}
                      </Link>
                    </td>
                    <td className="px-4 py-3">
                      <UserMarks role={user.role} isSenior={user.isSenior} hasNoRights={user.hasNoRights} />
                    </td>
                    <td className="px-4 py-3">{rightsCountLabel(user)}</td>
                    <td className="px-4 py-3">
                      {locked ? (
                        <span className="text-warm-gray">
                          {self ? 'Свои права менять нельзя' : 'Только администратор'}
                        </span>
                      ) : (
                        <Link
                          className="font-medium text-primary hover:underline"
                          to={`/manager/managers/${user.id}`}
                        >
                          Права
                        </Link>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {total > pageSize && (
        <div className="mt-4 flex items-center gap-3 text-sm">
          <Button
            type="button"
            size="sm"
            variant="secondary"
            disabled={page <= 1}
            onClick={() => {
              setLoading(true);
              setPage(page - 1);
            }}
          >
            Назад
          </Button>
          <span>
            Страница {page} из {pages}
          </span>
          <Button
            type="button"
            size="sm"
            variant="secondary"
            disabled={page >= pages}
            onClick={() => {
              setLoading(true);
              setPage(page + 1);
            }}
          >
            Далее
          </Button>
        </div>
      )}
    </PageTransition>
  );
}
