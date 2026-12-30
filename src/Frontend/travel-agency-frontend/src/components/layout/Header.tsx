import { useState, useEffect, useRef } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { motion, AnimatePresence } from 'framer-motion';
import { Heart, Menu, X, LogOut, ChevronDown, type LucideIcon } from 'lucide-react';
import clsx from 'clsx';
import { isE164Phone } from '@/domain/siteSettings';
import { useAuthStore } from '@/store/authStore';
import { useUIStore } from '@/store/uiStore';
import { useFavoritesStore } from '@/store/favoritesStore';
import { usePublicSiteSettings } from '@/store/siteSettingsStore';
import { Button, Avatar } from '@/components/ui';
import { useChatUnread } from '@/components/chat/useChatUnread';
import { useUnreadStore } from '@/components/chat/unreadStore';
import { cabinetChrome, withMessageBadges, withShowcaseBadge } from './cabinetNav';
import { useShowcaseCounter } from '@/components/showcase/useShowcaseCounter';

const NAV_LINKS = [
  { label: 'Туры', href: '/tours' },
  { label: 'Отзывы', href: '/#reviews' },
  { label: 'Контакты', href: '/#contacts' },
] as const;

const SCROLL_THRESHOLD = 50;

export default function Header() {
  const [scrolled, setScrolled] = useState(false);
  const [dropdownOpen, setDropdownOpen] = useState(false);
  const dropdownRef = useRef<HTMLDivElement>(null);
  const navigate = useNavigate();
  const { pathname } = useLocation();

  const { user, isAuthenticated, isLoading, logout, profileUnread, retryProfile } = useAuthStore();
  useChatUnread(user?.role);
  const unread = useUnreadStore();
  const chrome = cabinetChrome(pathname, user?.role, user?.rights);
  const showcaseCount = useShowcaseCounter();
  const cabinetItems = withShowcaseBadge(withMessageBadges(chrome.items, user?.role, unread), showcaseCount);
  const menuHasUnread = cabinetItems.some((item) => (item.badge ?? 0) > 0);
  const { isMobileMenuOpen, toggleMobileMenu, closeMobileMenu, openAuthModal } =
    useUIStore();
  const favoriteCount = useFavoritesStore((s) => s.count);
  const siteSettings = usePublicSiteSettings();
  const siteName = siteSettings.siteName;
  const supportPhone = siteSettings.supportPhone?.trim() ?? '';
  const phoneIsCallable = isE164Phone(supportPhone);

  useEffect(() => {
    const handleScroll = () => setScrolled(window.scrollY > SCROLL_THRESHOLD);
    window.addEventListener('scroll', handleScroll, { passive: true });
    return () => window.removeEventListener('scroll', handleScroll);
  }, []);

  useEffect(() => {
    function handleClickOutside(e: MouseEvent) {
      if (dropdownRef.current && !dropdownRef.current.contains(e.target as Node)) {
        setDropdownOpen(false);
      }
    }
    document.addEventListener('mousedown', handleClickOutside);
    return () => document.removeEventListener('mousedown', handleClickOutside);
  }, []);

  function handleNavClick(href: string) {
    closeMobileMenu();
    navigate(href);
  }

  function handleLogout() {
    logout();
    setDropdownOpen(false);
    navigate('/');
  }

  function openCabinetPath(path: string) {
    navigate(path);
    setDropdownOpen(false);
    closeMobileMenu();
  }

  const fullName = user ? `${user.firstName} ${user.lastName}` : '';

  return (
    <header
      className={clsx(
        'fixed top-[var(--app-offset-top,0px)] left-0 right-0 z-40 transition-[background-color,box-shadow,backdrop-filter] duration-300',
        scrolled
          ? 'bg-white/80 backdrop-blur-lg shadow-header'
          : 'bg-transparent',
      )}
    >
      <div className="mx-auto flex h-16 max-w-7xl items-center justify-between px-4 lg:h-20 lg:px-8">
        {/* Logo */}
        <Link
          to="/"
          className="cursor-pointer font-heading text-xl font-bold text-primary lg:text-2xl"
          onClick={closeMobileMenu}
        >
          {siteName}
        </Link>

        {/* Desktop Nav */}
        <nav className="hidden items-center gap-8 md:flex">
          {NAV_LINKS.map((link) =>
            link.href.includes('#') ? (
              <Link
                key={link.href}
                to={link.href}
                className="cursor-pointer font-medium text-dark/70 transition-colors hover:text-primary"
              >
                {link.label}
              </Link>
            ) : (
              <button
                key={link.href}
                onClick={() => handleNavClick(link.href)}
                className="cursor-pointer font-medium text-dark/70 transition-colors hover:text-primary"
              >
                {link.label}
              </button>
            ),
          )}
        </nav>

        {/* Right Side */}
        <div className="hidden items-center gap-3 md:flex">
          {supportPhone ? (
            phoneIsCallable ? (
              <a href={`tel:${supportPhone}`} className="cursor-pointer text-sm font-medium text-dark/70 hover:text-primary">
                {supportPhone}
              </a>
            ) : (
              <span className="text-sm font-medium text-dark/70">{supportPhone}</span>
            )
          ) : null}
          <Link
            to="/dashboard/favorites"
            className="relative cursor-pointer rounded-full p-2 text-dark/70 transition-colors hover:bg-sand hover:text-primary"
          >
            <Heart size={20} />
            {favoriteCount > 0 && (
              <motion.span
                initial={{ scale: 0 }}
                animate={{ scale: 1 }}
                className="absolute -right-0.5 -top-0.5 flex h-4.5 w-4.5 items-center justify-center rounded-full bg-terracotta text-[10px] font-bold text-white"
              >
                {favoriteCount}
              </motion.span>
            )}
          </Link>

          {isAuthenticated && user ? (
            <div className="relative" ref={dropdownRef}>
              <button
                onClick={() => setDropdownOpen(!dropdownOpen)}
                className="flex cursor-pointer items-center gap-2 rounded-full py-1 pl-1 pr-3 transition-colors hover:bg-sand"
              >
                <Avatar name={fullName} src={user.avatar} size="sm" />
                <span className="max-w-[120px] truncate text-sm font-medium text-dark">
                  {user.firstName}
                </span>
                <ChevronDown
                  size={14}
                  className={clsx(
                    'text-warm-gray transition-transform',
                    dropdownOpen && 'rotate-180',
                  )}
                />
              </button>

              <AnimatePresence>
                {dropdownOpen && (
                  <motion.div
                    initial={{ opacity: 0, y: 8 }}
                    animate={{ opacity: 1, y: 0 }}
                    exit={{ opacity: 0, y: 8 }}
                    transition={{ duration: 0.15 }}
                    role="group"
                    aria-label="Меню кабинета"
                    className="absolute right-0 top-full mt-2 w-56 overflow-hidden rounded-[16px] border border-sand bg-white py-2 shadow-card"
                  >
                    <div className="border-b border-sand px-4 pb-2 pt-1">
                      <p className="truncate text-sm font-semibold text-dark">
                        {fullName}
                      </p>
                      <p className="truncate text-xs text-warm-gray">
                        {user.email}
                      </p>
                    </div>

                    <div className="py-1">
                      {cabinetItems.map((item) => (
                        <DropdownLink
                          key={item.path}
                          icon={item.icon}
                          label={item.label}
                          badge={item.badge}
                          onClick={() => openCabinetPath(item.path)}
                        />
                      ))}
                    </div>

                    {chrome.otherSections.length > 0 && (
                      <div className="border-t border-sand py-1">
                        <p className="px-4 pb-1 pt-1 text-xs font-medium text-warm-gray">
                          Другие разделы
                        </p>
                        {chrome.otherSections.map((item) => (
                          <DropdownLink
                            key={item.path}
                            icon={item.icon}
                            label={item.label}
                            onClick={() => openCabinetPath(item.path)}
                          />
                        ))}
                      </div>
                    )}

                    <div className="border-t border-sand pt-1">
                      <DropdownLink
                        icon={LogOut}
                        label="Выход"
                        onClick={handleLogout}
                        danger
                      />
                    </div>
                  </motion.div>
                )}
              </AnimatePresence>
            </div>
          ) : profileUnread ? (
            <Button size="sm" isLoading={isLoading} onClick={() => retryProfile()}>
              Повторить
            </Button>
          ) : (
            <Button
              size="sm"
              onClick={() => openAuthModal('login')}
            >
              Войти
            </Button>
          )}
        </div>

        {/* Mobile Controls */}
        <div className="flex items-center gap-2 md:hidden">
          <Link
            to="/dashboard/favorites"
            className="relative cursor-pointer rounded-full p-2 text-dark/70"
          >
            <Heart size={20} />
            {favoriteCount > 0 && (
              <span className="absolute -right-0.5 -top-0.5 flex h-4 w-4 items-center justify-center rounded-full bg-terracotta text-[10px] font-bold text-white">
                {favoriteCount}
              </span>
            )}
          </Link>
          <button
            type="button"
            aria-label="Меню"
            aria-expanded={isMobileMenuOpen}
            onClick={toggleMobileMenu}
            className="relative cursor-pointer rounded-full p-2 text-dark/70 transition-colors hover:bg-sand"
          >
            {isMobileMenuOpen ? <X size={22} /> : <Menu size={22} />}
            {!isMobileMenuOpen && menuHasUnread && (
              <span className="absolute right-1.5 top-1.5 h-2 w-2 rounded-full bg-terracotta" aria-hidden />
            )}
          </button>
        </div>
      </div>

      {/* Mobile Menu */}
      <AnimatePresence>
        {isMobileMenuOpen && (
          <motion.div
            initial={{ opacity: 0, height: 0 }}
            animate={{ opacity: 1, height: '100dvh' }}
            exit={{ opacity: 0, height: 0 }}
            transition={{ duration: 0.3, ease: 'easeInOut' }}
            className="fixed inset-0 top-[calc(4rem+var(--app-offset-top,0px))] z-30 overflow-y-auto bg-white md:hidden"
          >
            <nav className="flex flex-col gap-2 p-6">
              {supportPhone ? (
                phoneIsCallable ? (
                  <a href={`tel:${supportPhone}`} className="cursor-pointer rounded-xl px-4 py-3 text-lg font-medium text-primary">
                    {supportPhone}
                  </a>
                ) : (
                  <span className="rounded-xl px-4 py-3 text-lg font-medium text-primary">{supportPhone}</span>
                )
              ) : null}
              {NAV_LINKS.map((link) =>
                link.href.includes('#') ? (
                  <Link
                    key={link.href}
                    to={link.href}
                    onClick={closeMobileMenu}
                    className="cursor-pointer rounded-xl px-4 py-3 text-left text-lg font-medium text-dark transition-colors hover:bg-sand"
                  >
                    {link.label}
                  </Link>
                ) : (
                  <button
                    key={link.href}
                    onClick={() => handleNavClick(link.href)}
                    className="cursor-pointer rounded-xl px-4 py-3 text-left text-lg font-medium text-dark transition-colors hover:bg-sand"
                  >
                    {link.label}
                  </button>
                ),
              )}

              <div className="my-4 h-px bg-sand" />

              {isAuthenticated && user ? (
                <>
                  <div className="mb-2 flex items-center gap-3 px-4">
                    <Avatar name={fullName} src={user.avatar} size="md" />
                    <div>
                      <p className="font-semibold text-dark">{fullName}</p>
                      <p className="text-sm text-warm-gray">{user.email}</p>
                    </div>
                  </div>
                  <div role="group" aria-labelledby="cabinet-menu-title" className="flex flex-col gap-2">
                    <p id="cabinet-menu-title" className="px-4 font-heading text-sm font-semibold text-dark/70">
                      {chrome.title}
                    </p>
                    {cabinetItems.map((item) => (
                      <button
                        key={item.path}
                        onClick={() => openCabinetPath(item.path)}
                        className="flex w-full cursor-pointer items-center gap-3 rounded-xl px-4 py-3 text-left text-lg font-medium text-dark transition-colors hover:bg-sand"
                      >
                        <span className="min-w-0 flex-1">{item.label}</span>
                        {(item.badge ?? 0) > 0 && (
                          <span className="inline-flex min-w-5 items-center justify-center rounded-full bg-terracotta px-1.5 text-xs font-semibold text-white" aria-hidden>
                            {item.badge}
                          </span>
                        )}
                      </button>
                    ))}
                    {chrome.otherSections.length > 0 && (
                      <>
                        <p className="mt-2 px-4 font-heading text-sm font-semibold text-dark/70">
                          Другие разделы
                        </p>
                        {chrome.otherSections.map((item) => (
                          <button
                            key={item.path}
                            onClick={() => openCabinetPath(item.path)}
                            className="w-full cursor-pointer rounded-xl px-4 py-3 text-left text-lg font-medium text-primary transition-colors hover:bg-sand"
                          >
                            {item.label}
                          </button>
                        ))}
                      </>
                    )}
                    <button
                      onClick={() => {
                        handleLogout();
                        closeMobileMenu();
                      }}
                      className="w-full cursor-pointer rounded-xl px-4 py-3 text-left text-lg font-medium text-red-500 transition-colors hover:bg-red-50"
                    >
                      Выход
                    </button>
                  </div>
                </>
              ) : profileUnread ? (
                <Button
                  fullWidth
                  isLoading={isLoading}
                  onClick={() => {
                    closeMobileMenu();
                    retryProfile();
                  }}
                >
                  Повторить
                </Button>
              ) : (
                <Button
                  fullWidth
                  onClick={() => {
                    closeMobileMenu();
                    openAuthModal('login');
                  }}
                >
                  Войти
                </Button>
              )}
            </nav>
          </motion.div>
        )}
      </AnimatePresence>
    </header>
  );
}

function DropdownLink({
  icon: Icon,
  label,
  badge = 0,
  onClick,
  danger = false,
}: {
  icon: LucideIcon;
  label: string;
  badge?: number;
  onClick: () => void;
  danger?: boolean;
}) {
  return (
    <button
      onClick={onClick}
      className={clsx(
        'flex w-full cursor-pointer items-center gap-3 px-4 py-2 text-sm transition-colors',
        danger
          ? 'text-red-500 hover:bg-red-50'
          : 'text-dark/80 hover:bg-sand hover:text-primary',
      )}
    >
      <Icon size={16} />
      <span className="min-w-0 flex-1 text-left">{label}</span>
      {badge > 0 && (
        <span className="inline-flex min-w-5 items-center justify-center rounded-full bg-terracotta px-1.5 text-[11px] font-semibold text-white" aria-hidden>
          {badge > 99 ? '99+' : badge}
        </span>
      )}
    </button>
  );
}
