import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  enqueueComposerFiles,
  readComposerDraft,
  resetComposerDraftsForTests,
  writeComposerText,
} from '@/store/composerDraft';
import { useAuthStore } from './authStore';
import {
  clearSessionSignal,
  hasSessionSignal,
  markSessionPresent,
} from '@/api/sessionSignal';
import type { User } from '@/types';

const { mockLoginRequest, mockRegisterRequest, mockLogout, mockGetMe, mockUpload, mockDelete } =
  vi.hoisted(() => ({
    mockLoginRequest: vi.fn(),
    mockRegisterRequest: vi.fn(),
    mockLogout: vi.fn(),
    mockGetMe: vi.fn(),
    mockUpload: vi.fn(),
    mockDelete: vi.fn(),
  }));

vi.mock('@/api/auth', () => ({
  loginRequest: (...args: unknown[]) => mockLoginRequest(...args),
  registerRequest: (...args: unknown[]) => mockRegisterRequest(...args),
  login: vi.fn(),
  register: vi.fn(),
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
    profileUnread: false,
  });
}

describe('authStore', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    clearSessionSignal();
    resetComposerDraftsForTests();
    resetStore();
  });

  afterEach(() => {
    clearSessionSignal();
    resetComposerDraftsForTests();
    resetStore();
  });

  describe('login', () => {
    it('calls authApi.login, sets user and isAuthenticated on success', async () => {
      mockLoginRequest.mockResolvedValue(undefined);
      mockGetMe.mockResolvedValue(sampleUser);

      await useAuthStore.getState().login('a@b.com', 'secret');

      expect(mockLoginRequest).toHaveBeenCalledWith({ email: 'a@b.com', password: 'secret' });
      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
    });

    it('sets isLoading during request, clears on completion', async () => {
      let resolveLogin: (value: unknown) => void;
      mockLoginRequest.mockImplementation(
        () =>
          new Promise((resolve) => {
            resolveLogin = resolve;
          }),
      );
      mockGetMe.mockResolvedValue(sampleUser);

      const loginPromise = useAuthStore.getState().login('a@b.com', 'pass');
      expect(useAuthStore.getState().isLoading).toBe(true);

      resolveLogin!(undefined);
      await loginPromise;

      expect(useAuthStore.getState().isLoading).toBe(false);
    });

    it('стирает черновик прежнего пользователя и не ждёт удаление файлов', async () => {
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
      mockLoginRequest.mockResolvedValue(undefined);
      mockGetMe.mockResolvedValue(sampleUser);
      writeComposerText('conv-1', 'чужой');
      enqueueComposerFiles(
        'conv-1',
        [
          new File(['file'], 'a.txt', { type: 'text/plain' }),
          new File(['file'], 'b.txt', { type: 'text/plain' }),
          new File(['file'], 'c.txt', { type: 'text/plain' }),
          new File(['file'], 'd.txt', { type: 'text/plain' }),
        ],
        { clientId: null },
      );
      await vi.waitFor(() => expect(readComposerDraft('conv-1').files.filter((file) => file.mediaId).length).toBe(4));

      await useAuthStore.getState().login('a@b.com', 'secret');

      expect(useAuthStore.getState().user).toEqual(sampleUser);
      expect(useAuthStore.getState().isLoading).toBe(false);
      expect(readComposerDraft('conv-1').text).toBe('');
      expect(readComposerDraft('conv-1').files).toEqual([]);
      expect(mockDelete).toHaveBeenCalledWith('media-1');
      releaseDelete();
    });

    it('clears isLoading when login fails', async () => {
      mockLoginRequest.mockRejectedValue(new Error('Invalid'));
      mockGetMe.mockRejectedValue({ response: { status: 401 } });

      await expect(
        useAuthStore.getState().login('bad@b.com', 'wrong'),
      ).rejects.toThrow('Invalid');
      expect(useAuthStore.getState().isLoading).toBe(false);
    });
  });

  describe('register', () => {
    it('calls authApi.register, sets user and isAuthenticated on success', async () => {
      mockRegisterRequest.mockResolvedValue(undefined);
      mockGetMe.mockResolvedValue(sampleUser);

      await useAuthStore.getState().register({
        email: 'new@b.com',
        password: 'pass',
        firstName: 'Jane',
        lastName: 'Smith',
      });

      expect(mockRegisterRequest).toHaveBeenCalledWith({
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

    it('запускает удаление готового файла и не ждёт его', async () => {
      mockUpload.mockResolvedValue({
        id: 'media-ready',
        fileName: 'a.txt',
        contentType: 'text/plain',
        sizeBytes: 4,
      });
      const order: string[] = [];
      mockDelete.mockImplementation(() => {
        order.push('delete');
        return new Promise<void>(() => undefined);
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
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
    });

    it('не ждёт идущую загрузку и обрывает её', async () => {
      const signals: AbortSignal[] = [];
      let finish: (value: unknown) => void = () => {};
      mockUpload.mockImplementation((_file: unknown, options?: { signal?: AbortSignal }) => {
        if (options?.signal) signals.push(options.signal);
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
      enqueueComposerFiles(
        'conv-1',
        [
          new File(['file'], 'a.txt', { type: 'text/plain' }),
          new File(['file'], 'b.txt', { type: 'text/plain' }),
          new File(['file'], 'c.txt', { type: 'text/plain' }),
          new File(['file'], 'd.txt', { type: 'text/plain' }),
        ],
        { clientId: null },
      );
      expect(readComposerDraft('conv-1').files.filter((file) => file.phase === 'uploading')).toHaveLength(3);
      expect(readComposerDraft('conv-1').files.filter((file) => file.phase === 'queued')).toHaveLength(1);
      expect(mockUpload).toHaveBeenCalledTimes(3);

      await useAuthStore.getState().logout();

      expect(signals).toHaveLength(3);
      expect(signals.every((signal) => signal.aborted)).toBe(true);
      expect(mockUpload).toHaveBeenCalledTimes(3);
      expect(order).toEqual(['logout']);
      expect(readComposerDraft('conv-1').files).toEqual([]);

      finish({
        id: 'media-late',
        fileName: 'a.txt',
        contentType: 'text/plain',
        sizeBytes: 4,
      });
      await vi.waitFor(() => expect(order).toEqual(['logout', 'delete:media-late']));
      expect(mockUpload).toHaveBeenCalledTimes(3);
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
      const signals: AbortSignal[] = [];
      mockUpload.mockImplementation((_file: unknown, options?: { signal?: AbortSignal }) => {
        if (options?.signal) signals.push(options.signal);
        return new Promise(() => undefined);
      });
      writeComposerText('conv-1', 'черновик');
      enqueueComposerFiles(
        'conv-1',
        [
          new File(['file'], 'a.txt', { type: 'text/plain' }),
          new File(['file'], 'b.txt', { type: 'text/plain' }),
          new File(['file'], 'c.txt', { type: 'text/plain' }),
          new File(['file'], 'd.txt', { type: 'text/plain' }),
        ],
        { clientId: null },
      );
      expect(readComposerDraft('conv-1').files.filter((file) => file.phase === 'queued')).toHaveLength(1);
      useAuthStore.getState().markSessionExpired();
      expect(readComposerDraft('conv-1').text).toBe('');
      expect(readComposerDraft('conv-1').files).toEqual([]);
      expect(signals).toHaveLength(3);
      expect(signals.every((signal) => signal.aborted)).toBe(true);
      expect(mockUpload).toHaveBeenCalledTimes(3);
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
      let meCalls = 0;
      mockGetMe.mockImplementation(() => {
        meCalls += 1;
        if (meCalls === 1) {
          return new Promise<User>((resolve) => {
            resolveMe = resolve;
          });
        }
        return Promise.resolve(sampleUser);
      });
      mockLoginRequest.mockResolvedValue(undefined);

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
