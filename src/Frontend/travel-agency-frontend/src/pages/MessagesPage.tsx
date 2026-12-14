import { useLocation } from 'react-router-dom';
import MessagesSection from '@/components/chat/MessagesSection';

export default function MessagesPage() {
  const { pathname } = useLocation();
  const audience = pathname.startsWith('/dashboard') ? 'client' : 'staff';
  return <MessagesSection audience={audience} />;
}
