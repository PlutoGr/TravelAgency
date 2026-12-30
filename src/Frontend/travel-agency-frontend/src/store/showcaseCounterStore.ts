import { create } from 'zustand';
import { listShowcaseSuggestions } from '@/api/showcase';
import { canOpenShowcase } from '@/domain/rights';

type ShowcaseCounterState = {
  count: number;
  refresh: (role: string | undefined, rights: readonly string[] | undefined) => Promise<void>;
  reset: () => void;
};

let refreshGeneration = 0;

export const useShowcaseCounterStore = create<ShowcaseCounterState>((set) => ({
  count: 0,
  reset: () => {
    refreshGeneration += 1;
    set({ count: 0 });
  },
  refresh: async (role, rights) => {
    if (!canOpenShowcase(role, rights)) {
      refreshGeneration += 1;
      set({ count: 0 });
      return;
    }
    const generation = ++refreshGeneration;
    try {
      const items = await listShowcaseSuggestions('new');
      if (generation !== refreshGeneration) return;
      set({ count: items.length });
    } catch {
      if (generation !== refreshGeneration) return;
      set({ count: 0 });
    }
  },
}));
