/** Маршруты раздела «Сообщения» в трёх кабинетах. */
export function isMessagesPath(pathname: string): boolean {
  return pathname === '/dashboard/messages' || pathname === '/manager/messages' || pathname === '/admin/messages';
}
