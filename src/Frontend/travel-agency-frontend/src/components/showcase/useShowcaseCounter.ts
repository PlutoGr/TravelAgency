import { useEffect } from 'react';
import { useAuthStore } from '@/store/authStore';
import { useShowcaseCounterStore } from '@/store/showcaseCounterStore';
import { canOpenShowcase } from '@/domain/rights';

/** Счётчик новых предложений витрины. Без права запрос не уходит. */
export function useShowcaseCounter(): number {
  const user = useAuthStore((state) => state.user);
  const count = useShowcaseCounterStore((state) => state.count);
  const refresh = useShowcaseCounterStore((state) => state.refresh);
  const reset = useShowcaseCounterStore((state) => state.reset);

  useEffect(() => {
    if (!canOpenShowcase(user?.role, user?.rights)) {
      reset();
      return;
    }
    void refresh(user?.role, user?.rights);
  }, [user?.role, user?.rights, user?.id, refresh, reset]);

  return canOpenShowcase(user?.role, user?.rights) ? count : 0;
}
