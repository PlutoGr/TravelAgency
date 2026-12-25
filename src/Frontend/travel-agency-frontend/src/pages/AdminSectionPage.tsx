import { Link } from 'react-router-dom';
import { PageTransition } from '@/components/common';
import { canOpenAdminMessages, canOpenSiteSettings, canOpenUsers } from '@/domain/rights';
import { useAuthStore } from '@/store/authStore';

const SUBSECTIONS = [
  { to: '/admin/users', label: 'Пользователи' },
  { to: '/admin/messages', label: 'Сообщения' },
  { to: '/admin/settings', label: 'Настройки сайта' },
] as const;

export default function AdminSectionPage() {
  const user = useAuthStore((state) => state.user);
  const items = SUBSECTIONS.filter((item) => {
    if (item.to === '/admin/users') return canOpenUsers(user?.role, user?.rights);
    if (item.to === '/admin/settings') return canOpenSiteSettings(user?.role, user?.rights);
    return canOpenAdminMessages(user?.role);
  });

  return (
    <PageTransition>
      <h1 className="font-heading text-2xl font-bold text-dark sm:text-3xl">
        Администрирование
      </h1>
      <nav className="mt-8 flex max-w-xl flex-col gap-3" aria-label="Подразделы администрирования">
        {items.map((item) => (
          <Link
            key={item.to}
            to={item.to}
            className="rounded-[16px] border border-sand bg-white px-5 py-4 font-medium text-dark transition-colors hover:border-primary hover:text-primary"
          >
            {item.label}
          </Link>
        ))}
      </nav>
    </PageTransition>
  );
}
