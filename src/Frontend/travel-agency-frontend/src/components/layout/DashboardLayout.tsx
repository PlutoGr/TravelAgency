import { useLocation } from 'react-router-dom';
import { useAuthStore } from '@/store/authStore';
import Header from './Header';
import Sidebar from './Sidebar';
import { useUnreadStore } from '@/components/chat/unreadStore';
import { cabinetChrome, withMessageBadges } from './cabinetNav';
import RoutedOutlet from './RoutedOutlet';

export default function DashboardLayout() {
  const { pathname } = useLocation();
  const user = useAuthStore((s) => s.user);
  const role = user?.role;
  const unread = useUnreadStore();
  const { title, items, otherSections } = cabinetChrome(pathname, role, user?.rights);
  const navItems = withMessageBadges(items, role, unread);

  return (
    <div className="flex min-h-screen flex-col lg:h-dvh lg:bg-cream">
      <Header />
      <div className="flex flex-1 pt-16 lg:min-h-0 lg:overflow-hidden lg:pt-20">
        <Sidebar items={navItems} otherSections={otherSections} title={title} />
        <main className="min-w-0 flex-1 overflow-y-auto bg-cream p-4 lg:min-h-0 lg:py-8 lg:pr-8 lg:pl-4">
          <RoutedOutlet />
        </main>
      </div>
    </div>
  );
}
