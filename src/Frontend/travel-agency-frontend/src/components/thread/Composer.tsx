import { useEffect, useRef } from 'react';
import { Send } from 'lucide-react';
import clsx from 'clsx';

type ComposerProps = {
  value: string;
  onChange: (value: string) => void;
  onSubmit: () => void;
  disabled?: boolean;
  placeholder?: string;
  autoFocus?: boolean;
};

export default function Composer({
  value,
  onChange,
  onSubmit,
  disabled = false,
  placeholder = 'Введите сообщение...',
  autoFocus = false,
}: ComposerProps) {
  const field = useRef<HTMLTextAreaElement>(null);

  useEffect(() => {
    if (autoFocus) field.current?.focus();
  }, [autoFocus]);

  const submit = () => {
    if (disabled || value.trim() === '') return;
    onSubmit();
  };

  return (
    <div className="shrink-0 border-t border-sand bg-white px-3 py-3 md:px-4">
      <div className="flex items-end gap-2">
        <textarea
          ref={field}
          value={value}
          rows={1}
          placeholder={placeholder}
          aria-label="Сообщение"
          disabled={disabled}
          onChange={(event) => onChange(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === 'Enter' && !event.shiftKey) {
              event.preventDefault();
              submit();
            }
          }}
          className="max-h-[120px] min-h-[44px] flex-1 resize-none rounded-xl border border-sand bg-cream px-4 py-2.5 text-sm text-dark outline-none transition-colors placeholder:text-warm-gray focus:border-primary focus:ring-2 focus:ring-primary/20 disabled:opacity-60"
        />
        <button
          type="button"
          aria-label="Отправить"
          disabled={disabled || value.trim() === ''}
          onClick={submit}
          className={clsx(
            'mb-0.5 flex h-10 w-10 shrink-0 cursor-pointer items-center justify-center rounded-xl transition-colors',
            value.trim() !== '' && !disabled
              ? 'bg-primary text-white shadow-button hover:bg-primary-light'
              : 'cursor-not-allowed bg-sand text-warm-gray',
          )}
        >
          <Send size={18} aria-hidden />
        </button>
      </div>
      <p className="mt-1 hidden px-1 text-[11px] text-warm-gray md:block">
        Enter отправляет, Shift+Enter переносит строку.
      </p>
    </div>
  );
}
