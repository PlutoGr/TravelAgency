import { beforeEach, describe, expect, it, vi } from 'vitest';
import { screen } from '@testing-library/react';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { renderPage } from '@/test/render';
import DestinationsGrid from './DestinationsGrid';

vi.mock('@/api/supplyDictionaries', () => ({
  getSupplyDictionary: vi.fn(),
}));

describe('DestinationsGrid', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'IntersectionObserver',
      class {
        observe() {}
        unobserve() {}
        disconnect() {}
        takeRecords() {
          return [];
        }
      },
    );
    vi.mocked(getSupplyDictionary).mockReset();
  });

  it('shows Supplier countries with a sand placeholder and no invented photo', async () => {
    vi.mocked(getSupplyDictionary).mockResolvedValue([
      { id: '11111111-1111-4111-8111-111111111111', name: 'Турция', parentId: null },
    ]);
    renderPage(<DestinationsGrid />);

    const link = await screen.findByRole('link', { name: /Турция/ });
    expect(link).toHaveAttribute('href', '/tours?countryId=11111111-1111-4111-8111-111111111111');
    expect(screen.queryByRole('img')).not.toBeInTheDocument();
    expect(document.body.innerHTML).not.toContain('unsplash');
    expect(link.querySelector('div.bg-sand')).toBeTruthy();
  });
});
