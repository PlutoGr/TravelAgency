import { forwardRef, type ButtonHTMLAttributes, type ReactNode } from 'react';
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
      <button
        ref={ref}
        type="button"
        aria-label={label}
        className={clsx(
          'flex min-h-11 w-full min-w-0 flex-col items-start justify-center rounded-[12px] border border-sand bg-white px-3 py-2 text-left',
          'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary',
          className,
        )}
        {...rest}
      >
        <span className="text-xs font-medium text-primary">{label}</span>
        <span className="flex w-full items-start gap-2 text-sm text-dark">
          {icon}
          <span className="whitespace-normal break-words">{value}</span>
        </span>
        {hint ? <span className="text-xs text-warm-gray">{hint}</span> : null}
      </button>
    );
  },
);

export default SearchFieldButton;
