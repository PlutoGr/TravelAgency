import { useId, useRef, type ReactNode } from 'react';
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
  const pressedWhileCollapsed = useRef(false);

  return (
    <section className="min-w-0">
      <button
        type="button"
        aria-expanded={expanded}
        aria-controls={panelId}
        onMouseDown={() => {
          pressedWhileCollapsed.current = !expanded;
        }}
        onClick={() => {
          if (pressedWhileCollapsed.current && expanded) {
            pressedWhileCollapsed.current = false;
            return;
          }
          pressedWhileCollapsed.current = false;
          onToggle();
        }}
        className={clsx(
          'flex w-full items-center justify-between gap-3 text-left',
          'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary',
          expanded
            ? 'min-h-11 rounded-[12px] px-0 py-1'
            : 'min-h-11 rounded-[12px] border border-sand bg-white px-3 py-2 hover:border-warm-gray',
        )}
      >
        {expanded ? (
          <span className="text-sm font-medium text-primary">{title}</span>
        ) : (
          <span className="min-w-0">
            <span className="block text-xs font-medium text-primary">{title}</span>
            <span className="block truncate text-sm text-dark">{summary}</span>
          </span>
        )}
        <ChevronDown
          size={18}
          aria-hidden="true"
          className={clsx('shrink-0 text-warm-gray transition-transform', expanded && 'rotate-180')}
        />
      </button>
      <div id={panelId} hidden={!expanded} className={expanded ? 'mt-2' : undefined}>
        {expanded ? children : null}
      </div>
    </section>
  );
}
