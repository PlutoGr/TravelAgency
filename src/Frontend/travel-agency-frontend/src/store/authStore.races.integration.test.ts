import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AxiosError, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios';
import { apiClient } from '@/api/client';
import { clearSessionSignal, hasSessionSignal } from '@/api/sessionSignal';
import {
  readComposerDraft,
  resetComposerDraftsForTests,
  writeComposerText,
} from '@/store/composerDraft';
import { useAuthStore } from '@/store/authStore';
import type { User } from '@/types';

vi.mock('@/api/chatAttachment', () => ({
  uploadChatAttachment: vi.fn(),
  deleteChatAttachment: vi.fn().mockResolvedValue(undefined),
  ChatUploadError: class ChatUploadError extends Error {
    retry = true;
    canceled = false;
  },
}));

const profileA = {
  id: 'ua',
  email: 'a@example.com',
  firstName: 'Анна',
  lastName: 'Первая',
  phone: '',
  role: 'Client',
  createdAt: '2025-01-01T00:00:00Z',
};

const profileB = {
  id: 'ub',
  email: 'b@example.com',
  firstName: 'Борис',
  lastName: 'Второй',
  phone: '',
  role: 'Client',
  createdAt: '2025-01-02T00:00:00Z',
};

const profileX = {
  id: 'ux',
  email: 'x@example.com',
  firstName: 'Ксения',
  lastName: 'Текущая',
  phone: '',
  role: 'Client',
  createdAt: '2025-01-03T00:00:00Z',
};

const userA: User = {
  id: 'ua',
  email: 'a@example.com',
  firstName: 'Анна',
  lastName: 'Первая',
  phone: '',
  role: 'client',
  createdAt: '2025-01-01T00:00:00Z',
};

const userX: User = {
  id: 'ux',
  email: 'x@example.com',
  firstName: 'Ксения',
  lastName: 'Текущая',
  phone: '',
  role: 'client',
  createdAt: '2025-01-03T00:00:00Z',
};

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

function httpResponse(
  config: InternalAxiosRequestConfig,
  status: number,
  data: unknown,
): AxiosResponse {
  return { data, status, statusText: String(status), headers: {}, config };
}

function httpError(config: InternalAxiosRequestConfig, status: number): AxiosError {
  return new AxiosError(
    'request failed',
    String(status),
    config,
    null,
    httpResponse(config, status, {}),
  );
}

function resetStore() {
  useAuthStore.setState({
    user: null,
    isAuthenticated: false,
    isLoading: false,
    profileUnread: false,
  });
}

function settledGuest() {
  const state = useAuthStore.getState();
  return (
    state.user === null &&
    !state.isAuthenticated &&
    !state.isLoading &&
    !state.profileUnread
  );
}

describe('гонки хранилища сессии: cookie и профиль', () => {
  const originalAdapter = apiClient.defaults.adapter;
  let cookieOwner: 'x' | 'a' | 'b' | null = null;
  let failNextMe = 0;
  let failLogin = false;
  let failLoginB = false;
  let holdA: Promise<void> | null = null;
  let holdB: Promise<void> | null = null;

  beforeEach(() => {
    vi.clearAllMocks();
    clearSessionSignal();
    resetComposerDraftsForTests();
    resetStore();
    cookieOwner = null;
    failNextMe = 0;
    failLogin = false;
    failLoginB = false;
    holdA = null;
    holdB = null;

    apiClient.defaults.adapter = async (config) => {
      const url = config.url ?? '';
      const method = (config.method ?? 'get').toLowerCase();
      const body = typeof config.data === 'string' ? JSON.parse(config.data) : config.data;

      if (method === 'post' && url.includes('/auth/login')) {
        if (body?.email === 'a@example.com' && holdA) await holdA;
        if (body?.email === 'b@example.com' && holdB) await holdB;
        if (failLogin || (failLoginB && body?.email === 'b@example.com')) {
          throw httpError(config, 401);
        }
        cookieOwner = body?.email === 'b@example.com' ? 'b' : 'a';
        return httpResponse(config, 200, { success: true });
      }
      if (method === 'post' && url.includes('/auth/register')) {
        if (body?.email === 'a@example.com' && holdA) await holdA;
        cookieOwner = body?.email === 'b@example.com' ? 'b' : 'a';
        return httpResponse(config, 200, { success: true });
      }
      if (method === 'post' && url.includes('/auth/logout')) {
        cookieOwner = null;
        return httpResponse(config, 204, null);
      }
      if (method === 'get' && url.includes('/auth/me')) {
        if (failNextMe > 0) {
          failNextMe -= 1;
          throw httpError(config, 500);
        }
        if (cookieOwner === 'b') return httpResponse(config, 200, profileB);
        if (cookieOwner === 'a') return httpResponse(config, 200, profileA);
        if (cookieOwner === 'x') return httpResponse(config, 200, profileX);
        throw httpError(config, 401);
      }
      throw httpError(config, 404);
    };
  });

  afterEach(() => {
    holdA = null;
    holdB = null;
    apiClient.defaults.adapter = originalAdapter;
    clearSessionSignal();
    resetComposerDraftsForTests();
    resetStore();
  });

  async function openSessionA() {
    cookieOwner = 'a';
    useAuthStore.setState({ user: userA, isAuthenticated: true, isLoading: false });
    writeComposerText('conv-1', 'черновик A');
  }

  it('ТК-3: после смены cookie на B пользователь A не остаётся на экране', async () => {
    await openSessionA();
    failNextMe = 1;

    const entering = useAuthStore.getState().login('b@example.com', 'Secret1b');
    await vi.waitFor(() => expect(cookieOwner).toBe('b'));
    await vi.waitFor(() => {
      expect(useAuthStore.getState().user?.email).not.toBe('a@example.com');
    });

    expect(useAuthStore.getState().user?.email).not.toBe('a@example.com');
    expect(settledGuest()).toBe(false);

    await entering;
    await vi.waitFor(() => {
      expect(useAuthStore.getState().user?.email).toBe('b@example.com');
    });
    expect(cookieOwner).toBe('b');
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });

  it('ТК-4: восстановленный при загрузке пользователь A не остаётся после входа B', async () => {
    cookieOwner = 'a';
    useAuthStore.getState().checkAuth();
    await vi.waitFor(() => {
      expect(useAuthStore.getState().user?.email).toBe('a@example.com');
    });

    failNextMe = 1;
    const entering = useAuthStore.getState().login('b@example.com', 'Secret1b');
    await vi.waitFor(() => expect(cookieOwner).toBe('b'));
    await vi.waitFor(() => {
      expect(useAuthStore.getState().user?.email).not.toBe('a@example.com');
    });

    await entering;
    await vi.waitFor(() => {
      expect(useAuthStore.getState().user?.email).toBe('b@example.com');
    });
    expect(cookieOwner).toBe('b');
  });

  it.each(['login', 'register'] as const)(
    'ТК-5 %s: после ошибки чтения профиля повтор показывает владельца новой cookie',
    async (kind) => {
      cookieOwner = 'a';
      useAuthStore.setState({ user: userA, isAuthenticated: true, isLoading: false });
      failNextMe = 1;

      const entering =
        kind === 'login'
          ? useAuthStore.getState().login('b@example.com', 'Secret1b')
          : useAuthStore.getState().register({
              email: 'b@example.com',
              password: 'Secret1b',
              firstName: 'Борис',
              lastName: 'Второй',
            });

      await vi.waitFor(() => expect(cookieOwner).toBe('b'));
      await vi.waitFor(() => {
        const state = useAuthStore.getState();
        expect(state.user?.email).not.toBe('a@example.com');
        expect(settledGuest()).toBe(false);
      });

      await entering;
      await vi.waitFor(() => {
        expect(useAuthStore.getState().user?.email).toBe('b@example.com');
      });
      expect(cookieOwner).toBe('b');
      expect(hasSessionSignal()).toBe(true);
    },
  );

  it('ТК-5: повторное чтение профиля снова падает — прежний аккаунт и гость не выдаются за владельца cookie', async () => {
    cookieOwner = 'a';
    useAuthStore.setState({ user: userA, isAuthenticated: true, isLoading: false });
    failNextMe = 2;

    const entering = useAuthStore.getState().login('b@example.com', 'Secret1b');
    await vi.waitFor(() => expect(cookieOwner).toBe('b'));
    await entering.catch(() => undefined);
    await vi.waitFor(() => expect(failNextMe).toBe(0));

    expect(useAuthStore.getState().user?.email).not.toBe('a@example.com');
    expect(useAuthStore.getState().isLoading).toBe(false);
    expect(useAuthStore.getState().profileUnread).toBe(true);
    expect(settledGuest()).toBe(false);
    expect(cookieOwner).toBe('b');

    failNextMe = 1;
    useAuthStore.getState().retryProfile();
    await vi.waitFor(() => {
      expect(useAuthStore.getState().profileUnread).toBe(true);
      expect(useAuthStore.getState().isLoading).toBe(false);
    });

    failNextMe = 0;
    useAuthStore.getState().retryProfile();
    await vi.waitFor(() => {
      expect(useAuthStore.getState().user?.email).toBe('b@example.com');
    });
    expect(useAuthStore.getState().profileUnread).toBe(false);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
  });

  it('ТК-5: у гостя после ошибки чтения профиля гость не выдаётся за владельца новой cookie', async () => {
    failNextMe = 1;
    const entering = useAuthStore.getState().login('b@example.com', 'Secret1b');
    await vi.waitFor(() => expect(cookieOwner).toBe('b'));
    await vi.waitFor(() => {
      expect(settledGuest()).toBe(false);
    });

    await entering;
    await vi.waitFor(() => {
      expect(useAuthStore.getState().user?.email).toBe('b@example.com');
    });
  });

  it('ТК-10: отказ POST входа B до смены cookie оставляет пользователя A и его черновик', async () => {
    await openSessionA();
    failLogin = true;

    await expect(useAuthStore.getState().login('b@example.com', 'Secret1b')).rejects.toBeTruthy();

    expect(cookieOwner).toBe('a');
    expect(useAuthStore.getState().user).toEqual(userA);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(readComposerDraft('conv-1').text).toBe('черновик A');
  });

  it('ТК-10: отказ POST и ошибка чтения профиля не стирают черновик текущей cookie', async () => {
    await openSessionA();
    failLogin = true;
    failNextMe = 1;

    await expect(useAuthStore.getState().login('b@example.com', 'Secret1b')).rejects.toBeTruthy();

    expect(cookieOwner).toBe('a');
    expect(useAuthStore.getState().user).toEqual(userA);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(useAuthStore.getState().profileUnread).toBe(false);
    expect(readComposerDraft('conv-1').text).toBe('черновик A');
  });

  it('отказ входа гостя при ошибке чтения профиля не ставит повтор вместо входа', async () => {
    failLogin = true;
    failNextMe = 1;

    await expect(useAuthStore.getState().login('b@example.com', 'Secret1b')).rejects.toBeTruthy();

    expect(cookieOwner).toBeNull();
    expect(settledGuest()).toBe(true);
    expect(useAuthStore.getState().profileUnread).toBe(false);
  });

  it('ТК-11: после успешной регистрации B пользователь A не остаётся, пока профиль B не прочитан', async () => {
    await openSessionA();
    failNextMe = 1;

    const entering = useAuthStore.getState().register({
      email: 'b@example.com',
      password: 'Secret1b',
      firstName: 'Борис',
      lastName: 'Второй',
    });

    await vi.waitFor(() => expect(cookieOwner).toBe('b'));
    await vi.waitFor(() => {
      expect(useAuthStore.getState().user?.email).not.toBe('a@example.com');
    });

    await entering;
    await vi.waitFor(() => {
      expect(useAuthStore.getState().user?.email).toBe('b@example.com');
    });
    expect(cookieOwner).toBe('b');
  });

  it.each(['login', 'register'] as const)(
    'устаревший успешный %s A не оставляет сессию X, если вход B не записал cookie',
    async (kind) => {
      cookieOwner = 'x';
      useAuthStore.setState({ user: userX, isAuthenticated: true, isLoading: false });
      writeComposerText('conv-1', 'черновик X');

      const pendingA = deferred<void>();
      const pendingB = deferred<void>();
      holdA = pendingA.promise;
      holdB = pendingB.promise;
      failLoginB = true;

      const first =
        kind === 'login'
          ? useAuthStore.getState().login('a@example.com', 'Secret1a')
          : useAuthStore.getState().register({
              email: 'a@example.com',
              password: 'Secret1a',
              firstName: 'Анна',
              lastName: 'Первая',
            });
      const second = useAuthStore.getState().login('b@example.com', 'Secret1b');

      const firstRejected = expect(first).rejects.toThrow('Сессия уже сменилась.');
      const secondRejected = expect(second).rejects.toBeTruthy();

      pendingA.resolve();
      await vi.waitFor(() => expect(cookieOwner).toBe('a'));
      await vi.waitFor(() => {
        expect(useAuthStore.getState().user?.email).not.toBe('x@example.com');
        expect(readComposerDraft('conv-1').text).not.toBe('черновик X');
      });

      pendingB.resolve();
      await firstRejected;
      await secondRejected;

      expect(cookieOwner).toBe('a');
      expect(useAuthStore.getState().user?.email).not.toBe('x@example.com');
      expect(readComposerDraft('conv-1').text).not.toBe('черновик X');
      expect(settledGuest()).toBe(false);
      const state = useAuthStore.getState();
      expect(state.user?.email === 'a@example.com' || state.profileUnread).toBe(true);
    },
  );
});
