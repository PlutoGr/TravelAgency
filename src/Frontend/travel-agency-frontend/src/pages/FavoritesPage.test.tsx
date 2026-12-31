import { beforeEach, describe, expect, it, vi } from 'vitest';
import { screen } from '@testing-library/react';
import FavoritesPage from './FavoritesPage';
import { getFavorites } from '@/api/favorites';
import { useFavoritesStore } from '@/store/favoritesStore';
import { renderPage } from '@/test/render';

vi.mock('@/api/favorites', () => ({
  getFavorites: vi.fn(),
  addFavorite: vi.fn(),
  removeFavorite: vi.fn(),
}));

describe('FavoritesPage', () => {
  beforeEach(() => {
    useFavoritesStore.setState({
      favoriteIds: [],
      favoriteHotels: [],
      isLoading: false,
      error: null,
      count: 0,
    });
    vi.mocked(getFavorites).mockReset();
  });

  it('keeps a missing hotel with a fallback card', async () => {
    vi.mocked(getFavorites).mockResolvedValue([
      {
        hotelId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
        name: 'Отель недоступен',
        country: '',
        resort: '',
        stars: null,
        missing: true,
      },
    ]);

    renderPage(<FavoritesPage />);

    expect(await screen.findByRole('heading', { name: 'Отель недоступен' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Убрать из избранного' })).toBeInTheDocument();
  });

  it('shows an error when favorites cannot be loaded', async () => {
    vi.mocked(getFavorites).mockRejectedValue(new Error('network'));

    renderPage(<FavoritesPage />);

    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось загрузить избранное');
  });
});
