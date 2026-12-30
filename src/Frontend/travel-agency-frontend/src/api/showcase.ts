import { apiClient } from './client';

export interface ShowcaseDirection {
  id: string;
  sourceId: string | null;
  countryId: string;
  departureCityId: string;
  resortId: string | null;
  departureFrom: string;
  departureTo: string;
  enabled: boolean;
  validUntil: string | null;
  position: number;
  origin: string;
  note: string | null;
  state: string;
  stateLabel: string;
  lastUpdatedAt: string | null;
  hotelsWithPrice: number;
  requestsUsedToday: number;
  backgroundShare: number;
  waiting: boolean;
}

export interface ShowcaseBudget {
  sourceId: string;
  dailyLimit: number;
  backgroundLimit: number;
  backgroundUsed: number;
  backgroundRemaining: number;
}

export interface ShowcaseDirectionList {
  items: ShowcaseDirection[];
  budgets: ShowcaseBudget[];
}

export interface ShowcaseSuggestion {
  id: string;
  kind: string;
  directionId: string | null;
  sourceId: string | null;
  countryId: string;
  departureCityId: string;
  resortId: string | null;
  departureFrom: string | null;
  departureTo: string | null;
  reason: string;
  estimatedRequestsPerDay: number;
  state: string;
  provider: string;
  createdAt: string;
}

export interface ShowcaseLogItem {
  id: string;
  directionId: string | null;
  at: string;
  actorId: string | null;
  actorRole: string;
  action: string;
  details: string;
}

export interface ShowcaseLogPage {
  items: ShowcaseLogItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface CreateShowcaseDirectionBody {
  countryId: string;
  departureCityId: string;
  sourceId: string | null;
  resortId?: string | null;
  departureFrom?: string;
  departureTo?: string;
  validUntil?: string | null;
  note?: string | null;
  enabled?: boolean;
}

export interface UpdateShowcaseDirectionBody {
  resortId: string | null;
  departureFrom: string;
  departureTo: string;
  validUntil: string | null;
  note: string | null;
  enabled: boolean;
}

const BASE = '/supply/staff/showcase';

export async function listShowcaseDirections(): Promise<ShowcaseDirectionList> {
  const { data } = await apiClient.get<ShowcaseDirectionList>(`${BASE}/directions`);
  return data;
}

export async function createShowcaseDirection(body: CreateShowcaseDirectionBody): Promise<ShowcaseDirection> {
  const { data } = await apiClient.post<ShowcaseDirection>(`${BASE}/directions`, body);
  return data;
}

export async function updateShowcaseDirection(
  id: string,
  body: UpdateShowcaseDirectionBody,
): Promise<ShowcaseDirection> {
  const { data } = await apiClient.put<ShowcaseDirection>(`${BASE}/directions/${id}`, body);
  return data;
}

export async function reorderShowcaseDirections(ids: string[]): Promise<ShowcaseDirectionList> {
  const { data } = await apiClient.put<ShowcaseDirectionList>(`${BASE}/directions/order`, { ids });
  return data;
}

export async function enableShowcaseDirection(id: string): Promise<ShowcaseDirection> {
  const { data } = await apiClient.post<ShowcaseDirection>(`${BASE}/directions/${id}/enable`);
  return data;
}

export async function disableShowcaseDirection(id: string): Promise<ShowcaseDirection> {
  const { data } = await apiClient.post<ShowcaseDirection>(`${BASE}/directions/${id}/disable`);
  return data;
}

export async function listShowcaseSuggestions(state = 'new'): Promise<ShowcaseSuggestion[]> {
  const { data } = await apiClient.get<ShowcaseSuggestion[]>(`${BASE}/suggestions`, { params: { state } });
  return data;
}

export async function acceptShowcaseSuggestion(id: string): Promise<ShowcaseSuggestion> {
  const { data } = await apiClient.post<ShowcaseSuggestion>(`${BASE}/suggestions/${id}/accept`);
  return data;
}

export async function rejectShowcaseSuggestion(id: string): Promise<ShowcaseSuggestion> {
  const { data } = await apiClient.post<ShowcaseSuggestion>(`${BASE}/suggestions/${id}/reject`);
  return data;
}

export async function listShowcaseLog(page = 1, pageSize = 20): Promise<ShowcaseLogPage> {
  const { data } = await apiClient.get<ShowcaseLogPage>(`${BASE}/log`, { params: { page, pageSize } });
  return data;
}

function responseOf(error: unknown): { status?: number; data?: unknown } | null {
  if (!error || typeof error !== 'object' || !('response' in error)) return null;
  const response = (error as { response?: { status?: number; data?: unknown } }).response;
  return response ?? null;
}

export function showcaseErrorStatus(error: unknown): number {
  return responseOf(error)?.status ?? 0;
}

export function showcaseErrorMessage(error: unknown, fallback: string): string {
  const data = responseOf(error)?.data;
  if (!data || typeof data !== 'object') return fallback;
  const detail = 'detail' in data && typeof data.detail === 'string' ? data.detail.trim() : '';
  if (detail && detail !== 'One or more validation errors occurred.') return detail;
  const errors = 'errors' in data ? data.errors : undefined;
  if (errors && typeof errors === 'object') {
    for (const value of Object.values(errors as Record<string, unknown>)) {
      const text = Array.isArray(value) ? String(value[0] ?? '') : String(value ?? '');
      if (text.trim()) return text.trim();
    }
  }
  return fallback;
}
