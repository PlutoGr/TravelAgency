import { create } from 'zustand';
import type { UnreadSnapshot } from '@/api/chatModel';

type UnreadState = {
  clientCount: number;
  mine: number;
  all: number;
  total: number;
  setSnapshot: (snapshot: UnreadSnapshot) => void;
};

export const useUnreadStore = create<UnreadState>((set) => ({
  clientCount: 0,
  mine: 0,
  all: 0,
  total: 0,
  setSnapshot: (snapshot) =>
    set(
      snapshot.kind === 'client'
        ? { clientCount: snapshot.count, mine: 0, all: 0, total: snapshot.count }
        : { clientCount: 0, mine: snapshot.mine, all: snapshot.all, total: snapshot.total },
    ),
}));
