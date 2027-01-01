import { useId, type ReactNode } from 'react';
import { ChevronDown } from 'lucide-react';
import clsx from 'clsx';

interface FilterGroupProps {
  title: string;
  summary: string;
  expanded: boolean;
  onToggle: () => void;
  children: ReactNode;
}

export default function FilterGroup({ title, summary, expanded, onToggle, children }: FilterGroupProps) {
  const panelId = useId();

  return (
    <section className="min-w-0">
      <button
        type="button"
        aria-expanded={expanded}
        aria-controls={panelId}
        onClick={onToggle}
        className={clsx(
          'flex min-h-11 w-full items-center justify-between gap-3 rounded-[12px] border px-3 py-2 text-left',
          'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary',
          expanded ? 'border-primary bg-primary/5' : 'border-sand bg-white hover:border-warm-gray',
        )}
      >
        <span className="min-w-0">
          <span className="block text-xs font-medium text-primary">{title}</span>
          <span className="block truncate text-sm text-dark">{summary}</span>
        </span>
        <ChevronDown
          size={18}
          className={clsx('shrink-0 text-warm-gray transition-transform', expanded && 'rotate-180')}
        />
      </button>
      <div id={panelId} hidden={!expanded} className={expanded ? 'mt-3' : undefined}>
        {expanded ? children : null}
      </div>
    </section>
  );
}
