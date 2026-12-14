import { NavLink } from 'react-router-dom';
import { motion } from 'framer-motion';
import clsx from 'clsx';
import { useAuthStore } from '@/store/authStore';
import { Avatar } from '@/components/ui';
import type { LucideIcon } from 'lucide-react';

export interface SidebarItem {
  icon: LucideIcon;
  label: string;
  path: string;
  badge?: number;
}

interface SidebarProps {
  items: SidebarItem[];
  title: string;
  otherSections?: SidebarItem[];
}

const CABINET_ROOTS = new Set(['/dashboard', '/manager', '/admin']);

export default function Sidebar({ items, title, otherSections = [] }: SidebarProps) {
  const user = useAuthStore((s) => s.user);
  const fullName = user ? `${user.firstName} ${user.lastName}` : '';
  const layoutId = `sidebar-active-${title}`;

  return (
    <aside className="hidden w-64 shrink-0 bg-white p-4 lg:my-4 lg:ml-4 lg:flex lg:min-h-0 lg:flex-col lg:overflow-y-auto lg:overscroll-y-contain lg:rounded-[16px] lg:shadow-card">
      <h2 className="mb-6 px-3 font-heading text-lg font-semibold text-dark">{title}</h2>

      {user && (
        <div className="mb-6 flex items-center gap-3 px-3">
          <Avatar name={fullName} src={user.avatar} size="md" />
          <div className="min-w-0">
            <p className="truncate text-sm font-semibold text-dark">{fullName}</p>
            <p className="truncate text-xs text-warm-gray">{user.email}</p>
          </div>
        </div>
      )}

      <nav aria-label={title} className="flex flex-col gap-1">
        {items.map((item) => (
          <CabinetLink key={item.path} item={item} layoutId={layoutId} />
        ))}
      </nav>

      {otherSections.length > 0 && (
        <div className="mt-6 border-t border-sand pt-4">
          <p className="mb-2 px-3 text-xs font-medium text-warm-gray">Другие разделы</p>
          <nav aria-label="Другие разделы" className="flex flex-col gap-1">
            {otherSections.map((item) => (
              <CabinetLink key={item.path} item={item} layoutId={layoutId} />
            ))}
          </nav>
        </div>
      )}
    </aside>
  );
}

function CabinetLink({ item, layoutId }: { item: SidebarItem; layoutId: string }) {
  const { icon: Icon, label, path, badge = 0 } = item;

  return (
    <NavLink
      to={path}
      end={CABINET_ROOTS.has(path)}
      className={({ isActive }) =>
        clsx(
          'relative flex items-center gap-3 rounded-xl px-3 py-2.5 text-sm font-medium transition-colors',
          isActive
            ? 'bg-primary/5 text-primary'
            : 'text-dark/60 hover:bg-sand hover:text-dark',
        )
      }
    >
      {({ isActive }) => (
        <>
          {isActive && (
            <motion.div
              layoutId={layoutId}
              className="absolute left-0 top-1/2 h-6 w-1 -translate-y-1/2 rounded-r-full bg-primary"
              transition={{ type: 'spring', stiffness: 400, damping: 30 }}
            />
          )}
          <Icon size={18} />
          <span className="min-w-0 flex-1 truncate">{label}</span>
          {badge > 0 && (
            <span className="ml-auto inline-flex min-w-5 items-center justify-center rounded-full bg-terracotta px-1.5 text-[11px] font-semibold text-white" aria-hidden>
              {badge > 99 ? '99+' : badge}
            </span>
          )}
        </>
      )}
    </NavLink>
  );
}
