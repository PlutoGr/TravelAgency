import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  enqueueComposerFiles,
  readComposerDraft,
  resetComposerDraftsForTests,
  writeComposerText,
} from '@/store/composerDraft';
import { useAuthStore } from './authStore';
import { clearSessionSignal, hasSessionSignal, markSessionPresent } from '@/api/sessionSignal';
import type { RegisterRequest, User } from '@/types';

const {
  mockLoginRequest,
  mockRegisterRequest,
  mockLogout,
  mockGetMe,
  mockUpload,
  mockDelete,
} = vi.hoisted(() => ({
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

const userA: User = {
  id: 'ua',
  email: 'a@example.com',
  firstName: 'Анна',
  lastName: 'Первая',
  phone: '',
  role: 'client',
  createdAt: '2025-01-01T00:00:00Z',
};

const userB: User = {
  id: 'ub',
  email: 'b@example.com',
  firstName: 'Борис',
  lastName: 'Второй',
  phone: '',
  role: 'client',
  createdAt: '2025-01-02T00:00:00Z',
};

const registerA: RegisterRequest = {
  email: 'a@example.com',
  password: 'Secret1a',
  firstName: 'Анна',
  lastName: 'Первая',
};

const registerB: RegisterRequest = {
  email: 'b@example.com',
  password: 'Secret1b',
  firstName: 'Борис',
  lastName: 'Второй',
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

function resetStore() {
  useAuthStore.setState({
    user: null,
    isAuthenticated: false,
    isLoading: false,
    profileUnread: false,
  });
}

async function flushMicrotasks() {
  await Promise.resolve();
  await Promise.resolve();
}

describe('гонки хранилища сессии', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    clearSessionSignal();
    resetComposerDraftsForTests();
    resetStore();
    mockDelete.mockResolvedValue(undefined);
    mockLogout.mockResolvedValue(undefined);
    mockGetMe.mockImplementation(async () => userB);
  });

  afterEach(() => {
    clearSessionSignal();
    resetComposerDraftsForTests();
    resetStore();
  });

  describe.each([
    {
      kind: 'login' as const,
      startA: () => useAuthStore.getState().login('a@example.com', 'Secret1a'),
      startB: () => useAuthStore.getState().login('b@example.com', 'Secret1b'),
      mockPost: () => mockLoginRequest,
    },
    {
      kind: 'register' as const,
      startA: () => useAuthStore.getState().register(registerA),
      startB: () => useAuthStore.getState().register(registerB),
      mockPost: () => mockRegisterRequest,
    },
  ])('ТК-1 $kind', ({ startA, startB, mockPost }) => {
    it('не публикует A, пока B ещё идёт, и открывает сессию B', async () => {
      const pendingA = deferred<void>();
      const pendingB = deferred<void>();
      mockPost()
        .mockImplementationOnce(() => pendingA.promise)
        .mockImplementationOnce(() => pendingB.promise);
      mockGetMe.mockImplementation(async () => userB);

      const first = startA();
      const second = startB();

      pendingA.resolve();
      await flushMicrotasks();

      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);

      mockGetMe.mockResolvedValue(userB);
      pendingB.resolve();
      await expect(first).rejects.toThrow('Сессия уже сменилась.');
      await second;

      expect(useAuthStore.getState().user).toEqual(userB);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);

      writeComposerText('conv-1', 'черновик B');
      expect(readComposerDraft('conv-1').text).toBe('черновик B');
    });
  });

  describe.each([
    {
      kind: 'login' as const,
      startA: () => useAuthStore.getState().login('a@example.com', 'Secret1a'),
      startB: () => useAuthStore.getState().login('b@example.com', 'Secret1b'),
      mockPost: () => mockLoginRequest,
    },
    {
      kind: 'register' as const,
      startA: () => useAuthStore.getState().register(registerA),
      startB: () => useAuthStore.getState().register(registerB),
      mockPost: () => mockRegisterRequest,
    },
  ])('ТК-2 $kind', ({ startA, startB, mockPost }) => {
    it('поздний успех A не стирает черновик и вложение сессии B', async () => {
      const pendingA = deferred<void>();
      mockPost()
        .mockImplementationOnce(() => pendingA.promise)
        .mockResolvedValueOnce(undefined);
      mockGetMe.mockResolvedValue(userB);
      mockUpload.mockResolvedValue({
        id: 'media-b',
        fileName: 'b.txt',
        contentType: 'text/plain',
        sizeBytes: 4,
      });

      const first = startA();
      const firstRejected = expect(first).rejects.toThrow('Сессия уже сменилась.');
      const second = startB();
      pendingA.resolve();
      await second;

      expect(useAuthStore.getState().user).toEqual(userB);

      writeComposerText('conv-1', 'черновик B');
      enqueueComposerFiles('conv-1', [new File(['file'], 'b.txt', { type: 'text/plain' })], {
        clientId: null,
      });
      await vi.waitFor(() => expect(readComposerDraft('conv-1').files[0]?.mediaId).toBe('media-b'));

      await firstRejected;
      await flushMicrotasks();

      expect(useAuthStore.getState().user).toEqual(userB);
      expect(useAuthStore.getState().isAuthenticated).toBe(true);
      expect(readComposerDraft('conv-1').text).toBe('черновик B');
      expect(readComposerDraft('conv-1').files[0]?.mediaId).toBe('media-b');
      expect(mockDelete).not.toHaveBeenCalledWith('media-b');
    });
  });

  describe.each([
    {
      kind: 'login' as const,
      start: () => useAuthStore.getState().login('a@example.com', 'Secret1a'),
      mockPost: () => mockLoginRequest,
    },
    {
      kind: 'register' as const,
      start: () => useAuthStore.getState().register(registerA),
      mockPost: () => mockRegisterRequest,
    },
  ])('ТК-6 $kind', ({ start, mockPost }) => {
    it('поздний успех после выхода не возвращает сессию', async () => {
      const pending = deferred<void>();
      mockPost().mockImplementationOnce(() => pending.promise);
      mockGetMe.mockResolvedValue(userA);
      writeComposerText('conv-1', 'до выхода');

      const entering = start();
      const leaving = useAuthStore.getState().logout();

      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
      expect(readComposerDraft('conv-1').text).toBe('');

      pending.resolve();
      await expect(entering).rejects.toThrow('Сессия уже сменилась.');
      await leaving;
      await flushMicrotasks();

      expect(useAuthStore.getState().user).toBeNull();
      expect(useAuthStore.getState().isAuthenticated).toBe(false);
      expect(hasSessionSignal()).toBe(false);
      expect(readComposerDraft('conv-1').text).toBe('');
    });
  });

  it('ТК-7: поздний вход A не подменяет B и не стирает черновик B', async () => {
    const pendingA = deferred<void>();
    mockLoginRequest.mockImplementationOnce(() => pendingA.promise);
    mockLoginRequest.mockResolvedValueOnce(undefined);
    mockGetMe.mockResolvedValue(userB);

    const first = useAuthStore.getState().login('a@example.com', 'Secret1a');
    const firstRejected = expect(first).rejects.toThrow('Сессия уже сменилась.');
    const second = useAuthStore.getState().login('b@example.com', 'Secret1b');
    pendingA.resolve();
    await second;

    expect(useAuthStore.getState().user).toEqual(userB);
    writeComposerText('conv-1', 'черновик B');

    await firstRejected;
    await flushMicrotasks();

    expect(useAuthStore.getState().user).toEqual(userB);
    expect(readComposerDraft('conv-1').text).toBe('черновик B');
  });

  it('ТК-7: поздняя регистрация A не подменяет B и не стирает черновик B', async () => {
    const pendingA = deferred<void>();
    mockRegisterRequest.mockImplementationOnce(() => pendingA.promise);
    mockLoginRequest.mockResolvedValueOnce(undefined);
    mockGetMe.mockResolvedValue(userB);

    const first = useAuthStore.getState().register(registerA);
    const firstRejected = expect(first).rejects.toThrow('Сессия уже сменилась.');
    const second = useAuthStore.getState().login('b@example.com', 'Secret1b');
    pendingA.resolve();
    await second;

    expect(useAuthStore.getState().user).toEqual(userB);
    writeComposerText('conv-1', 'черновик B');

    await firstRejected;
    await flushMicrotasks();

    expect(useAuthStore.getState().user).toEqual(userB);
    expect(readComposerDraft('conv-1').text).toBe('черновик B');
  });

  it('ТК-8: ответ выхода A не сбрасывает сессию B и не обрывает её загрузку', async () => {
    useAuthStore.setState({ user: userA, isAuthenticated: true, isLoading: false });
    const pendingLogout = deferred<void>();
    mockLogout.mockImplementationOnce(() => pendingLogout.promise);
    mockLoginRequest.mockResolvedValueOnce(undefined);
    mockGetMe.mockResolvedValue(userB);

    let signal: AbortSignal | undefined;
    mockUpload.mockImplementation((_file: unknown, options?: { signal?: AbortSignal }) => {
      signal = options?.signal;
      return new Promise(() => undefined);
    });

    const leaving = useAuthStore.getState().logout();
    const entering = useAuthStore.getState().login('b@example.com', 'Secret1b');
    pendingLogout.resolve();
    await leaving;
    await entering;

    expect(useAuthStore.getState().user).toEqual(userB);
    writeComposerText('conv-1', 'черновик B');
    enqueueComposerFiles('conv-1', [new File(['file'], 'b.txt', { type: 'text/plain' })], {
      clientId: null,
    });
    expect(readComposerDraft('conv-1').files[0]?.phase).toBe('uploading');

    await flushMicrotasks();

    expect(useAuthStore.getState().user).toEqual(userB);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(readComposerDraft('conv-1').text).toBe('черновик B');
    expect(readComposerDraft('conv-1').files[0]?.phase).toBe('uploading');
    expect(signal?.aborted).toBe(false);
  });

  it('неудачный вход во время выхода не оставляет прежний аккаунт на экране', async () => {
    useAuthStore.setState({ user: userA, isAuthenticated: true, isLoading: false });
    const pendingLogout = deferred<void>();
    mockLogout.mockImplementationOnce(() => pendingLogout.promise);
    mockLoginRequest.mockRejectedValueOnce(new Error('Invalid'));
    mockGetMe.mockRejectedValue({ response: { status: 401 } });

    const leaving = useAuthStore.getState().logout();
    const entering = useAuthStore.getState().login('b@example.com', 'Secret1b');
    pendingLogout.resolve();
    await leaving;
    await expect(entering).rejects.toThrow('Invalid');

    expect(useAuthStore.getState().user).toBeNull();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });

  it('поздний выход не снимает признак сессии, пока новый вход читает профиль', async () => {
    useAuthStore.setState({ user: userA, isAuthenticated: true, isLoading: false });
    const pendingLogout = deferred<void>();
    const pendingMe = deferred<User>();
    mockLogout.mockImplementationOnce(() =>
      pendingLogout.promise.then(() => {
        clearSessionSignal();
      }),
    );
    mockLoginRequest.mockImplementationOnce(async () => {
      markSessionPresent();
    });
    mockGetMe.mockImplementationOnce(() => pendingMe.promise);

    const leaving = useAuthStore.getState().logout();
    const entering = useAuthStore.getState().login('b@example.com', 'Secret1b');
    pendingLogout.resolve();
    await leaving;
    await vi.waitFor(() => expect(useAuthStore.getState().profileUnread).toBe(true));
    expect(hasSessionSignal()).toBe(true);

    pendingMe.resolve(userB);
    await entering;
    expect(useAuthStore.getState().user).toEqual(userB);
  });

  it('устаревший вход отклоняется и не считается успехом формы', async () => {
    const pending = deferred<void>();
    mockLoginRequest.mockImplementationOnce(() => pending.promise);
    mockGetMe.mockResolvedValue(userB);

    const entering = useAuthStore.getState().login('b@example.com', 'Secret1b');
    const leaving = useAuthStore.getState().logout();
    markSessionPresent();
    pending.resolve();

    await expect(entering).rejects.toThrow('Сессия уже сменилась.');
    await leaving;
    expect(useAuthStore.getState().user).toBeNull();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
    expect(mockLogout).toHaveBeenCalled();
    expect(hasSessionSignal()).toBe(false);
  });

  it('устаревшая регистрация отклоняется и не считается успехом формы', async () => {
    const pending = deferred<void>();
    mockRegisterRequest.mockImplementationOnce(() => pending.promise);
    mockGetMe.mockResolvedValue(userB);

    const entering = useAuthStore.getState().register(registerB);
    const leaving = useAuthStore.getState().logout();
    pending.resolve();

    await expect(entering).rejects.toThrow('Сессия уже сменилась.');
    await leaving;
    expect(useAuthStore.getState().user).toBeNull();
    expect(useAuthStore.getState().isAuthenticated).toBe(false);
  });

  it('ТК-9: выход сразу обрывает загрузку и стирает черновик, не дожидаясь сервера', async () => {
    useAuthStore.setState({ user: userA, isAuthenticated: true, isLoading: false });
    mockUpload.mockResolvedValueOnce({
      id: 'media-ready',
      fileName: 'ready.txt',
      contentType: 'text/plain',
      sizeBytes: 4,
    });
    enqueueComposerFiles('conv-1', [new File(['file'], 'ready.txt', { type: 'text/plain' })], {
      clientId: null,
    });
    await vi.waitFor(() => expect(readComposerDraft('conv-1').files[0]?.phase).toBe('ready'));

    let signal: AbortSignal | undefined;
    mockUpload.mockImplementation((_file: unknown, options?: { signal?: AbortSignal }) => {
      signal = options?.signal;
      return new Promise(() => undefined);
    });
    writeComposerText('conv-1', 'текст черновика');
    enqueueComposerFiles(
      'conv-1',
      [
        new File(['file'], 'live.txt', { type: 'text/plain' }),
        new File(['file'], 'live-2.txt', { type: 'text/plain' }),
        new File(['file'], 'live-3.txt', { type: 'text/plain' }),
        new File(['file'], 'queued.txt', { type: 'text/plain' }),
      ],
      { clientId: null },
    );
    expect(readComposerDraft('conv-1').files.some((file) => file.phase === 'uploading')).toBe(true);
    expect(readComposerDraft('conv-1').files.some((file) => file.phase === 'queued')).toBe(true);
    expect(mockUpload).toHaveBeenCalledTimes(4);

    const pendingLogout = deferred<void>();
    mockLogout.mockImplementationOnce(() => pendingLogout.promise);

    const leaving = useAuthStore.getState().logout();
    await flushMicrotasks();

    expect(signal?.aborted).toBe(true);
    expect(mockUpload).toHaveBeenCalledTimes(4);
    expect(readComposerDraft('conv-1').text).toBe('');
    expect(readComposerDraft('conv-1').files).toEqual([]);

    pendingLogout.resolve();
    await leaving;
  });

  it('повтор профиля во время чтения входа не даёт позднему отказу снять уже открытую сессию', async () => {
    mockLoginRequest.mockResolvedValueOnce(undefined);
    const loginMe = deferred<User>();
    const retryMe = deferred<User>();
    let meCalls = 0;
    mockGetMe.mockImplementation(() => {
      meCalls += 1;
      if (meCalls === 1) return loginMe.promise;
      if (meCalls === 2) return retryMe.promise;
      return Promise.reject({ response: { status: 502 } });
    });

    const entering = useAuthStore.getState().login('b@example.com', 'Secret1b');
    await vi.waitFor(() => expect(useAuthStore.getState().profileUnread).toBe(true));

    useAuthStore.getState().retryProfile();
    retryMe.resolve(userB);
    await vi.waitFor(() => expect(useAuthStore.getState().user).toEqual(userB));

    loginMe.reject({ response: { status: 502 } });
    await entering.catch(() => undefined);
    await flushMicrotasks();

    expect(useAuthStore.getState().user).toEqual(userB);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(useAuthStore.getState().profileUnread).toBe(false);
  });

  it('повторный retryProfile не ставит гостя, если первое чтение уже открыло сессию', async () => {
    useAuthStore.setState({
      user: null,
      isAuthenticated: false,
      isLoading: false,
      profileUnread: true,
    });
    const firstMe = deferred<User>();
    const secondMe = deferred<User>();
    let meCalls = 0;
    mockGetMe.mockImplementation(() => {
      meCalls += 1;
      return meCalls === 1 ? firstMe.promise : secondMe.promise;
    });

    useAuthStore.getState().retryProfile();
    useAuthStore.getState().retryProfile();
    firstMe.resolve(userB);
    await vi.waitFor(() => expect(useAuthStore.getState().user).toEqual(userB));

    secondMe.reject({ response: { status: 502 } });
    await flushMicrotasks();

    expect(useAuthStore.getState().user).toEqual(userB);
    expect(useAuthStore.getState().isAuthenticated).toBe(true);
    expect(useAuthStore.getState().profileUnread).toBe(false);
  });
});
