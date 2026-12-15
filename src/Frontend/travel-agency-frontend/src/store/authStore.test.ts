import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  enqueueComposerFiles,
  readComposerDraft,
  resetComposerDraftsForTests,
  writeComposerText,
} from '@/store/composerDraft';
import { resetAuthAttemptsForTests, useAuthStore } from './authStore';
import {
  clearSessionSignal,
  hasSessionSignal,
  markSessionPresent,
} from '@/api/sessionSignal';
import type { User } from '@/types';

const { mockLogin, mockRegister, mockLogout, mockGetMe, mockUpload, mockDelete } = vi.hoisted(() => ({
  mockLogin: vi.fn(),
  mockRegister: vi.fn(),
  mockLogout: vi.fn(),
  mockGetMe: vi.fn(),
  mockUpload: vi.fn(),
  mockDelete: vi.fn(),
}));

vi.mock('@/api/auth', () => ({
  login: (...args: unknown[]) => mockLogin(...args),
  register: (...args: unknown[]) => mockRegister(...args),
  logout: (...args: unknown[]) => mockLogout(...args),
  getMe: (...args: unknown[]) => mockGetMe(...args),
  updateProfile: vi.fn(),
}));

vi.mock('@/api/chatAttachment', () => ({
  uploadChatAttachment: (...args: unknown[]) => mockUpload(...args),
  deleteChatAttachment: (...args: unknown[]) => mockDelete(...args),
  ChatUploadError: class ChatUploadError extends Error {
    retry = true;
    canceled = false;
  },
}));

const sampleUser: User = {
  id: 'u1',
  email: 'a@b.com',
  firstName: 'John',
  lastName: 'Doe',
  phone: '',
  role: 'client',
  createdAt: '2025-01-01T00:00:00Z',
};

function resetStore() {
  useAuthStore.setState({
    user: null,
    isAuthenticated: false,
    isLoading: false,
  });
}

describe('authStore', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    clearSessionSignal();
    resetComposerDraftsForTests();
    resetAuthAttemptsForTests();
    resetStore();
  });

  afterEach(() => {
    clearSessionSignal();
    resetComposerDraftsForTests();
    resetStore();
  });

  describe('login', () => {
    it('calls authApi.login, sets user and isAuthenticated on success', async () => {
      mockLogin.mockResolvedValue({ user: sampleUser });

      await useAuthStore.getState().login('a@b.com', 'secret');

      expect(mockLogin).toHaveBeenCalledWith({ email: 'a@b.com', password: 'secret' });
      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
    });

    it('sets isLoading during request, clears on completion', async () => {
      let resolveLogin: (value: unknown) => void;
      mockLogin.mockImplementation(
        () =>
          new Promise((resolve) => {
            resolveLogin = resolve;
          }),
      );

      const loginPromise = useAuthStore.getState().login('a@b.com', 'pass');
      expect(useAuthStore.getState().isLoading).toBe(true);

      resolveLogin!({ user: sampleUser });
      await loginPromise;

      expect(useAuthStore.getState().isLoading).toBe(false);
    });

    it('поздний вход не стирает черновик и пользователя уже начатой сессии', async () => {
      const newer = { ...sampleUser, id: 'u2', email: 'new@b.com' };
      let releaseFirst: (value: unknown) => void = () => {};
      mockLogin
        .mockImplementationOnce(
          () =>
            new Promise((resolve) => {
              releaseFirst = resolve;
            }),
        )
        .mockResolvedValueOnce({ user: newer });

      const first = useAuthStore.getState().login('old@b.com', 'secret');
      await useAuthStore.getState().login('new@b.com', 'secret');
      writeComposerText('conv-1', 'свой');
      releaseFirst({ user: sampleUser });
      await first;

      expect(readComposerDraft('conv-1').text).toBe('свой');
      expect(useAuthStore.getState().user).toEqual(newer);
      expect(useAuthStore.getState().isLoading).toBe(false);
    });

    it('оставляет успешный ранний вход, если более поздний не удался', async () => {
      let releaseFirst: (value: unknown) => void = () => {};
      mockLogin
        .mockImplementationOnce(
          () =>
            new Promise((resolve) => {
              releaseFirst = resolve;
            }),
        )
        .mockRejectedValueOnce(new Error('Invalid'));

      const first = useAuthStore.getState().login('a@b.com', 'secret');
      await expect(useAuthStore.getState().login('bad@b.com', 'wrong')).rejects.toThrow('Invalid');
      releaseFirst({ user: sampleUser });
      await first;

      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
      expect(useAuthStore.getState().isLoading).toBe(false);
    });

    it('открывает уже завершённый вход, пока более новый ещё не сменил сессию', async () => {
      const newer = { ...sampleUser, id: 'u2', email: 'new@b.com' };
      let releaseFirst: (value: unknown) => void = () => {};
      let releaseSecond: (value: unknown) => void = () => {};
      mockLogin
        .mockImplementationOnce(
          () =>
            new Promise((resolve) => {
              releaseFirst = resolve;
            }),
        )
        .mockImplementationOnce(
          () =>
            new Promise((resolve) => {
              releaseSecond = resolve;
            }),
        );

      const first = useAuthStore.getState().login('old@b.com', 'secret');
      const second = useAuthStore.getState().login('new@b.com', 'secret');
      releaseFirst({ user: sampleUser });
      await first;

      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
      expect(useAuthStore.getState().isLoading).toBe(false);

      releaseSecond({ user: newer });
      await second;

      expect(useAuthStore.getState().user).toEqual(newer);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
      expect(useAuthStore.getState().isLoading).toBe(false);
    });

    it('после неудачной попытки берёт более новый успех, а не самый ранний', async () => {
      const middle = { ...sampleUser, id: 'u2', email: 'mid@b.com' };
      let releaseFirst: (value: unknown) => void = () => {};
      let rejectSecond: (error: Error) => void = () => {};
      let releaseThird: (value: unknown) => void = () => {};
      let rejectFourth: (error: Error) => void = () => {};
      const attempts = [
        () =>
          new Promise((resolve) => {
            releaseFirst = resolve;
          }),
        () =>
          new Promise((_resolve, reject) => {
            rejectSecond = reject;
          }),
        () =>
          new Promise((resolve) => {
            releaseThird = resolve;
          }),
        () =>
          new Promise((_resolve, reject) => {
            rejectFourth = reject;
          }),
      ];
      mockLogin.mockImplementation(() => {
        const next = attempts.shift();
        if (!next) return new Promise(() => undefined);
        return next();
      });

      const first = useAuthStore.getState().login('old@b.com', 'secret');
      const second = useAuthStore.getState().login('bad@b.com', 'wrong');
      const third = useAuthStore.getState().login('mid@b.com', 'secret');
      const fourth = useAuthStore.getState().login('later@b.com', 'wrong');
      rejectSecond(new Error('Invalid'));
      rejectFourth(new Error('Invalid'));
      await expect(second).rejects.toThrow('Invalid');
      await expect(fourth).rejects.toThrow('Invalid');
      releaseFirst({ user: sampleUser });
      await first;
      expect(useAuthStore.getState().user).toEqual(sampleUser);

      releaseThird({ user: middle });
      await third;

      expect(useAuthStore.getState().user).toEqual(middle);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
    });

    it('не оставляет прежний аккаунт, если новый вход сменил куку и профиль не прочитался', async () => {
      mockLogin.mockResolvedValueOnce({ user: sampleUser });
      await useAuthStore.getState().login('old@b.com', 'secret');

      const cause = Object.assign(new Error('не прочитан'), { response: { status: 503 } });
      mockLogin.mockRejectedValueOnce(
        Object.assign(new Error('обёртка'), { cookieReplaced: true, current: true, cause }),
      );
      mockGetMe.mockRejectedValueOnce(cause);

      await expect(useAuthStore.getState().login('new@b.com', 'secret')).rejects.toThrow('не прочитан');
      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
      expect(useAuthStore.getState().isLoading).toBe(false);
    });

    it('после смены куки повторно читает профиль и открывает его', async () => {
      const cause = Object.assign(new Error('сбой'), { response: { status: 503 } });
      mockLogin.mockRejectedValueOnce(
        Object.assign(new Error('обёртка'), { cookieReplaced: true, current: true, cause }),
      );
      mockGetMe.mockResolvedValueOnce({ ...sampleUser, id: 'cookie-user' });

      await useAuthStore.getState().login('a@b.com', 'secret');

      expect(useAuthStore.getState().user?.id).toBe('cookie-user');
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
    });

    it('не возвращает сессию, если выход случился раньше ответа входа', async () => {
      let releaseLogin: (value: unknown) => void = () => {};
      mockLogin.mockImplementation(
        () =>
          new Promise((resolve) => {
            releaseLogin = resolve;
          }),
      );
      mockLogout.mockResolvedValue(undefined);

      const pending = useAuthStore.getState().login('a@b.com', 'secret');
      await useAuthStore.getState().logout();
      releaseLogin({ user: sampleUser });
      await expect(pending).rejects.toThrow('Сессия сменена');

      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
    });

    it('не ждёт удаление файлов предыдущего черновика', async () => {
      let releaseDelete: () => void = () => {};
      mockUpload.mockResolvedValue({
        id: 'media-1',
        fileName: 'a.txt',
        contentType: 'text/plain',
        sizeBytes: 4,
      });
      mockDelete.mockImplementation(
        () =>
          new Promise<void>((resolve) => {
            releaseDelete = resolve;
          }),
      );
      mockLogin.mockResolvedValue({ user: sampleUser });
      enqueueComposerFiles('conv-1', [new File(['file'], 'a.txt', { type: 'text/plain' })], {
        clientId: null,
      });
      await vi.waitFor(() => expect(readComposerDraft('conv-1').files[0]?.mediaId).toBe('media-1'));

      await useAuthStore.getState().login('a@b.com', 'secret');

      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isLoading).toBe(false);
      expect(mockDelete).toHaveBeenCalledWith('media-1');
      releaseDelete();
    });

    it('clears isLoading when login fails', async () => {
      mockLogin.mockRejectedValue(new Error('Invalid'));

      await expect(
        useAuthStore.getState().login('bad@b.com', 'wrong'),
      ).rejects.toThrow('Invalid');
      expect(useAuthStore.getState().isLoading).toBe(false);
    });
  });

  describe('register', () => {
    it('calls authApi.register, sets user and isAuthenticated on success', async () => {
      mockRegister.mockResolvedValue({ user: sampleUser });

      await useAuthStore.getState().register({
        email: 'new@b.com',
        password: 'pass',
        firstName: 'Jane',
        lastName: 'Smith',
      });

      expect(mockRegister).toHaveBeenCalledWith({
        email: 'new@b.com',
        password: 'pass',
        firstName: 'Jane',
        lastName: 'Smith',
      });
      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
    });
  });

  describe('logout', () => {
    it('calls authApi.logout and clears user and isAuthenticated', async () => {
      useAuthStore.setState({
        user: sampleUser,
        isAuthenticated: true,
      });
      mockLogout.mockResolvedValue(undefined);
      markSessionPresent();

      writeComposerText('conv-1', 'черновик');
      await useAuthStore.getState().logout();

      expect(mockLogout).toHaveBeenCalled();
      expect(hasSessionSignal()).toBe(false);
      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
      expect(readComposerDraft('conv-1').text).toBe('');
    });

    it('удаляет готовый файл до выхода из сессии', async () => {
      mockUpload.mockResolvedValue({
        id: 'media-ready',
        fileName: 'a.txt',
        contentType: 'text/plain',
        sizeBytes: 4,
      });
      const order: string[] = [];
      mockDelete.mockImplementation(async () => {
        order.push('delete');
      });
      mockLogout.mockImplementation(async () => {
        order.push('logout');
      });
      enqueueComposerFiles('conv-1', [new File(['file'], 'a.txt', { type: 'text/plain' })], {
        clientId: null,
      });
      await vi.waitFor(() => expect(readComposerDraft('conv-1').files[0]?.phase).toBe('ready'));

      await useAuthStore.getState().logout();

      expect(order).toEqual(['delete', 'logout']);
      expect(readComposerDraft('conv-1').files).toEqual([]);
    });

    it('не ждёт идущую загрузку и обрывает её', async () => {
      let signal: AbortSignal | undefined;
      let finish: (value: unknown) => void = () => {};
      mockUpload.mockImplementation((_file: unknown, options?: { signal?: AbortSignal }) => {
        signal = options?.signal;
        return new Promise((resolve) => {
          finish = resolve;
        });
      });
      const order: string[] = [];
      mockDelete.mockImplementation(async (id: string) => {
        order.push(`delete:${id}`);
      });
      mockLogout.mockImplementation(async () => {
        order.push('logout');
      });
      enqueueComposerFiles('conv-1', [new File(['file'], 'a.txt', { type: 'text/plain' })], {
        clientId: null,
      });
      expect(readComposerDraft('conv-1').files[0]?.phase).toBe('uploading');

      await useAuthStore.getState().logout();

      expect(signal?.aborted).toBe(true);
      expect(order).toEqual(['logout']);
      expect(readComposerDraft('conv-1').files).toEqual([]);

      finish({
        id: 'media-late',
        fileName: 'a.txt',
        contentType: 'text/plain',
        sizeBytes: 4,
      });
      await vi.waitFor(() => expect(order).toEqual(['logout', 'delete:media-late']));
    });

    it('не затирает вход, начатый пока выход ещё идёт', async () => {
      let releaseLogout: () => void = () => {};
      mockLogout.mockImplementation(
        () =>
          new Promise<void>((resolve) => {
            releaseLogout = resolve;
          }),
      );
      mockLogin.mockResolvedValue({ user: sampleUser });
      useAuthStore.setState({ user: sampleUser, isAuthenticated: true });

      const pending = useAuthStore.getState().logout();
      await vi.waitFor(() => expect(mockLogout).toHaveBeenCalled());
      await useAuthStore.getState().login('a@b.com', 'secret');
      releaseLogout();
      await pending;

      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
    });

    it('вход стирает черновик, набранный пока выход ещё идёт, и оставляет текст после входа', async () => {
      let releaseLogout: () => void = () => {};
      mockLogout.mockImplementation(
        () =>
          new Promise<void>((resolve) => {
            releaseLogout = resolve;
          }),
      );
      mockLogin.mockResolvedValue({ user: sampleUser });
      useAuthStore.setState({ user: sampleUser, isAuthenticated: true });

      const pending = useAuthStore.getState().logout();
      await vi.waitFor(() => expect(mockLogout).toHaveBeenCalled());
      writeComposerText('conv-1', 'чужой');
      await useAuthStore.getState().login('a@b.com', 'secret');
      expect(readComposerDraft('conv-1').text).toBe('');
      writeComposerText('conv-1', 'свой');
      releaseLogout();
      await pending;

      expect(readComposerDraft('conv-1').text).toBe('свой');
      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
    });

    it('clears state even when authApi.logout throws', async () => {
      useAuthStore.setState({ user: sampleUser, isAuthenticated: true });
      markSessionPresent();
      mockLogout.mockRejectedValue(new Error('Network error'));

      await expect(useAuthStore.getState().logout()).rejects.toThrow('Network error');

      expect(hasSessionSignal()).toBe(false);
      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
    });
  });

  describe('markSessionExpired', () => {
    it('стирает черновик переписки вместе с сессией', () => {
      writeComposerText('conv-1', 'черновик');
      useAuthStore.getState().markSessionExpired();
      expect(readComposerDraft('conv-1').text).toBe('');
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
    });
  });

  describe('setUser', () => {
    it('updates user in state', () => {
      useAuthStore.getState().setUser(sampleUser);
      expect(useAuthStore.getState().user).toEqual(sampleUser);
    });
  });

  describe('stale auth/me', () => {
    it('keeps user null when logout happens during checkAuth and me later returns a user', async () => {
      let resolveMe: (user: User) => void = () => {};
      mockGetMe.mockImplementation(
        () =>
          new Promise<User>((resolve) => {
            resolveMe = resolve;
          }),
      );
      mockLogout.mockResolvedValue(undefined);

      useAuthStore.getState().checkAuth();
      expect(mockGetMe).toHaveBeenCalledOnce();
      expect(useAuthStore.getState().isLoading).toBe(true);

      await useAuthStore.getState().logout();

      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);

      resolveMe(sampleUser);
      await Promise.resolve();
      await Promise.resolve();

      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
      expect(useAuthStore.getState().isLoading).toBe(false);
      expect(hasSessionSignal()).toBe(false);
    });
  });

  describe('checkAuth', () => {
    it('always calls getMe to determine auth state', async () => {
      mockGetMe.mockResolvedValue(sampleUser);

      useAuthStore.getState().checkAuth();

      expect(useAuthStore.getState().isLoading).toBe(true);
      expect(mockGetMe).toHaveBeenCalled();

      await vi.waitFor(() => !useAuthStore.getState().isLoading, { timeout: 500 });

      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
      expect(useAuthStore.getState().isLoading).toBe(false);
      expect(hasSessionSignal()).toBe(true);
    });

    it('does not apply a checkAuth result that arrives after login', async () => {
      let resolveMe: (user: User) => void = () => {};
      mockGetMe.mockImplementation(
        () =>
          new Promise<User>((resolve) => {
            resolveMe = resolve;
          }),
      );
      mockLogin.mockResolvedValue({ user: sampleUser });

      useAuthStore.getState().checkAuth();
      await useAuthStore.getState().login('a@b.com', 'secret');

      resolveMe({ ...sampleUser, id: 'stale' });
      await Promise.resolve();
      await Promise.resolve();

      expect(useAuthStore.getState().user?.id).toBe('u1');
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
    });

    it('clears auth state on 401 (auth failure)', async () => {
      const err401 = { response: { status: 401 } };
      mockGetMe.mockImplementation(() => Promise.reject(err401));

      useAuthStore.getState().checkAuth();

      await vi.waitFor(() => mockGetMe.mock.calls.length > 0, { timeout: 500 });
      await new Promise((r) => setTimeout(r, 0));

      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
    });

    it('treats 502 as a guest without calling logout', async () => {
      mockGetMe.mockRejectedValue({ response: { status: 502 } });

      useAuthStore.getState().checkAuth();

      await vi.waitFor(() => {
        expect(useAuthStore.getState().isLoading).toBe(false);
      });

      expect(mockLogout).not.toHaveBeenCalled();
      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
    });

    it('does not logout on network/server errors, only clears isLoading', async () => {
      const err500 = { response: { status: 500 } };
      mockGetMe.mockImplementation(() => Promise.reject(err500));

      useAuthStore.getState().checkAuth();

      await vi.waitFor(() => mockGetMe.mock.calls.length > 0, { timeout: 500 });
      await new Promise((r) => setTimeout(r, 0));

      expect(mockLogout).not.toHaveBeenCalled();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
      expect(useAuthStore.getState().isLoading).toBe(false);
    });
  });
});
