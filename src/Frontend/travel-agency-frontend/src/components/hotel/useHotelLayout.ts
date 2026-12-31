import { useEffect, useState } from 'react';

function readMatch(query: string, fallback: boolean): boolean {
  if (typeof window === 'undefined') return fallback;
  if (typeof window.matchMedia === 'function') return window.matchMedia(query).matches;
  return fallback;
}

function useMedia(query: string, fallback: () => boolean): boolean {
  const [matches, setMatches] = useState(() => readMatch(query, fallback()));

  useEffect(() => {
    if (typeof window.matchMedia !== 'function') {
      const onResize = () => setMatches(fallback());
      window.addEventListener('resize', onResize);
      return () => window.removeEventListener('resize', onResize);
    }
    const media = window.matchMedia(query);
    const onChange = () => setMatches(media.matches);
    onChange();
    media.addEventListener('change', onChange);
    return () => media.removeEventListener('change', onChange);
  }, [query]);

  return matches;
}

export function usePhoneLayout(): boolean {
  return useMedia('(max-width: 767px)', () => window.innerWidth < 768);
}

export function useDesktopBar(): boolean {
  return useMedia('(min-width: 1024px)', () => window.innerWidth >= 1024);
}
