import { splitLinks } from '@/api/chatModel';
import HighlightedText from './HighlightedText';

export default function MessageText({
  text,
  own,
  query = '',
  current = false,
}: {
  text: string;
  own: boolean;
  query?: string;
  current?: boolean;
}) {
  const parts = splitLinks(text);
  return (
    <p className="whitespace-pre-wrap break-words text-sm leading-relaxed">
      {parts.map((part, index) =>
        part.kind === 'link' ? (
          <a
            key={`${part.value}-${index}`}
            href={part.value}
            target="_blank"
            rel="noopener noreferrer"
            className={own ? 'underline text-white' : 'underline text-primary'}
          >
            <HighlightedText text={part.value} query={query} current={current} own={own} />
          </a>
        ) : (
          <span key={`t-${index}`}>
            <HighlightedText text={part.value} query={query} current={current} own={own} />
          </span>
        ),
      )}
    </p>
  );
}
