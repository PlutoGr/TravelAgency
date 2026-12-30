import { Link, useLocation } from 'react-router-dom';
import { ShieldOff } from 'lucide-react';
import { PageTransition } from '@/components/common';
import { Button, Card } from '@/components/ui';
import { RIGHTS_GRANT_HINT } from '@/domain/rights';

const SECTION_BY_PREFIX: { prefix: string; title: string }[] = [
  { prefix: '/manager/managers', title: 'Менеджеры' },
  { prefix: '/manager/showcase', title: 'Витрина' },
  { prefix: '/admin/users', title: 'Пользователи' },
  { prefix: '/admin/settings', title: 'Настройки сайта' },
  { prefix: '/admin/messages', title: 'Сообщения' },
  { prefix: '/admin', title: 'Администрирование' },
];

function sectionTitleForPath(pathname: string): string {
  return SECTION_BY_PREFIX.find((item) => pathname === item.prefix || pathname.startsWith(`${item.prefix}/`))
    ?.title ?? 'этот раздел';
}

export default function NoAccessPage({ section }: { section?: string }) {
  const { pathname } = useLocation();
  const title = section ?? sectionTitleForPath(pathname);

  return (
    <PageTransition>
      <div className="flex min-h-[40vh] items-center justify-center">
        <Card className="w-full max-w-xl p-8 text-center">
          <div className="mx-auto mb-4 flex h-14 w-14 items-center justify-center rounded-full bg-sand">
            <ShieldOff className="h-7 w-7 text-primary" aria-hidden />
          </div>
          <h1 className="font-heading text-2xl font-bold text-dark">Нет доступа к этому разделу</h1>
          <p className="mt-3 text-sm text-warm-gray">
            Раздел «{title}» вам не включён. {RIGHTS_GRANT_HINT}
          </p>
          <div className="mt-6">
            <Link to="/manager">
              <Button>На дашборд</Button>
            </Link>
          </div>
        </Card>
      </div>
    </PageTransition>
  );
}
