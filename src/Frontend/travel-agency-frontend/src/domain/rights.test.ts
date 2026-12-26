import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import {
  ALL_RIGHTS,
  EXISTING_MANAGERS,
  MANAGER_SET,
  RIGHT,
  SENIOR_MANAGER_SET,
  canOpenAdminCabinet,
  canOpenAdminMessages,
  canOpenSiteSettings,
  canOpenUsers,
  hasRight,
  normalizeRights,
  snapshotForRole,
} from './rights';

const managerRightsCs = readFileSync(
  resolve(
    dirname(fileURLToPath(import.meta.url)),
    '../../../../Shared/TravelAgency.Shared.Contracts/Authorization/ManagerRights.cs',
  ),
  'utf8',
);

function csharpConst(name: string): string {
  const match = managerRightsCs.match(new RegExp(`public const string ${name} = "([^"]+)";`));
  if (!match) throw new Error(`В ManagerRights нет константы ${name}`);
  return match[1];
}

const CONST_BY_NAME: Record<string, string> = {
  OthersClients: 'OthersClients',
  ForeignPhones: 'ForeignPhones',
  TakeQueue: 'TakeQueue',
  ManageForeignBookings: 'ManageForeignBookings',
  Showcase: 'Showcase',
  ModerateReviews: 'ModerateReviews',
  ManageManagerRights: 'ManageManagerRights',
  ManageStaff: 'ManageStaff',
  SiteSettings: 'SiteSettings',
};

function csharpList(name: string): string[] {
  const block = managerRightsCs.match(
    new RegExp(`IReadOnlyList<string> ${name} =\\s*\\[([\\s\\S]*?)\\];`),
  );
  if (!block) throw new Error(`В ManagerRights нет набора ${name}`);
  return [...block[1].matchAll(/\b([A-Z][A-Za-z]+)\b/g)]
    .map((item) => item[1])
    .filter((ident) => ident in CONST_BY_NAME)
    .map((ident) => csharpConst(ident));
}

describe('словарь прав совпадает с ManagerRights', () => {
  it('держит те же девять кодов и те же наборы', () => {
    expect(RIGHT.othersClients).toBe(csharpConst('OthersClients'));
    expect(RIGHT.foreignPhones).toBe(csharpConst('ForeignPhones'));
    expect(RIGHT.takeQueue).toBe(csharpConst('TakeQueue'));
    expect(RIGHT.manageForeignBookings).toBe(csharpConst('ManageForeignBookings'));
    expect(RIGHT.showcase).toBe(csharpConst('Showcase'));
    expect(RIGHT.moderateReviews).toBe(csharpConst('ModerateReviews'));
    expect(RIGHT.manageManagerRights).toBe(csharpConst('ManageManagerRights'));
    expect(RIGHT.manageStaff).toBe(csharpConst('ManageStaff'));
    expect(RIGHT.siteSettings).toBe(csharpConst('SiteSettings'));
    expect(ALL_RIGHTS).toEqual([
      RIGHT.othersClients,
      RIGHT.foreignPhones,
      RIGHT.takeQueue,
      RIGHT.manageForeignBookings,
      RIGHT.showcase,
      RIGHT.moderateReviews,
      RIGHT.manageManagerRights,
      RIGHT.manageStaff,
      RIGHT.siteSettings,
    ]);
    expect(MANAGER_SET).toEqual([]);
    expect(SENIOR_MANAGER_SET).toEqual([
      RIGHT.othersClients,
      RIGHT.foreignPhones,
      RIGHT.takeQueue,
      RIGHT.manageForeignBookings,
      RIGHT.manageManagerRights,
    ]);
    expect(EXISTING_MANAGERS).toEqual([
      RIGHT.othersClients,
      RIGHT.takeQueue,
      RIGHT.manageForeignBookings,
    ]);
    expect(csharpList('All')).toEqual([...ALL_RIGHTS]);
    expect(csharpList('SeniorManager')).toEqual([...SENIOR_MANAGER_SET]);
    expect(csharpList('ExistingManagers')).toEqual([...EXISTING_MANAGERS]);
  });
});

describe('снимок прав', () => {
  it('администратор проходит любое право, клиент не получает кодов, менеджер держит только известные', () => {
    expect(snapshotForRole('admin', [RIGHT.showcase])).toEqual([...ALL_RIGHTS]);
    expect(snapshotForRole('client', ALL_RIGHTS)).toEqual([]);
    expect(snapshotForRole('manager', [RIGHT.takeQueue, 'unknown', RIGHT.othersClients])).toEqual([
      RIGHT.othersClients,
      RIGHT.takeQueue,
    ]);
    expect(snapshotForRole('manager', null)).toEqual([]);
    expect(hasRight('admin', [], RIGHT.siteSettings)).toBe(true);
    expect(hasRight('manager', [RIGHT.manageStaff], RIGHT.manageStaff)).toBe(true);
    expect(hasRight('manager', [], RIGHT.manageStaff)).toBe(false);
    expect(hasRight('client', ALL_RIGHTS, RIGHT.takeQueue)).toBe(false);
    expect(normalizeRights([' site-settings ', 'unknown', RIGHT.takeQueue])).toEqual([
      RIGHT.takeQueue,
      RIGHT.siteSettings,
    ]);
  });

  it('кабинет администрирования открывается администратору и менеджеру с правом 8 или 9', () => {
    expect(canOpenAdminCabinet('admin', [])).toBe(true);
    expect(canOpenAdminCabinet('manager', [RIGHT.manageStaff])).toBe(true);
    expect(canOpenAdminCabinet('manager', [RIGHT.siteSettings])).toBe(true);
    expect(canOpenAdminCabinet('manager', [RIGHT.manageManagerRights])).toBe(false);
    expect(canOpenAdminCabinet('manager', [])).toBe(false);
    expect(canOpenUsers('manager', [RIGHT.manageStaff])).toBe(true);
    expect(canOpenUsers('manager', [RIGHT.manageManagerRights])).toBe(false);
    expect(canOpenSiteSettings('manager', [RIGHT.siteSettings])).toBe(true);
    expect(canOpenAdminMessages('admin')).toBe(true);
    expect(canOpenAdminMessages('manager')).toBe(false);
  });
});
