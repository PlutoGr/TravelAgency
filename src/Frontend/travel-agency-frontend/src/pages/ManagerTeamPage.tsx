import { PageTransition } from '@/components/common';
import { Card } from '@/components/ui';

/** Каркас раздела до экранов управления правами. */
export default function ManagerTeamPage() {
  return (
    <PageTransition>
      <h1 className="font-heading text-2xl font-bold text-dark sm:text-3xl">Менеджеры</h1>
      <Card className="mt-6 p-8 text-center">
        <p className="font-heading text-lg font-semibold text-dark">Список менеджеров</p>
        <p className="mt-2 text-sm text-warm-gray">
          Раздел открыт при праве «Управлять правами менеджеров».
        </p>
      </Card>
    </PageTransition>
  );
}
