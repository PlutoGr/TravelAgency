import { create } from 'zustand';
import type { RegisterRequest, User } from '@/types';
import * as authApi from '@/api/auth';
import { disconnectChat } from '@/api/chat';
import { discardComposerDrafts } from '@/store/composerDraft';
import { clearSessionSignal, markSessionPresent } from '@/api/sessionSignal';

type AuthState = {
  user: User | null;
  isAuthenticated: boolean;
  isLoading: boolean;
  login: (email: string, password: string) => Promise<void>;
  register: (data: RegisterRequest) => Promise<void>;
  logout: () => Promise<void>;
  setUser: (user: User) => void;
  checkAuth: () => void;
  markSessionExpired: () => void;
};

// Latest login, register, or logout. checkAuth remembers the value at
// start and writes its result only while the value is unchanged, so a
// page-load auth/me that answers after login cannot clear the session.
let authGeneration = 0;
// Поколение последнего выхода. Успешный вход после него сессию не возвращает.
let signedOutGeneration = 0;

function bumpAuthGeneration(): number {
  authGeneration += 1;
  return authGeneration;
}

function noteSignedOut(): number {
  signedOutGeneration = bumpAuthGeneration();
  return authGeneration;
}

function acceptSignIn(
  generation: number,
  signedOutAtStart: number,
  user: User,
  set: (partial: Partial<AuthState>) => void,
  get: () => AuthState,
): void {
  if (signedOutGeneration !== signedOutAtStart) return;
  if (generation !== authGeneration && get().isAuthenticated) return;
  // Карта черновиков чистится сразу. Удаление файлов не держит вход.
  void discardComposerDrafts();
  set({ user, isAuthenticated: true });
}

export const useAuthStore = create<AuthState>((set, get) => ({
  user: null,
  isAuthenticated: false,
  // True until the first auth/me check finishes. A direct load or F5 of
  // /dashboard/* must not treat "user still null" as a guest: checkAuth()
  // runs in an effect, after the first render of ProtectedRoute.
  isLoading: true,

  login: async (email, password) => {
    const signedOutAtStart = signedOutGeneration;
    const generation = bumpAuthGeneration();
    set({ isLoading: true });
    try {
      const { user } = await authApi.login({ email, password });
      acceptSignIn(generation, signedOutAtStart, user, set, get);
    } finally {
      if (generation !== authGeneration) return;
      set({ isLoading: false });
    }
  },

  register: async (data) => {
    const signedOutAtStart = signedOutGeneration;
    const generation = bumpAuthGeneration();
    set({ isLoading: true });
    try {
      const { user } = await authApi.register(data);
      acceptSignIn(generation, signedOutAtStart, user, set, get);
    } finally {
      if (generation !== authGeneration) return;
      set({ isLoading: false });
    }
  },

  logout: async () => {
    const generation = noteSignedOut();
    try {
      await discardComposerDrafts();
      if (generation !== authGeneration) return;
      await authApi.logout();
    } finally {
      // Вход, начатый в этом окне, уже владеет сессией.
      // Идущая проверка сессии не снимет isLoading: её поколение устарело.
      // Выход оставляет хранилище гостем.
      if (generation !== authGeneration) return;
      clearSessionSignal();
      await discardComposerDrafts();
      if (generation !== authGeneration) return;
      await disconnectChat();
      if (generation !== authGeneration) return;
      set({ user: null, isAuthenticated: false, isLoading: false });
    }
  },

  setUser: (user) => set({ user }),

  markSessionExpired: () => {
    noteSignedOut();
    void discardComposerDrafts();
    void disconnectChat();
    set({ user: null, isAuthenticated: false, isLoading: false });
  },

  checkAuth: () => {
    const generation = authGeneration;
    set({ isLoading: true });
    authApi
      .getMe()
      .then((user) => {
        if (generation !== authGeneration) return;
        markSessionPresent();
        set({ user, isAuthenticated: true, isLoading: false });
      })
      .catch((error) => {
        if (generation !== authGeneration) return;
        const status = error?.response?.status;
        if (status === 401 || status === 502) {
          set({ user: null, isAuthenticated: false, isLoading: false });
        } else {
          set({ isLoading: false });
        }
      });
  },
}));
