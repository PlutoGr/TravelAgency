import { Outlet } from 'react-router-dom';
import { useAuthStore } from '@/store/authStore';
import NoAccessPage from '@/pages/NoAccessPage';

interface RightsRouteProps {
  allow: (role: string | undefined, rights: readonly string[] | undefined) => boolean;
  section?: string;
}

/** Право решает пункт. Без права внутри того же кабинета показывается «Нет доступа». */
export default function RightsRoute({ allow, section }: RightsRouteProps) {
  const user = useAuthStore((state) => state.user);
  if (!allow(user?.role, user?.rights)) {
    return <NoAccessPage section={section} />;
  }
  return <Outlet />;
}
