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

export function managerHasNoRights(
  role: string | null | undefined,
  rights: readonly string[] | null | undefined,
): boolean {
  return role === 'manager' && normalizeRights(rights).length === 0;
}

export const RIGHTS_GRANT_HINT = 'Права выдаёт администратор или главный менеджер.';
