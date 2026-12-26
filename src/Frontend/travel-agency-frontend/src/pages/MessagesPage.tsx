import { Navigate, useLocation } from 'react-router-dom';
import MessagesSection from '@/components/chat/MessagesSection';
import { useAuthStore } from '@/store/authStore';

function staffMessagesPath(role: string): '/admin/messages' | '/manager/messages' | null {
  if (role === 'admin') return '/admin/messages';
  if (role === 'manager') return '/manager/messages';
  return null;
}

export default function MessagesPage() {
  const { pathname, search, hash } = useLocation();
  const role = useAuthStore((state) => state.user?.role);
  const inPersonalCabinet = pathname.startsWith('/dashboard');

  if (inPersonalCabinet) {
    // Роль ещё не известна: не уводить и не открывать клиентскую переписку.
    if (!role) return null;
    const target = staffMessagesPath(role);
    if (target) {
      return <Navigate to={{ pathname: target, search, hash }} replace />;
    }
  }

  const audience = inPersonalCabinet ? 'client' : 'staff';
  return (
    <div className="flex h-full min-h-0 flex-1 flex-col overflow-hidden">
      <MessagesSection audience={audience} />
    </div>
  );
}
