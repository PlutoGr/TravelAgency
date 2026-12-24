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
  profileUnread: boolean;
  login: (email: string, password: string) => Promise<void>;
  register: (data: RegisterRequest) => Promise<void>;
  logout: () => Promise<void>;
  setUser: (user: User) => void;
  checkAuth: () => void;
  retryProfile: () => void;
  markSessionExpired: () => void;
};

class ProfileUnreadError extends Error {
  constructor() {
    super('Не удалось прочитать профиль новой сессии.');
    this.name = 'ProfileUnreadError';
  }
}

class StaleSessionError extends Error {
  constructor() {
    super('Сессия уже сменилась.');
    this.name = 'StaleSessionError';
  }
}

// Latest login, register, or logout. A stale answer writes nothing: neither
// the user, nor drafts, nor isLoading of a newer action.
let authGeneration = 0;

// Cookie writes stay in start order: a later login cannot finish its POST
// before an earlier login or logout, so a late Set-Cookie cannot replace
// the newer session.
let cookieBusy = false;
const cookieWaiters: Array<() => void> = [];

async function withCookieLock<T>(work: () => Promise<T>): Promise<T> {
  if (cookieBusy) {
    await new Promise<void>((resolve) => {
      cookieWaiters.push(resolve);
    });
  }
  cookieBusy = true;
  try {
    return await work();
  } finally {
    cookieBusy = false;
    cookieWaiters.shift()?.();
  }
}

function bumpAuthGeneration(): number {
  authGeneration += 1;
  return authGeneration;
}

function isCurrent(generation: number): boolean {
  return generation === authGeneration;
}

function assertCurrent(generation: number): void {
  if (!isCurrent(generation)) throw new StaleSessionError();
}

async function readProfile(generation: number): Promise<User | null> {
  try {
    return await authApi.getMe();
  } catch {
    if (!isCurrent(generation)) return null;
    try {
      return await authApi.getMe();
    } catch {
      return null;
    }
  }
}

function dropReplacedAccount(set: (partial: Partial<AuthState>) => void): void {
  const state = useAuthStore.getState();
  if (!state.isAuthenticated && !state.user) return;
  // Cookie уже принадлежит другому входу: прежний аккаунт на экране оставлять нельзя.
  set({ user: null, isAuthenticated: false, isLoading: true, profileUnread: true });
  void discardComposerDrafts();
}

async function reconcileFailedPost(
  generation: number,
  set: (partial: Partial<AuthState>) => void,
): Promise<void> {
  const state = useAuthStore.getState();
  // Успешный чужой POST уже снял прежний аккаунт. Если он ещё на экране,
  // отказ текущего POST cookie не менял: пользователь и черновик остаются.
  if (state.user && state.isAuthenticated) {
    set({ isLoading: false });
    return;
  }

  await withCookieLock(async () => {
    if (!isCurrent(generation)) return;
    try {
      const user = await authApi.getMe();
      if (!isCurrent(generation)) return;
      markSessionPresent();
      set({ user: null, isAuthenticated: false });
      set({ user, isAuthenticated: true, isLoading: false, profileUnread: false });
    } catch (error) {
      if (!isCurrent(generation)) return;
      const status = (error as { response?: { status?: number } })?.response?.status;
      if (status === 401) {
        clearSessionSignal();
        set({ user: null, isAuthenticated: false, isLoading: false, profileUnread: false });
        return;
      }
      if (useAuthStore.getState().profileUnread) {
        set({ user: null, isAuthenticated: false, isLoading: false, profileUnread: true });
        return;
      }
      set({ isLoading: false });
    }
  });
}

async function establishSession(
  generation: number,
  post: () => Promise<void>,
  set: (partial: Partial<AuthState>) => void,
): Promise<void> {
  await withCookieLock(async () => {
    await post();
    if (!isCurrent(generation)) {
      dropReplacedAccount(set);
      const state = useAuthStore.getState();
      // Поздний POST уже мог записать cookie. Если экран уже гость и более
      // новое действие не читает профиль, устаревшая cookie снимается выходом.
      if (!state.isAuthenticated && !state.profileUnread && !state.isLoading) {
        try {
          await authApi.logout();
        } catch {
          // Cookie могла уже исчезнуть: локальный признак всё равно снимается.
        }
        if (!isCurrent(generation) && !useAuthStore.getState().isAuthenticated) {
          clearSessionSignal();
        }
      }
      throw new StaleSessionError();
    }
  });

  // Cookie already belongs to this attempt: the previous account is no
  // longer the owner, and a guest is not shown as that owner either.
  set({ user: null, isAuthenticated: false, isLoading: true, profileUnread: true });
  void discardComposerDrafts();

  const user = await readProfile(generation);
  assertCurrent(generation);
  if (!user) {
    // Повтор мог уже открыть эту же сессию. Поздний отказ чтения входа
    // не снимает опубликованного пользователя.
    if (useAuthStore.getState().isAuthenticated) {
      set({ isLoading: false, profileUnread: false });
      return;
    }
    set({ user: null, isAuthenticated: false, isLoading: false, profileUnread: true });
    throw new ProfileUnreadError();
  }

  markSessionPresent();
  set({ user, isAuthenticated: true, isLoading: false, profileUnread: false });
}

async function enterSession(
  generation: number,
  post: () => Promise<void>,
  set: (partial: Partial<AuthState>) => void,
): Promise<void> {
  try {
    await establishSession(generation, post, set);
  } catch (error) {
    if (error instanceof StaleSessionError || !isCurrent(generation)) {
      throw error instanceof StaleSessionError ? error : new StaleSessionError();
    }
    if (error instanceof ProfileUnreadError) {
      if (!useAuthStore.getState().isAuthenticated) {
        set({ user: null, isAuthenticated: false, isLoading: false, profileUnread: true });
      }
    } else {
      await reconcileFailedPost(generation, set);
    }
    throw error;
  }
}

function applyProfile(
  generation: number,
  set: (partial: Partial<AuthState>) => void,
): void {
  authApi
    .getMe()
    .then((user) => {
      if (generation !== authGeneration) return;
      markSessionPresent();
      set({ user, isAuthenticated: true, isLoading: false, profileUnread: false });
    })
    .catch((error) => {
      if (generation !== authGeneration) return;
      const status = error?.response?.status;
      const state = useAuthStore.getState();
      // Уже открытая сессия этого поколения не снимается поздним отказом
      // повторного чтения. 401 значит, что cookie больше нет.
      if (state.isAuthenticated && status !== 401) {
        set({ isLoading: false, profileUnread: false });
        return;
      }
      if (state.profileUnread) {
        if (status === 401) {
          set({ user: null, isAuthenticated: false, isLoading: false, profileUnread: false });
        } else {
          set({ user: null, isAuthenticated: false, isLoading: false, profileUnread: true });
        }
        return;
      }
      if (status === 401 || status === 502) {
        set({ user: null, isAuthenticated: false, isLoading: false });
      } else {
        set({ isLoading: false });
      }
    });
}

export const useAuthStore = create<AuthState>((set) => ({
  user: null,
  isAuthenticated: false,
  profileUnread: false,
  // True until the first auth/me check finishes. A direct load or F5 of
  // /dashboard/* must not treat "user still null" as a guest: checkAuth()
  // runs in an effect, after the first render of ProtectedRoute.
  isLoading: true,

  login: async (email, password) => {
    const generation = bumpAuthGeneration();
    set({ isLoading: true });
    await enterSession(
      generation,
      () => authApi.loginRequest({ email, password }),
      set,
    );
  },

  register: async (data) => {
    const generation = bumpAuthGeneration();
    set({ isLoading: true });
    await enterSession(generation, () => authApi.registerRequest(data), set);
  },

  logout: async () => {
    const generation = bumpAuthGeneration();
    void discardComposerDrafts();
    clearSessionSignal();
    void disconnectChat();
    set({ user: null, isAuthenticated: false, isLoading: false, profileUnread: false });
    try {
      await withCookieLock(() => authApi.logout());
    } finally {
      if (!isCurrent(generation)) {
        // A newer login already owns the cookie. The logout response may
        // have cleared the local session flag; restore it while that login
        // is still reading the profile or already published.
        const state = useAuthStore.getState();
        if (state.isAuthenticated || state.profileUnread || state.isLoading) {
          markSessionPresent();
        }
      }
    }
  },

  setUser: (user) => set({ user }),

  markSessionExpired: () => {
    bumpAuthGeneration();
    void discardComposerDrafts();
    void disconnectChat();
    set({ user: null, isAuthenticated: false, isLoading: false, profileUnread: false });
  },

  checkAuth: () => {
    const generation = authGeneration;
    set({ isLoading: true });
    applyProfile(generation, set);
  },

  retryProfile: () => {
    const state = useAuthStore.getState();
    if (state.isAuthenticated || !state.profileUnread) return;
    const generation = authGeneration;
    set({ isLoading: true, profileUnread: true });
    applyProfile(generation, set);
  },
}));
