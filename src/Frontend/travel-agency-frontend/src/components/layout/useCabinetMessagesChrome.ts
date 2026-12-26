import { useLayoutEffect } from 'react';
import { useLocation } from 'react-router-dom';
import { useWideScreen } from '@/components/common/useWideScreen';
import { usesMessagesChrome } from '@/components/chat/messagesChrome';
import { useMessagesUiStore } from '@/components/chat/messagesUiStore';
import { useAuthStore } from '@/store/authStore';

function useMessagesViewportLock(active: boolean) {
  useLayoutEffect(() => {
    if (!active) return;
    const root = document.documentElement;
    const body = document.body;
    const previousRoot = root.style.overflow;
    const previousBody = body.style.overflow;
    root.style.overflow = 'hidden';
    body.style.overflow = 'hidden';

    const applyViewport = () => {
      const viewport = window.visualViewport;
      // Масштаб щипком меняет visualViewport.height, но это не клавиатура: оболочку не пересчитывать.
      if (viewport && viewport.scale > 1.01) return;
      const height = viewport?.height ?? window.innerHeight;
      const offsetTop = viewport?.offsetTop ?? 0;
      root.style.setProperty('--app-height', `${Math.round(height)}px`);
      // Шапка сайта тоже fixed: смещение общее, иначе между шапкой и оболочкой появляется пустая полоса.
      root.style.setProperty('--app-offset-top', `${Math.round(offsetTop)}px`);
    };
    applyViewport();
    window.visualViewport?.addEventListener('resize', applyViewport);
    window.visualViewport?.addEventListener('scroll', applyViewport);
    window.addEventListener('resize', applyViewport);
    return () => {
      root.style.overflow = previousRoot;
      body.style.overflow = previousBody;
      root.style.removeProperty('--app-height');
      root.style.removeProperty('--app-offset-top');
      window.visualViewport?.removeEventListener('resize', applyViewport);
      window.visualViewport?.removeEventListener('scroll', applyViewport);
      window.removeEventListener('resize', applyViewport);
    };
  }, [active]);
}

/** Оболочка кабинета на маршрутах «Сообщения»: без внешней прокрутки, на телефоне в диалоге без шапки сайта. */
export function useCabinetMessagesChrome() {
  const { pathname } = useLocation();
  const role = useAuthStore((state) => state.user?.role);
  const wide = useWideScreen();
  const phoneDialogOpen = useMessagesUiStore((state) => state.phoneDialogOpen);
  const messages = usesMessagesChrome(pathname, role);
  const hideSiteHeader = messages && !wide && phoneDialogOpen;
  useMessagesViewportLock(messages);
  return { messages, hideSiteHeader };
}
