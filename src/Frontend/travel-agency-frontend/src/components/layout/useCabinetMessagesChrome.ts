import { useLayoutEffect } from 'react';
import { useLocation } from 'react-router-dom';
import { useWideScreen } from '@/components/common/useWideScreen';
import { isMessagesPath } from '@/components/chat/messagesChrome';
import { useMessagesUiStore } from '@/components/chat/messagesUiStore';

function useMessagesViewportLock(active: boolean) {
  useLayoutEffect(() => {
    if (!active) return;
    const root = document.documentElement;
    const body = document.body;
    const previousRoot = root.style.overflow;
    const previousBody = body.style.overflow;
    root.style.overflow = 'hidden';
    body.style.overflow = 'hidden';

    const applyHeight = () => {
      const height = window.visualViewport?.height ?? window.innerHeight;
      root.style.setProperty('--app-height', `${Math.round(height)}px`);
    };
    applyHeight();
    window.visualViewport?.addEventListener('resize', applyHeight);
    window.visualViewport?.addEventListener('scroll', applyHeight);
    window.addEventListener('resize', applyHeight);
    return () => {
      root.style.overflow = previousRoot;
      body.style.overflow = previousBody;
      root.style.removeProperty('--app-height');
      window.visualViewport?.removeEventListener('resize', applyHeight);
      window.visualViewport?.removeEventListener('scroll', applyHeight);
      window.removeEventListener('resize', applyHeight);
    };
  }, [active]);
}

/** Оболочка кабинета на маршрутах «Сообщения»: без внешней прокрутки, на телефоне в диалоге без шапки сайта. */
export function useCabinetMessagesChrome() {
  const { pathname } = useLocation();
  const wide = useWideScreen();
  const phoneDialogOpen = useMessagesUiStore((state) => state.phoneDialogOpen);
  const messages = isMessagesPath(pathname);
  const hideSiteHeader = messages && !wide && phoneDialogOpen;
  useMessagesViewportLock(messages);
  return { messages, hideSiteHeader };
}
