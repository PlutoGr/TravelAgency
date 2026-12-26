import { canOpenAdminMessages } from '@/domain/rights';

/** Полновысотный хром только когда на маршруте действительно открывается переписка, а не «Нет доступа». */
export function usesMessagesChrome(pathname: string, role: string | undefined): boolean {
  if (pathname === '/dashboard/messages') return true;
  if (pathname === '/manager/messages') return role === 'manager' || role === 'admin';
  if (pathname === '/admin/messages') return canOpenAdminMessages(role);
  return false;
}
