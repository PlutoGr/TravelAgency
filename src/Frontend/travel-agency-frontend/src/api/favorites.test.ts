import { beforeEach, describe, expect, it, vi } from 'vitest';
import { getFavorites } from './favorites';

const { mockApiClient } = vi.hoisted(() => ({
  mockApiClient: {
    get: vi.fn(),
  },
}));

vi.mock('./client', () => ({
  apiClient: mockApiClient,
}));

describe('getFavorites', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('keeps favorite order and marks a missing hotel as unavailable', async () => {
    mockApiClient.get.mockImplementation((url: string) => {
      if (url === '/favorites') {
        return Promise.resolve({
          data: [
            { id: 'f1', userId: 'u', hotelId: 'hotel-published', tourId: null, addedAt: '2026-01-01' },
            { id: 'f2', userId: 'u', hotelId: 'hotel-gone', tourId: null, addedAt: '2026-01-02' },
          ],
        });
      }
      if (url === '/supply/hotels/hotel-published') {
        return Promise.resolve({
          data: {
            hotelId: 'hotel-published',
            name: 'Пхукет Резорт',
            country: 'Таиланд',
            resort: 'Пхукет',
            stars: 5,
            weeks: [],
          },
        });
      }
      return Promise.reject({ response: { status: 404 } });
    });

    const result = await getFavorites();

    expect(mockApiClient.get).toHaveBeenCalledWith('/favorites');
    expect(result.map((hotel) => hotel.hotelId)).toEqual(['hotel-published', 'hotel-gone']);
    expect(result[0]?.name).toBe('Пхукет Резорт');
    expect(result[1]?.missing).toBe(true);
    expect(result[1]?.name).toBe('Отель недоступен');
  });

  it('keeps loaded hotels when one card fails with a non-404 error', async () => {
    mockApiClient.get.mockImplementation((url: string) => {
      if (url === '/favorites') {
        return Promise.resolve({
          data: [
            { id: 'f1', userId: 'u', hotelId: 'hotel-published', tourId: null, addedAt: '2026-01-01' },
            { id: 'f2', userId: 'u', hotelId: 'hotel-broken', tourId: null, addedAt: '2026-01-02' },
          ],
        });
      }
      if (url === '/supply/hotels/hotel-published') {
        return Promise.resolve({
          data: {
            hotelId: 'hotel-published',
            name: 'Пхукет Резорт',
            country: 'Таиланд',
            resort: 'Пхукет',
            stars: 5,
            weeks: [],
          },
        });
      }
      return Promise.reject({ response: { status: 500 } });
    });

    const result = await getFavorites();
    expect(result).toHaveLength(2);
    expect(result[0]?.name).toBe('Пхукет Резорт');
    expect(result[1]?.missing).toBe(true);
  });
});
