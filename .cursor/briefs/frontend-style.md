# Frontend style
The current site, for every frontend slice. Facts from `src/Frontend/travel-agency-frontend`. If the code and this page disagree, the code wins; a change to the palette, type, shared chrome or these breakpoints updates this page in the same PR. Not a role brief. How to apply it: [developer](developer.md).

Tailwind 4. Tokens live in `@theme` in `src/index.css`. There is no `tailwind.config`.

## Palette
- Primary `#2C5282`, light `#3B6BA5`, dark `#1E3A5F`.
- Terracotta `#C67A5C`, light `#D4956F`, dark `#A8624A`. Accent, not the default action.
- Olive `#8B9E6B`, light `#A3B584`, dark `#6F8054`.
- Sand `#F5F0E8` (borders, wells, skeletons). Cream `#FDF8F0` (cabinet main). Warm white `#FEFCF9` (page). Warm gray `#9CA3AF` (secondary text). Dark `#1A1A2E` (text), dark-light `#2D2D44`.
- Radius: 12px buttons, inputs, menu items and small chips; 16px cards, panels, popovers and the cabinet sidebar; 20px modals and the search bar; 28px only visiting cards and profile panels; circle for avatars, icons and pill switches. No other values. In the cabinet, 16px is written `rounded-[16px]`. Shadows: `shadow-card`, `shadow-card-hover`, `shadow-header`, `shadow-button`, `shadow-modal`.

## Typography
- Body: Inter (`font-sans`) on warm white, color dark. Loaded from Google Fonts in `index.html`.
- Headings, buttons, avatar initials: Montserrat (`font-heading`).
- Secondary copy is `text-sm text-warm-gray`. Muted navigation is `text-dark/60` or `text-dark/70`.

## Shared components
Import from `@/components/ui`: Button (`primary`, `secondary`, `terracotta`, `ghost`, `danger`, `ink`; sizes `sm`/`md`/`lg`), Input (floating label), Select, Badge, Card (white, radius 16, `shadow-card`), Modal, Tabs, Avatar (photo or initials), Skeleton, CloseButton, RangeSlider, StarRating.
Icons are `lucide-react`. Class names use `clsx`. Buttons, cards and the sidebar use `framer-motion`.
Public and shared fields use `Input`. Manager editors use `components/manager/FormField` (label above, `text-xs text-warm-gray`, same radius and focus ring).
Do not add a second button, card, field or avatar.

## Spacing
- Public header inner row: `max-w-7xl`, `px-4 lg:px-8`.
- Cabinet main: `bg-cream p-4 lg:py-8 lg:pr-8 lg:pl-4`. Below `lg` the padding stays `p-4`. On `/dashboard/messages`, `/manager/messages` and `/admin/messages` the main has no padding and does not scroll; the messages section fills the remaining area.
- Sidebar, from `lg` (1024px): a separate white panel, `w-64`, radius 16px (`lg:rounded-[16px]`), `shadow-card`, inset 16px from the header, the left edge and the bottom (`lg:my-4 lg:ml-4`). No full-height right border. Cream shows in that inset; the 16px to the right of the panel is the main `lg:pl-4`, so the content block keeps the same width it had beside the old column. The cabinet shell is `lg:h-dvh`; from `lg` the main column scrolls, and the panel scrolls on its own if the menu is taller than the viewport. Items stay `rounded-xl px-3 py-2.5`, gap `gap-1`. Below `lg` there is no panel.
- Repeated stacks use `gap-3`, `gap-4` or `gap-6`.

## Cabinet and navigation
- Public: `PublicLayout` — fixed `Header`, optional `SiteBanner`, main, `Footer`.
- One function, `cabinetChrome` in `cabinetNav.ts`, takes the pathname and the role and returns the column title, the current cabinet items and the «Другие разделы» block. `Header`, `DashboardLayout`, `ManagerLayout` and `AdminLayout` read it. The header has no list of its own.
- Client column title «Личный кабинет»: Главная `/dashboard`, Мои бронирования, Избранное, Профиль. «Сообщения» `/dashboard/messages` is in this list for a client and when the role is unknown, and is omitted for a manager and an admin. «Избранное» is only in this list. The header heart stays for every role and for a guest and is not a cabinet item.
- Manager column title «Панель менеджера»: Дашборд `/manager`, Бронирования, Сообщения `/manager/messages`, Туры, Клиенты.
- Admin column title «Администрирование»: Пользователи `/admin/users`, Сообщения `/admin/messages`, Настройки сайта `/admin/settings`.
- «Другие разделы» lists the other cabinets this role can already open, except the current cabinet, in this order: «Личный кабинет» `/dashboard`, «Панель менеджера» `/manager` (manager and above), «Администрирование» `/admin` (admin). An empty block is not shown. The same block is in the column and in the header menu (the profile dropdown and the burger). «Выход» is only in the header menu.
- One path has one icon. «Главная» and «Личный кабинет» share the `/dashboard` icon. «Дашборд» and «Панель менеджера» share the `/manager` icon, and that icon is not the `/dashboard` icon.
- The three cabinets use the same `Sidebar` and the same fixed `Header` (`z-40`, `h-16 lg:h-20`). Content starts below it: `pt-16 lg:pt-20`. From `lg` the sidebar is the inset 16px panel described in Spacing. Below `md` the header burger shows the cabinet items, «Другие разделы» and «Выход». From `md` to `lg` there is no column and no burger: the cabinet opens from the profile dropdown. Public nav links show from `md`. On a phone, an open dialog in «Сообщения» hides the site header and uses the full window height.
- Header and sidebar are shared chrome. Change them when the task names them, or when the touched screen collides with them (content under the fixed header). Do not restyle them otherwise.

## Short cards
`ClientShortCard` and `ManagerShortCard` share `ShortCardShell`. On every width it is one centered modal: a full-page backdrop and, on it, only the card. The backdrop is a light tint of `dark` plus a modest `backdrop-filter: blur(8px)` (class `short-card-backdrop`). When blur is unavailable, only the solid tint remains. There is no outer title strip and no glass around the card. The close control (`CloseButton` variant `onPhoto`) sits inside the card, top-right on the firefly header. The card face is warm white with radius 28px and the firefly night-forest header (`/profile/card-header-fireflies.jpg`). The photo reaches the outer edge and the top corners and is clipped by that radius. There is no sand or white rim on the face, on the profile визитка (the same face, without this shell), or on the short-card loading and error states. The shell keeps `shadow-modal`. The avatar keeps `ring-4 ring-warm-white`. A short card has `max-w-[440px]`, margins, a max-height and scroll inside. Profile pages do not use this shell, this backdrop or glass.

## Empty, loading, error
- There is no shared empty component. The repeated empty block is centered, about `min-h-[40vh]`: a round `bg-sand` icon well, a `font-heading` title, `text-sm text-warm-gray`, one action.
- Loading is `Skeleton` (`animate-pulse bg-sand`). A list repeats card skeletons (the tour grid uses six).
- A missing or failed tour photo is a `bg-sand` block in the same frame as the photo (`ResponsiveTourImage`; gallery frame 16:9). The same screen does not use a second placeholder.
- A render error is `PageErrorBoundary`: `role="alert"`, heading «Не удалось показать страницу», a reload `Button`.
- Toasts are `react-hot-toast`. Modal overlay is blur, except the profile dialog, which uses a solid overlay.

## Mobile
Default Tailwind breakpoints. The cabinet column switches at `lg` (1024px). The header, the public nav and the profile dropdown switch at `md` (768px). Below `md` the cabinet is in the header burger; there is no floating button and no drawer. From `md` to `lg` the column is hidden and the cabinet stays in the profile dropdown. Header height 16→20 switches at `lg`. Cabinet padding stays `p-4` below `lg`; from `lg` it is `py-8 pr-8 pl-4` (the smaller left padding is the gap beside the sidebar panel). The messages routes drop that padding and fill the remaining height; below `md` an open dialog also hides the site header. Short cards do not switch: the same centered modal on desktop and on a phone, with margins and scroll inside the card. No right panel and no bottom sheet. Catalog grids are 1 column, then 2 at `sm`, 3 at `lg`.
