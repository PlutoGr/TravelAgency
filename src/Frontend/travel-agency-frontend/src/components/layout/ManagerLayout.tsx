import { useLocation } from 'react-router-dom';
import { useAuthStore } from '@/store/authStore';
import Header from './Header';
import Sidebar from './Sidebar';
import { useUnreadStore } from '@/components/chat/unreadStore';
import { cabinetChrome, withMessageBadges, withShowcaseBadge } from './cabinetNav';
import { useShowcaseCounter } from '@/components/showcase/useShowcaseCounter';
import RoutedOutlet from './RoutedOutlet';
import { useCabinetMessagesChrome } from './useCabinetMessagesChrome';

export default function ManagerLayout() {
  const { pathname } = useLocation();
  const user = useAuthStore((s) => s.user);
  const role = user?.role;
  const unread = useUnreadStore();
  const { title, items, otherSections } = cabinetChrome(pathname, role, user?.rights);
  const showcaseCount = useShowcaseCounter();
  const navItems = withShowcaseBadge(withMessageBadges(items, role, unread), showcaseCount);
  const { messages, hideSiteHeader } = useCabinetMessagesChrome();

  return (
    <div
      className={
        messages
          ? 'fixed inset-x-0 top-[var(--app-offset-top,0px)] flex h-[var(--app-height,100dvh)] flex-col overflow-hidden lg:bg-cream'
          : 'flex min-h-screen flex-col lg:h-dvh lg:bg-cream'
      }
    >
      {!hideSiteHeader && <Header />}
      <div
        className={
          messages
            ? `flex min-h-0 flex-1 overflow-hidden ${hideSiteHeader ? '' : 'pt-16 lg:pt-20'}`
            : 'flex flex-1 pt-16 lg:min-h-0 lg:overflow-hidden lg:pt-20'
        }
      >
        {!hideSiteHeader && <Sidebar items={navItems} otherSections={otherSections} title={title} />}
        <main
          className={
            messages
              ? 'flex min-h-0 min-w-0 flex-1 flex-col overflow-hidden bg-white'
              : 'min-w-0 flex-1 overflow-y-auto bg-cream p-4 lg:min-h-0 lg:py-8 lg:pr-8 lg:pl-4'
          }
        >
          <RoutedOutlet />
        </main>
      </div>
    </div>
  );
}
