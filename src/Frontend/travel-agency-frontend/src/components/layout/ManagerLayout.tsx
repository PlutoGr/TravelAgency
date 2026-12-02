import { hasAtLeastRole } from '@/domain/roles';
import { useAuthStore } from '@/store/authStore';
import Header from './Header';
import Sidebar from './Sidebar';
import { ADMIN_SECTION_NAV, MANAGER_CABINET_NAV } from './cabinetNav';
import RoutedOutlet from './RoutedOutlet';

export default function ManagerLayout() {
  const role = useAuthStore((s) => s.user?.role);
  const items = hasAtLeastRole(role, 'admin')
    ? [...MANAGER_CABINET_NAV, ADMIN_SECTION_NAV]
    : MANAGER_CABINET_NAV;

  return (
    <div className="flex min-h-screen flex-col">
      <Header />
      <div className="flex flex-1 pt-16 lg:pt-20">
        <Sidebar items={items} title="Панель менеджера" />
        <main className="flex-1 overflow-y-auto bg-cream p-4 lg:p-8">
          <RoutedOutlet />
        </main>
      </div>
    </div>
  );
}
