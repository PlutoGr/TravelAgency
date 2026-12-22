import type { ReactNode } from 'react';
import { matchRanges } from './searchMatch';

type HighlightedTextProps = {
  text: string;
  query?: string;
  current?: boolean;
  own?: boolean;
};

export default function HighlightedText({ text, query = '', current = false, own = false }: HighlightedTextProps) {
  const ranges = matchRanges(text, query);
  if (ranges.length === 0) return <>{text}</>;

  const nodes: ReactNode[] = [];
  let cursor = 0;
  ranges.forEach((range, index) => {
    if (range.start > cursor) nodes.push(text.slice(cursor, range.start));
    const markClass = current
      ? own
        ? 'rounded-sm bg-white px-0.5 text-primary'
        : 'rounded-sm bg-terracotta px-0.5 text-white'
      : own
        ? 'rounded-sm bg-white/35 px-0.5 text-white'
        : 'rounded-sm bg-terracotta/30 px-0.5 text-inherit';
    nodes.push(
      <mark key={`m-${range.start}-${index}`} data-search-match={current ? 'current' : 'hit'} className={markClass}>
        {text.slice(range.start, range.end)}
      </mark>,
    );
    cursor = range.end;
  });
  if (cursor < text.length) nodes.push(text.slice(cursor));
  return <>{nodes}</>;
}
