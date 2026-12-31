import { apiClient } from './client';

export type SupplyDictionaryKind = 'countries' | 'departure-cities' | 'resorts' | 'meals';

export interface SupplyDictionaryItem {
  id: string;
  name: string;
  parentId: string | null;
}

export async function getSupplyDictionary(kind: SupplyDictionaryKind): Promise<SupplyDictionaryItem[]> {
  const { data } = await apiClient.get<SupplyDictionaryItem[]>(`/supply/dictionaries/${kind}`);
  return data;
}
