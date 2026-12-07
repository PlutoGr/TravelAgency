import { useLocation } from 'react-router-dom';
import { useAuthStore } from '@/store/authStore';
import Header from './Header';
import Sidebar from './Sidebar';
import { cabinetChrome } from './cabinetNav';
import RoutedOutlet from './RoutedOutlet';

export default function DashboardLayout() {
  const { pathname } = useLocation();
  const role = useAuthStore((s) => s.user?.role);
  const { title, items, otherSections } = cabinetChrome(pathname, role);

  return (
    <div className="flex min-h-screen flex-col">
      <Header />
      <div className="flex flex-1 pt-16 lg:pt-20">
        <Sidebar items={items} otherSections={otherSections} title={title} />
        <main className="flex-1 overflow-y-auto bg-cream p-4 lg:p-8">
          <RoutedOutlet />
        </main>
      </div>
    </div>
  );
}
