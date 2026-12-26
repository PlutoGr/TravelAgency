import { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { format, parseISO } from 'date-fns';
import { ru } from 'date-fns/locale';
import { PageTransition } from '@/components/common';
import RightsEditor from '@/components/admin/RightsEditor';
import { UserMarks } from '@/components/admin/UserMarks';
import { getAdminUser } from '@/api/adminUsers';
import {
  roleLabel,
  userDisplayName,
  type AdminUser,
  type UserAdminAuditItem,
} from '@/domain/adminUsers';
import { rightTitle } from '@/domain/rights';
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
  if (item.action === 'Blocked') return `Блокировка. Причина: ${item.reason ?? ''}`;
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

export default function ManagerTeamCardPage() {
  const { userId = '' } = useParams();
  const actor = useAuthStore((state) => state.user);
  const [user, setUser] = useState<AdminUser | null>(null);
  const [audit, setAudit] = useState<UserAdminAuditItem[]>([]);
  const [loadError, setLoadError] = useState<string | null>(null);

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

  const name = user ? userDisplayName(user) : '';
  const actorIsAdmin = actor?.role === 'admin';
  const showAudit =
    user !== null &&
    (actorIsAdmin || (!user.isSenior && user.id.toLowerCase() !== (actor?.id ?? '').toLowerCase()));

  return (
    <PageTransition>
      <Link to="/manager/managers" className="text-sm font-medium text-primary hover:underline">
        К списку менеджеров
      </Link>
      <h1 className="mt-3 font-heading text-2xl font-bold text-dark sm:text-3xl">
        {user ? name : 'Карточка менеджера'}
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

      {user && user.role === 'Manager' && (
        <div className="mt-6 max-w-3xl space-y-6">
          <RightsEditor
            key={`${user.id}:${(user.rights ?? []).join(',')}`}
            user={user}
            actorId={actor?.id ?? ''}
            actorRole={actor?.role}
            actorRights={actor?.rights}
            showPresets={false}
            onSaved={(saved) => {
              setUser(saved);
              void getAdminUser(saved.id).then((details) => {
                setUser(details.user);
                setAudit(details.audit);
              });
            }}
          />

          {showAudit && (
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
          )}
        </div>
      )}
    </PageTransition>
  );
}
