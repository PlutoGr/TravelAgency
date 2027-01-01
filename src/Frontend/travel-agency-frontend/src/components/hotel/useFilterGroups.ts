import { useCallback, useRef, useState } from 'react';

export function useFilterGroups<T extends string>(defaults: Record<T, boolean>) {
  const [open, setOpen] = useState(defaults);
  const autoUsed = useRef<Partial<Record<T, boolean>>>({});

  const toggle = useCallback((id: T) => {
    setOpen((current) => ({ ...current, [id]: !current[id] }));
  }, []);

  const autoOpen = useCallback((id: T) => {
    if (autoUsed.current[id]) return;
    autoUsed.current[id] = true;
    setOpen((current) => (current[id] ? current : { ...current, [id]: true }));
  }, []);

  const reset = useCallback(() => {
    autoUsed.current = {};
    setOpen({ ...defaults });
  }, [defaults]);

  return { open, toggle, autoOpen, reset };
}
