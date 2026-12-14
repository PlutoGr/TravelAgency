import { splitLinks } from '@/api/chatModel';

export default function MessageText({ text, own }: { text: string; own: boolean }) {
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
            {part.value}
          </a>
        ) : (
          <span key={`t-${index}`}>{part.value}</span>
        ),
      )}
    </p>
  );
}
