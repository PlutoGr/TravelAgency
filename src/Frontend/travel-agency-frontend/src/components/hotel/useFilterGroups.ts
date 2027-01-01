import { useCallback, useRef, useState } from 'react';

export function useFilterGroups<T extends string>(defaults: Record<T, boolean>) {
  const [open, setOpen] = useState(defaults);
  const autoUsed = useRef<Partial<Record<T, boolean>>>({});

  const ignoreToggle = useRef<T | null>(null);

  const toggle = useCallback((id: T) => {
    if (ignoreToggle.current === id) {
      ignoreToggle.current = null;
      return;
    }
    setOpen((current) => ({ ...current, [id]: !current[id] }));
  }, []);

  const autoOpen = useCallback((id: T) => {
    if (autoUsed.current[id]) return;
    autoUsed.current[id] = true;
    setOpen((current) => {
      if (current[id]) return current;
      ignoreToggle.current = id;
      window.setTimeout(() => {
        if (ignoreToggle.current === id) ignoreToggle.current = null;
      }, 0);
      return { ...current, [id]: true };
    });
  }, []);

  const reset = useCallback(() => {
    autoUsed.current = {};
    setOpen({ ...defaults });
  }, [defaults]);

  return { open, toggle, autoOpen, reset };
}
