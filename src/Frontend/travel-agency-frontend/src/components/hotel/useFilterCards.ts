import { useCallback, useState } from 'react';

export function useFilterCards<T extends string>(order: readonly T[]) {
  const [openId, setOpenId] = useState<T | null>(null);

  const toggle = useCallback((id: T) => {
    setOpenId((current) => (current === id ? null : id));
  }, []);

  const open = useCallback((id: T) => {
    setOpenId(id);
  }, []);

  const close = useCallback(() => {
    setOpenId(null);
  }, []);

  const next = useCallback(() => {
    setOpenId((current) => {
      if (!current) return null;
      const index = order.indexOf(current);
      if (index < 0 || index >= order.length - 1) return null;
      return order[index + 1] ?? null;
    });
  }, [order]);

  const reset = useCallback(() => {
    setOpenId(null);
  }, []);

  return { openId, toggle, open, close, next, reset };
}
