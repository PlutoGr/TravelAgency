import { lazy, Suspense, useEffect, type ReactElement } from 'react';
import { BrowserRouter, Routes, Route, useParams } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { Toaster } from 'react-hot-toast';
import { setAuthSessionHandler } from '@/api/client';
import { afterSessionEstablished } from '@/store/authIntent';
import { useAuthStore } from '@/store/authStore';
import {
  PublicLayout,
  DashboardLayout,
  ManagerLayout,
  AdminLayout,
  ProtectedRoute,
  RightsRoute,
  AuthModal,
  AuthRedirectHandler,
  ScrollToTop,
} from '@/components/layout';
import {
  ADMIN_AREA_ROLES,
  MANAGER_AREA_ROLES,
  MANAGER_ROUTE_DEFS,
} from '@/routes/staffRoutes';
import {
  canOpenAdminCabinet,
  canOpenAdminMessages,
  canOpenManagers,
  canOpenShowcase,
  canOpenSiteSettings,
  canOpenUsers,
} from '@/domain/rights';
import { Skeleton } from '@/components/ui';
import AdminSectionPage from '@/pages/AdminSectionPage';
import AdminSiteSettingsPage from '@/pages/AdminSiteSettingsPage';
import AdminUserCardPage from '@/pages/AdminUserCardPage';
import AdminUsersPage from '@/pages/AdminUsersPage';

const HomePage = lazy(() => import('@/pages/HomePage'));
const TourCatalogPage = lazy(() => import('@/pages/TourCatalogPage'));
const TourDetailPage = lazy(() => import('@/pages/TourDetailPage'));

const DashboardPage = lazy(() => import('@/pages/DashboardPage'));
const MyBookingsPage = lazy(() => import('@/pages/MyBookingsPage'));
const BookingDetailPage = lazy(() => import('@/pages/BookingDetailPage'));
const ProfilePage = lazy(() => import('@/pages/ProfilePage'));
const FavoritesPage = lazy(() => import('@/pages/FavoritesPage'));
const MessagesPage = lazy(() => import('@/pages/MessagesPage'));

const ManagerDashboardPage = lazy(() => import('@/pages/ManagerDashboardPage'));
const ManagerBookingsPage = lazy(() => import('@/pages/ManagerBookingsPage'));
const ManagerBookingDetailPage = lazy(() => import('@/pages/ManagerBookingDetailPage'));
const ManagerToursPage = lazy(() => import('@/pages/ManagerToursPage'));
const TourWizardPage = lazy(() => import('@/pages/TourWizardPage'));
const ManagerClientsPage = lazy(() => import('@/pages/ManagerClientsPage'));
const ManagerClientCardPage = lazy(() => import('@/pages/ManagerClientCardPage'));
const ManagerTeamPage = lazy(() => import('@/pages/ManagerTeamPage'));
const ManagerTeamCardPage = lazy(() => import('@/pages/ManagerTeamCardPage'));
const ManagerShowcasePage = lazy(() => import('@/pages/ManagerShowcasePage'));

const NotFoundPage = lazy(() => import('@/pages/NotFoundPage'));
const NewPasswordPage = lazy(() => import('@/pages/account/NewPasswordPage'));
const ConfirmEmailPage = lazy(() => import('@/pages/account/ConfirmEmailPage'));
const CancelEmailPage = lazy(() => import('@/pages/account/CancelEmailPage'));

function ManagerTeamCardRoute() {
  const { userId = '' } = useParams();
  return <ManagerTeamCardPage key={userId} />;
}

function AdminUserCardRoute() {
  const { userId = '' } = useParams();
  return <AdminUserCardPage key={userId} />;
}

function managerRouteElement(path: string): ReactElement | null {
  switch (path) {
    case 'manager':
      return <ManagerDashboardPage />;
    case 'manager/bookings':
      return <ManagerBookingsPage />;
    case 'manager/messages':
      return <MessagesPage />;
    case 'manager/bookings/:id':
      return <ManagerBookingDetailPage />;
    case 'manager/tours/new':
    case 'manager/tours/:tourId':
      return <TourWizardPage />;
    case 'manager/tours':
      return <ManagerToursPage />;
    case 'manager/clients':
      return <ManagerClientsPage />;
    case 'manager/clients/:id':
      return <ManagerClientCardPage />;
    case 'manager/managers':
      return <ManagerTeamPage />;
    case 'manager/managers/:userId':
      return <ManagerTeamCardRoute />;
    case 'manager/showcase':
      return <ManagerShowcasePage />;
    default:
      return null;
  }
}

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 5 * 60 * 1000,
      retry: 1,
    },
  },
});

function PageFallback() {
  return (
    <div className="flex min-h-[40vh] items-center justify-center p-8">
      <div className="w-full max-w-md space-y-4">
        <Skeleton className="h-8 w-3/4" />
        <Skeleton className="h-4 w-full" />
        <Skeleton className="h-4 w-5/6" />
      </div>
    </div>
  );
}

export function AppRoutes() {
  return (
    <Suspense fallback={<PageFallback />}>
      <Routes>
        {/* Public Routes */}
        <Route element={<PublicLayout />}>
          <Route index element={<HomePage />} />
          <Route path="tours" element={<TourCatalogPage />} />
          <Route path="tours/:id" element={<TourDetailPage />} />
          <Route path="account/password/new" element={<NewPasswordPage />} />
          <Route path="account/email/confirm" element={<ConfirmEmailPage />} />
          <Route path="account/email/cancel" element={<CancelEmailPage />} />
        </Route>

        {/* Client Dashboard */}
        <Route element={<ProtectedRoute allowedRoles={['client', 'manager', 'admin']} />}>
          <Route element={<DashboardLayout />}>
            <Route path="dashboard" element={<DashboardPage />} />
            <Route path="dashboard/bookings" element={<MyBookingsPage />} />
            <Route path="dashboard/bookings/:id" element={<BookingDetailPage />} />
            <Route path="dashboard/profile" element={<ProfilePage />} />
            <Route path="dashboard/favorites" element={<FavoritesPage />} />
            <Route path="dashboard/messages" element={<MessagesPage />} />
          </Route>
        </Route>

        {/* Панель менеджера: админ проходит по иерархии ролей. */}
        <Route element={<ProtectedRoute allowedRoles={MANAGER_AREA_ROLES} />}>
          <Route element={<ManagerLayout />}>
            {MANAGER_ROUTE_DEFS.filter(
              (route) => !route.path.startsWith('manager/managers') && route.path !== 'manager/showcase',
            ).map((route) => (
              <Route key={route.path} path={route.path} element={managerRouteElement(route.path)} />
            ))}
            <Route element={<RightsRoute allow={canOpenManagers} section="Менеджеры" />}>
              <Route path="manager/managers" element={<ManagerTeamPage />} />
              <Route path="manager/managers/:userId" element={<ManagerTeamCardRoute />} />
            </Route>
            <Route element={<RightsRoute allow={canOpenShowcase} section="Витрина" />}>
              <Route path="manager/showcase" element={<ManagerShowcasePage />} />
            </Route>
          </Route>
        </Route>

        {/* Администрирование: роль пускает менеджера и администратора, пункт решает право. */}
        <Route element={<ProtectedRoute allowedRoles={ADMIN_AREA_ROLES} />}>
          <Route element={<AdminLayout />}>
            <Route element={<RightsRoute allow={canOpenAdminCabinet} section="Администрирование" />}>
              <Route path="admin" element={<AdminSectionPage />} />
            </Route>
            <Route element={<RightsRoute allow={canOpenUsers} section="Пользователи" />}>
              <Route path="admin/users" element={<AdminUsersPage />} />
              <Route path="admin/users/:userId" element={<AdminUserCardRoute />} />
            </Route>
            <Route element={<RightsRoute allow={(role) => canOpenAdminMessages(role)} section="Сообщения" />}>
              <Route path="admin/messages" element={<MessagesPage />} />
            </Route>
            <Route element={<RightsRoute allow={canOpenSiteSettings} section="Настройки сайта" />}>
              <Route path="admin/settings" element={<AdminSiteSettingsPage />} />
            </Route>
          </Route>
        </Route>

        {/* 404 */}
        <Route path="*" element={<PublicLayout />}>
          <Route path="*" element={<NotFoundPage />} />
        </Route>
      </Routes>
    </Suspense>
  );
}

export default function App() {
  const checkAuth = useAuthStore((s) => s.checkAuth);
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);

  useEffect(() => {
    setAuthSessionHandler(() => {
      useAuthStore.getState().markSessionExpired();
    });
    return () => setAuthSessionHandler(null);
  }, []);

  useEffect(() => {
    checkAuth();
  }, [checkAuth]);

  useEffect(() => {
    if (!isAuthenticated) return;
    let cancelled = false;
    void afterSessionEstablished(() => cancelled);
    return () => {
      cancelled = true;
    };
  }, [isAuthenticated]);

  return (
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <ScrollToTop />
        <AuthRedirectHandler />
        <AppRoutes />
        <AuthModal />
      </BrowserRouter>
      <Toaster
        position="top-right"
        toastOptions={{
          duration: 4000,
          style: {
            borderRadius: '12px',
            background: '#1A1A2E',
            color: '#fff',
            fontSize: '14px',
            padding: '12px 16px',
          },
          success: {
            iconTheme: {
              primary: '#8B9E6B',
              secondary: '#fff',
            },
          },
          error: {
            iconTheme: {
              primary: '#ef4444',
              secondary: '#fff',
            },
          },
        }}
      />
    </QueryClientProvider>
  );
}
