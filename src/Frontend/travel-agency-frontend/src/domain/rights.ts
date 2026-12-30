export const RIGHT = {
  othersClients: 'others-clients',
  foreignPhones: 'foreign-phones',
  takeQueue: 'take-queue',
  manageForeignBookings: 'manage-foreign-bookings',
  showcase: 'showcase',
  moderateReviews: 'moderate-reviews',
  manageManagerRights: 'manage-manager-rights',
  manageStaff: 'manage-staff',
  siteSettings: 'site-settings',
} as const;

export type ManagerRight = (typeof RIGHT)[keyof typeof RIGHT];

export const ALL_RIGHTS: readonly ManagerRight[] = [
  RIGHT.othersClients,
  RIGHT.foreignPhones,
  RIGHT.takeQueue,
  RIGHT.manageForeignBookings,
  RIGHT.showcase,
  RIGHT.moderateReviews,
  RIGHT.manageManagerRights,
  RIGHT.manageStaff,
  RIGHT.siteSettings,
];

/** Набор «Менеджер»: ни одного включённого права. */
export const MANAGER_SET: readonly ManagerRight[] = [];

/** Набор «Главный менеджер»: права 1, 2, 3, 4 и 7. */
export const SENIOR_MANAGER_SET: readonly ManagerRight[] = [
  RIGHT.othersClients,
  RIGHT.foreignPhones,
  RIGHT.takeQueue,
  RIGHT.manageForeignBookings,
  RIGHT.manageManagerRights,
];

/** Набор действующих менеджеров на момент выкладки: права 1, 3 и 4. */
export const EXISTING_MANAGERS: readonly ManagerRight[] = [
  RIGHT.othersClients,
  RIGHT.takeQueue,
  RIGHT.manageForeignBookings,
];

const KNOWN = new Set<string>(ALL_RIGHTS);

export function isManagerRight(code: string): code is ManagerRight {
  return KNOWN.has(code);
}

export function normalizeRights(codes: readonly string[] | null | undefined): ManagerRight[] {
  if (!codes) return [];
  const set = new Set<string>();
  for (const code of codes) {
    const trimmed = code.trim();
    if (trimmed) set.add(trimmed);
  }
  return ALL_RIGHTS.filter((code) => set.has(code));
}

export function snapshotForRole(
  role: string | null | undefined,
  stored: readonly string[] | null | undefined,
): ManagerRight[] {
  if (role === 'admin') return [...ALL_RIGHTS];
  if (role === 'manager') return normalizeRights(stored);
  return [];
}

export function hasRight(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
  code: ManagerRight,
): boolean {
  if (role === 'admin') return true;
  if (role !== 'manager') return false;
  return normalizeRights(rights).includes(code);
}

export function canOpenUsers(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): boolean {
  return role === 'admin' || hasRight(role, rights, RIGHT.manageStaff);
}

export function canOpenSiteSettings(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): boolean {
  return role === 'admin' || hasRight(role, rights, RIGHT.siteSettings);
}

export function canOpenAdminMessages(role: string | null | undefined): boolean {
  return role === 'admin';
}

export function canOpenAdminCabinet(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): boolean {
  return canOpenUsers(role, rights) || canOpenSiteSettings(role, rights);
}

export function canOpenManagers(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): boolean {
  return hasRight(role, rights, RIGHT.manageManagerRights);
}

export function canOpenShowcase(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): boolean {
  return hasRight(role, rights, RIGHT.showcase);
}

export function managerHasNoRights(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): boolean {
  return role === 'manager' && normalizeRights(rights).length === 0;
}

export const RIGHTS_GRANT_HINT = 'Права выдаёт администратор или главный менеджер.';

export const RIGHTS_TOTAL = ALL_RIGHTS.length;

export interface RightCopy {
  title: string;
  hint: string;
}

/** Подписи экрана: из эталона, в токен не входят. */
export const RIGHT_COPY: Record<ManagerRight, RightCopy> = {
  [RIGHT.othersClients]: {
    title: 'Клиенты других менеджеров',
    hint: 'Видеть чаты, карточки клиентов и заявки, которые ведут другие менеджеры, и отвечать этим клиентам.',
  },
  [RIGHT.foreignPhones]: {
    title: 'Телефоны чужих клиентов',
    hint: 'Видеть номер телефона клиента, даже если у этого менеджера нет его заявки.',
  },
  [RIGHT.takeQueue]: {
    title: 'Брать заявки из очереди',
    hint: 'Видеть заявки, у которых ещё нет менеджера, и брать такую заявку себе.',
  },
  [RIGHT.manageForeignBookings]: {
    title: 'Вести чужие заявки',
    hint: 'Менять статус, готовить предложения и передавать заявки, которые ведёт другой менеджер.',
  },
  [RIGHT.showcase]: {
    title: 'Витрина туров',
    hint: 'Редактировать вкладку «Витрина»: направления, которые показываются на главной странице сайта.',
  },
  [RIGHT.moderateReviews]: {
    title: 'Модерация отзывов',
    hint: 'Скрывать и удалять отзывы клиентов и разбирать жалобы на отзывы.',
  },
  [RIGHT.manageManagerRights]: {
    title: 'Управлять правами менеджеров',
    hint: 'Включать и выключать права обычных менеджеров. С этим правом менеджер становится главным. Выдать его может только администратор.',
  },
  [RIGHT.manageStaff]: {
    title: 'Управлять сотрудниками',
    hint: 'Назначать менеджеров, снимать с них роль и блокировать их учётные записи.',
  },
  [RIGHT.siteSettings]: {
    title: 'Настройки сайта',
    hint: 'Менять контакты, баннер и общие настройки сайта.',
  },
};

export const RIGHT_GROUPS: ReadonlyArray<{ title: string; codes: readonly ManagerRight[] }> = [
  { title: 'Клиенты и чаты', codes: [RIGHT.othersClients, RIGHT.foreignPhones] },
  { title: 'Заявки', codes: [RIGHT.takeQueue, RIGHT.manageForeignBookings] },
  { title: 'Сайт и отзывы', codes: [RIGHT.showcase, RIGHT.moderateReviews] },
  { title: 'Управление', codes: [RIGHT.manageManagerRights, RIGHT.manageStaff, RIGHT.siteSettings] },
];

export function rightTitle(code: string): string {
  return isManagerRight(code) ? RIGHT_COPY[code].title : code;
}

export function sameRights(
  left: readonly string[] | null | undefined,
  right: readonly string[] | null | undefined,
): boolean {
  const a = normalizeRights(left);
  const b = normalizeRights(right);
  return a.length === b.length && a.every((code, index) => code === b[index]);
}

export function rightsDifferFromSets(codes: readonly string[] | null | undefined): boolean {
  const current = normalizeRights(codes);
  if (current.length === 0) return false;
  return !sameRights(current, MANAGER_SET) && !sameRights(current, SENIOR_MANAGER_SET);
}

export function isSeniorManager(codes: readonly string[] | null | undefined): boolean {
  return normalizeRights(codes).includes(RIGHT.manageManagerRights);
}

export function canManageStaffRights(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): boolean {
  return role === 'admin' || hasRight(role, rights, RIGHT.manageStaff);
}

export function canEditTargetRights(
  actorRole: string | null | undefined,
  actorRights: readonly string[] | null | undefined,
  actorId: string,
  target: { id: string; role: string; rights?: readonly string[] | null },
): boolean {
  if (target.role !== 'Manager' && target.role !== 'manager') return false;
  if (actorRole === 'admin') return true;
  if (!hasRight(actorRole, actorRights, RIGHT.manageManagerRights)) return false;
  if (actorId.toLowerCase() === target.id.toLowerCase()) return false;
  return !isSeniorManager(target.rights);
}

export function rightsLockReason(
  actorRole: string | null | undefined,
  actorRights: readonly string[] | null | undefined,
  actorId: string,
  target: { id: string; role: string; rights?: readonly string[] | null },
): string | null {
  if (target.role !== 'Manager' && target.role !== 'manager') return null;
  if (actorRole === 'admin') return null;
  if (actorId.toLowerCase() === target.id.toLowerCase()) return 'Свои права менять нельзя.';
  if (isSeniorManager(target.rights)) return 'Права главного менеджера меняет только администратор.';
  if (!hasRight(actorRole, actorRights, RIGHT.manageManagerRights)) {
    return 'Переключатели прав открыты администратору и главному менеджеру.';
  }
  return null;
}

export function canToggleRight(
  actorRole: string | null | undefined,
  actorRights: readonly string[] | null | undefined,
  code: ManagerRight,
): boolean {
  if (actorRole === 'admin') return true;
  if (code === RIGHT.manageManagerRights) return false;
  return hasRight(actorRole, actorRights, code);
}

export function toggleRightReason(
  actorRole: string | null | undefined,
  actorRights: readonly string[] | null | undefined,
  code: ManagerRight,
): string | null {
  if (canToggleRight(actorRole, actorRights, code)) return null;
  if (code === RIGHT.manageManagerRights) return 'Только администратор';
  return 'Нет у вас';
}

export function canChangeTargetStaff(
  actorRole: string | null | undefined,
  actorRights: readonly string[] | null | undefined,
  actorId: string,
  target: { id: string; role: string; rights?: readonly string[] | null },
): boolean {
  if (!canManageStaffRights(actorRole, actorRights)) return false;
  if (actorRole === 'admin') return true;
  if (actorId.toLowerCase() === target.id.toLowerCase()) return false;
  if (target.role === 'Admin' || target.role === 'admin') return false;
  if ((target.role === 'Manager' || target.role === 'manager') && isSeniorManager(target.rights)) {
    return false;
  }
  return target.role === 'Client' || target.role === 'client' || target.role === 'Manager' || target.role === 'manager';
}

/** Право 8 блокирует менеджеров; клиента оно только назначает менеджером. */
export function canBlockTargetStaff(
  actorRole: string | null | undefined,
  actorRights: readonly string[] | null | undefined,
  actorId: string,
  target: { id: string; role: string; rights?: readonly string[] | null },
): boolean {
  if (!canChangeTargetStaff(actorRole, actorRights, actorId, target)) return false;
  if (actorRole === 'admin') return true;
  return target.role === 'Manager' || target.role === 'manager';
}

export function roleChangeReturnsBookings(currentRole: string, nextRole: string): boolean {
  return currentRole === 'Manager' && nextRole === 'Client';
}
