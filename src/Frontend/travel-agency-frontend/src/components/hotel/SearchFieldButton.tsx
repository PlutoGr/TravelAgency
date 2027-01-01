import { forwardRef, type ButtonHTMLAttributes, type ReactNode } from 'react';
import { ChevronDown } from 'lucide-react';
import clsx from 'clsx';

interface SearchFieldButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  label: string;
  value: string;
  hint?: string;
  icon?: ReactNode;
}

const SearchFieldButton = forwardRef<HTMLButtonElement, SearchFieldButtonProps>(
  function SearchFieldButton({ label, value, hint, icon, className, ...rest }, ref) {
    return (
      <div className="min-w-0">
        <span className="mb-1.5 block text-xs font-medium text-primary">{label}</span>
        <button
          ref={ref}
          type="button"
          aria-label={`${label}: ${value}`}
          className={clsx(
            'flex h-[50px] w-full min-w-0 items-center justify-between gap-2 rounded-[12px] border border-sand bg-white px-4 py-3 text-left',
            'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary',
            className,
          )}
          {...rest}
        >
          <span className="flex min-w-0 items-center gap-2 text-sm text-dark">
            {icon}
            <span className="truncate">{value}</span>
          </span>
          <ChevronDown size={18} className="shrink-0 text-warm-gray" />
        </button>
        {hint ? <span className="mt-1 block text-xs text-warm-gray">{hint}</span> : null}
      </div>
    );
  },
);

export default SearchFieldButton;
