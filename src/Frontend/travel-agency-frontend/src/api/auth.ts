import { apiClient } from './client';
import type {
  LoginRequest,
  RegisterRequest,
  UpdateProfileRequest,
  User,
} from '@/types';

/** Backend DTO: user profile */
type UserProfileDto = {
  id: string;
  email: string;
  firstName: string;
  lastName: string;
  phone?: string | null;
  role: string;
  createdAt: string;
  avatarUrl?: string | null;
};

export type UserRole = 'client' | 'manager' | 'admin';

/**
 * POST входа уже записал куку, а профиль по ней не принят.
 * `current`: эта попытка всё ещё владеет кукой. Иначе куку успел сменить более новый вход.
 */
export class SignInCookieError extends Error {
  readonly cookieReplaced = true as const;
  readonly current: boolean;
  override readonly cause: unknown;

  constructor(cause: unknown, current: boolean) {
    super('Профиль после входа не прочитан');
    this.name = 'SignInCookieError';
    this.cause = cause;
    this.current = current;
  }
}

let cookieSerial = 0;

export function resetAuthCookieSerialForTests(): void {
  cookieSerial = 0;
}

/** Maps backend UserProfileDto to User. */
export function mapUserProfileDtoToUser(dto: UserProfileDto): User {
  return {
    id: dto.id,
    email: dto.email,
    firstName: dto.firstName,
    lastName: dto.lastName,
    phone: dto.phone ?? '',
    avatar: dto.avatarUrl ?? undefined,
    role: dto.role.toLowerCase() as UserRole,
    createdAt: dto.createdAt,
  };
}

async function userAfterSessionCookie(): Promise<User> {
  const serial = ++cookieSerial;
  try {
    const user = await getMe();
    if (serial !== cookieSerial) throw new SignInCookieError(new Error('сессия сменена'), false);
    return user;
  } catch (error) {
    if (error instanceof SignInCookieError) throw error;
    throw new SignInCookieError(error, serial === cookieSerial);
  }
}

export async function login(
  data: LoginRequest,
): Promise<{ user: User }> {
  await apiClient.post('/auth/login', data);
  return { user: await userAfterSessionCookie() };
}

export async function register(
  data: RegisterRequest,
): Promise<{ user: User }> {
  await apiClient.post('/auth/register', data);
  return { user: await userAfterSessionCookie() };
}

export async function logout(): Promise<void> {
  try {
    await apiClient.post('/auth/logout', {});
  } finally {
    // Always clear local state even if API call fails
  }
}

export async function getMe(): Promise<User> {
  const { data } = await apiClient.get<UserProfileDto>('/auth/me');
  return mapUserProfileDtoToUser(data);
}

export async function updateProfile(data: UpdateProfileRequest): Promise<User> {
  const payload: UpdateProfileRequest = {};
  if (data.firstName !== undefined) payload.firstName = data.firstName;
  if (data.lastName !== undefined) payload.lastName = data.lastName;
  if (data.phone !== undefined) payload.phone = data.phone;

  const { data: dto } = await apiClient.patch<UserProfileDto>(
    '/auth/me',
    payload,
  );
  return mapUserProfileDtoToUser(dto);
}

export async function uploadAvatar(file: File): Promise<User> {
  const body = new FormData();
  body.append('file', file);
  const { data } = await apiClient.postForm<UserProfileDto>('/auth/me/avatar', body);
  return mapUserProfileDtoToUser(data);
}

export async function deleteAvatar(): Promise<User> {
  const { data } = await apiClient.delete<UserProfileDto>('/auth/me/avatar');
  return mapUserProfileDtoToUser(data);
}
