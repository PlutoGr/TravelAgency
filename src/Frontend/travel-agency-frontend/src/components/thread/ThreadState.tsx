import type { ReactNode } from 'react';
import { MessageCircle } from 'lucide-react';
import { Button, Skeleton } from '@/components/ui';

export function ThreadLoading() {
  return (
    <div className="flex min-h-0 flex-1 flex-col gap-3 overflow-y-auto p-4" aria-hidden>
      <Skeleton className="h-10 w-2/3 self-end rounded-[16px]" />
      <Skeleton className="h-16 w-3/4 rounded-[16px]" />
      <Skeleton className="h-10 w-1/2 self-end rounded-[16px]" />
    </div>
  );
}

export function ThreadEmpty({
  title,
  text,
  action,
}: {
  title: string;
  text: string;
  action?: ReactNode;
}) {
  return (
    <div className="flex min-h-[30vh] flex-1 flex-col items-center justify-center overflow-y-auto px-6 py-10 text-center">
      <span className="mb-3 flex h-12 w-12 items-center justify-center rounded-full bg-sand text-warm-gray">
        <MessageCircle size={22} aria-hidden />
      </span>
      <p className="font-heading text-base font-semibold text-dark">{title}</p>
      <p className="mt-1 max-w-sm text-sm text-warm-gray">{text}</p>
      {action}
    </div>
  );
}

export function ThreadError({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <div role="alert" className="flex min-h-[30vh] flex-1 flex-col items-center justify-center gap-3 overflow-y-auto px-6 text-center">
      <p className="font-heading text-base font-semibold text-dark">{message}</p>
      {onRetry && (
        <Button type="button" variant="secondary" size="sm" onClick={onRetry}>
          Повторить
        </Button>
      )}
    </div>
  );
}
