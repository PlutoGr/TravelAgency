import { useEffect } from 'react';

const NARROW = '(max-width: 767px)';
const LOCKED = 'width=device-width, initial-scale=1.0, maximum-scale=1, user-scalable=no';

let holders = 0;
let original: string | null = null;

function viewportMeta(): HTMLMetaElement | null {
  return document.querySelector('meta[name="viewport"]');
}

function applyLock() {
  const meta = viewportMeta();
  if (!meta) return;
  if (original == null) {
    original = meta.getAttribute('content') ?? 'width=device-width, initial-scale=1.0';
  }
  meta.setAttribute('content', LOCKED);
}

function releaseLock() {
  if (holders > 0) return;
  const meta = viewportMeta();
  if (meta && original != null) meta.setAttribute('content', original);
  original = null;
}

function isNarrow(): boolean {
  if (typeof window.matchMedia === 'function') return window.matchMedia(NARROW).matches;
  return window.innerWidth < 768;
}

/** Пока открыт чат на узком экране, страница не масштабируется. Исходный viewport возвращается при уходе. */
export function useChatViewportLock(enabled = true) {
  useEffect(() => {
    if (!enabled || typeof window === 'undefined') return;
    let held = false;
    const media = typeof window.matchMedia === 'function' ? window.matchMedia(NARROW) : null;

    const hold = () => {
      if (held) return;
      held = true;
      holders += 1;
      applyLock();
    };
    const drop = () => {
      if (!held) return;
      held = false;
      holders = Math.max(0, holders - 1);
      releaseLock();
    };
    const sync = () => {
      if (isNarrow()) hold();
      else drop();
    };

    sync();
    media?.addEventListener('change', sync);
    window.addEventListener('resize', sync);
    return () => {
      media?.removeEventListener('change', sync);
      window.removeEventListener('resize', sync);
      drop();
    };
  }, [enabled]);
}
