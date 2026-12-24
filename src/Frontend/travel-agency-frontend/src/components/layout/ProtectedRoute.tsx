import { Outlet, Navigate, useLocation } from 'react-router-dom';
import { useAuthStore } from '@/store/authStore';
import { Button, Skeleton } from '@/components/ui';
import { allowsRole, type AppRole } from '@/domain/roles';
import { resolveReturnTo } from '@/utils/safeReturnTo';

interface ProtectedRouteProps {
  allowedRoles?: readonly AppRole[];
}

function AuthLoadingFallback() {
  return (
    <div
      role="status"
      aria-live="polite"
      aria-label="Проверка входа"
      className="flex min-h-[40vh] items-center justify-center p-8"
    >
      <div className="w-full max-w-md space-y-4">
        <Skeleton className="h-8 w-3/4" />
        <Skeleton className="h-4 w-full" />
        <Skeleton className="h-4 w-5/6" />
      </div>
    </div>
  );
}

function ProfileUnreadFallback() {
  const retryProfile = useAuthStore((state) => state.retryProfile);
  return (
    <div
      role="alert"
      className="mx-auto flex min-h-[40vh] max-w-lg flex-col items-center justify-center gap-4 px-4 py-16 text-center"
    >
      <h2 className="font-heading text-xl font-semibold text-dark">
        Не удалось прочитать профиль
      </h2>
      <p className="text-sm text-warm-gray">
        Вход уже выполнен, но данные пользователя не загрузились. Попробуйте ещё раз.
      </p>
      <Button type="button" onClick={() => retryProfile()}>
        Повторить
      </Button>
    </div>
  );
}

export default function ProtectedRoute({ allowedRoles }: ProtectedRouteProps) {
  const location = useLocation();
  const { isAuthenticated, isLoading, user, profileUnread } = useAuthStore();

  if (isLoading) {
    return <AuthLoadingFallback />;
  }

  if (profileUnread) {
    return <ProfileUnreadFallback />;
  }

  if (!isAuthenticated) {
    const requested = `${location.pathname}${location.search}`;
    const returnTo = encodeURIComponent(resolveReturnTo(requested));
    return <Navigate to={`/?auth=login&returnTo=${returnTo}`} replace />;
  }

  if (allowedRoles && user && !allowsRole(user.role, allowedRoles)) {
    return <Navigate to="/" replace />;
  }

  return <Outlet />;
}
