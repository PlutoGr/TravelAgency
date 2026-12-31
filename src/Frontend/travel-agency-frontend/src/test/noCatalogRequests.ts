import { expect, vi } from 'vitest';
import { apiClient } from '@/api/client';

/** Проверяет, что экран не отправил запрос на прежние адреса Catalog. */
export function expectNoCatalogRequests(): void {
  const urls = [
    ...vi.mocked(apiClient.get).mock.calls,
    ...vi.mocked(apiClient.post).mock.calls,
    ...vi.mocked(apiClient.put).mock.calls,
    ...vi.mocked(apiClient.patch).mock.calls,
    ...vi.mocked(apiClient.delete).mock.calls,
  ].map(([url]) => String(url));

  expect(urls.filter((url) => url.includes('/catalog/'))).toEqual([]);
}

export function watchApiClient(): void {
  vi.spyOn(apiClient, 'get');
  vi.spyOn(apiClient, 'post');
  vi.spyOn(apiClient, 'put');
  vi.spyOn(apiClient, 'patch');
  vi.spyOn(apiClient, 'delete');
}
