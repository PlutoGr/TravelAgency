import { useEffect } from 'react';
import { ensureChatConnected, getUnread, subscribeChat } from '@/api/chat';
import { useUnreadStore } from './unreadStore';

export function useChatUnread(role: string | null | undefined): void {
  const setSnapshot = useUnreadStore((state) => state.setSnapshot);

  useEffect(() => {
    if (!role) return;
    let cancelled = false;
    const load = () => {
      void getUnread()
        .then((snapshot) => {
          if (!cancelled) setSnapshot(snapshot);
        })
        .catch(() => {});
    };
    load();
    void ensureChatConnected().catch(() => {});
    const unsubscribe = subscribeChat({
      onMessage: () => load(),
      onRead: () => load(),
      onConversation: () => load(),
    });
    return () => {
      cancelled = true;
      unsubscribe();
    };
  }, [role, setSnapshot]);
}
