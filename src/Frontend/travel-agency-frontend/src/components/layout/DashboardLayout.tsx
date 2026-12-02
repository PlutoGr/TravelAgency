import Header from './Header';
import Sidebar from './Sidebar';
import { CLIENT_CABINET_NAV } from './cabinetNav';
import RoutedOutlet from './RoutedOutlet';

export default function DashboardLayout() {
  return (
    <div className="flex min-h-screen flex-col">
      <Header />
      <div className="flex flex-1 pt-16 lg:pt-20">
        <Sidebar items={CLIENT_CABINET_NAV} title="Личный кабинет" />
        <main className="flex-1 overflow-y-auto bg-cream p-4 lg:p-8">
          <RoutedOutlet />
        </main>
      </div>
    </div>
  );
}
