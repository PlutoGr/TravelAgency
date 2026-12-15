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
// Поколение входа, который уже записан в хранилище.
let publishedGeneration = 0;

type SignInOutcome =
  | { ok: true; user: User }
  | { ok: false; cookieReplaced: boolean; stale: boolean };

const signInOutcomes = new Map<number, SignInOutcome>();

function readCookieError(error: unknown): { current: boolean; cause: unknown } | null {
  if (typeof error !== 'object' || error === null || !('cookieReplaced' in error)) return null;
  const record = error as { cookieReplaced?: unknown; current?: unknown; cause?: unknown };
  if (record.cookieReplaced !== true) return null;
  return { current: record.current === true, cause: record.cause ?? error };
}

function bumpAuthGeneration(): number {
  authGeneration += 1;
  return authGeneration;
}

function noteSignedOut(): number {
  signedOutGeneration = bumpAuthGeneration();
  publishedGeneration = signedOutGeneration;
  for (const key of signInOutcomes.keys()) {
    if (key <= signedOutGeneration) signInOutcomes.delete(key);
  }
  return authGeneration;
}

function settleSignIns(set: (partial: Partial<AuthState>) => void): void {
  for (let generation = authGeneration; generation > signedOutGeneration; generation -= 1) {
    const outcome = signInOutcomes.get(generation);
    // Более новый вход ещё не дошёл до POST: кука прежняя, можно открыть уже готовый успех.
    if (!outcome) continue;
    if (!outcome.ok && outcome.cookieReplaced) {
      // Кука уже чужая. Прежний аккаунт в интерфейсе не оставляем.
      if (publishedGeneration > signedOutGeneration && publishedGeneration < generation) {
        publishedGeneration = generation;
        set({ user: null, isAuthenticated: false, isLoading: false });
      }
      return;
    }
    // Куку забрал более новый вход, его итог ещё впереди.
    if (!outcome.ok && outcome.stale) return;
    if (!outcome.ok) continue;
    if (generation <= publishedGeneration) return;
    publishedGeneration = generation;
    // Карта черновиков чистится сразу. Удаление файлов не держит вход.
    void discardComposerDrafts();
    set({ user: outcome.user, isAuthenticated: true, isLoading: false });
    return;
  }
}

async function completeSignIn(
  generation: number,
  run: () => Promise<{ user: User }>,
  set: (partial: Partial<AuthState>) => void,
): Promise<void> {
  try {
    const { user } = await run();
    signInOutcomes.set(generation, { ok: true, user });
  } catch (error) {
    const cookie = readCookieError(error);
    if (cookie?.current && generation > signedOutGeneration) {
      try {
        const user = await authApi.getMe();
        if (generation > signedOutGeneration && user?.id) {
          signInOutcomes.set(generation, { ok: true, user });
          return;
        }
      } catch {
        // Повторное чтение профиля не удалось: кука уже не прежний аккаунт.
      }
      signInOutcomes.set(generation, { ok: false, cookieReplaced: true, stale: false });
    } else if (cookie) {
      signInOutcomes.set(generation, { ok: false, cookieReplaced: false, stale: true });
    } else {
      signInOutcomes.set(generation, { ok: false, cookieReplaced: false, stale: false });
    }
    throw cookie?.cause ?? error;
  } finally {
    settleSignIns(set);
    if (generation === authGeneration) set({ isLoading: false });
  }
  const outcome = signInOutcomes.get(generation);
  if (outcome?.ok && !useAuthStore.getState().isAuthenticated) {
    throw new Error('Сессия сменена');
  }
}

export function resetAuthAttemptsForTests(): void {
  authGeneration = 0;
  signedOutGeneration = 0;
  publishedGeneration = 0;
  signInOutcomes.clear();
}

export const useAuthStore = create<AuthState>((set) => ({
  user: null,
  isAuthenticated: false,
  // True until the first auth/me check finishes. A direct load or F5 of
  // /dashboard/* must not treat "user still null" as a guest: checkAuth()
  // runs in an effect, after the first render of ProtectedRoute.
  isLoading: true,

  login: async (email, password) => {
    const generation = bumpAuthGeneration();
    set({ isLoading: true });
    await completeSignIn(generation, () => authApi.login({ email, password }), set);
  },

  register: async (data) => {
    const generation = bumpAuthGeneration();
    set({ isLoading: true });
    await completeSignIn(generation, () => authApi.register(data), set);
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
