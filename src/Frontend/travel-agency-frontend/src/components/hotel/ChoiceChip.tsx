import clsx from 'clsx';
import type { ButtonHTMLAttributes } from 'react';

interface ChoiceChipProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  pressed: boolean;
}

export default function ChoiceChip({ pressed, className, children, ...rest }: ChoiceChipProps) {
  return (
    <button
      type="button"
      aria-pressed={pressed}
      className={clsx(
        'min-h-11 rounded-[12px] border px-3 py-2 text-sm',
        'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary',
        pressed ? 'border-primary bg-primary/5 font-medium text-primary' : 'border-sand text-dark hover:border-warm-gray',
        className,
      )}
      {...rest}
    >
      {children}
    </button>
  );
}
