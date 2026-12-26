import { useRef, useState, type DragEvent, type ReactNode } from 'react';
import { Upload } from 'lucide-react';

type ThreadDropSurfaceProps = {
  enabled: boolean;
  onFiles: (files: File[]) => void;
  children: ReactNode;
};

function draggedFiles(event: DragEvent): boolean {
  const types = event.dataTransfer?.types;
  if (!types) return false;
  return Array.from(types).includes('Files');
}

export default function ThreadDropSurface({ enabled, onFiles, children }: ThreadDropSurfaceProps) {
  const [over, setOver] = useState(false);
  const depth = useRef(0);

  const reset = () => {
    depth.current = 0;
    setOver(false);
  };

  return (
    <div
      className="relative flex h-full min-h-0 flex-1 flex-col touch-manipulation"
      onDragEnter={(event) => {
        if (!enabled || !draggedFiles(event)) return;
        event.preventDefault();
        depth.current += 1;
        setOver(true);
      }}
      onDragOver={(event) => {
        if (!enabled || !draggedFiles(event)) return;
        event.preventDefault();
      }}
      onDragLeave={() => {
        if (!enabled) return;
        depth.current = Math.max(0, depth.current - 1);
        if (depth.current === 0) setOver(false);
      }}
      onDrop={(event) => {
        if (!enabled) return;
        event.preventDefault();
        const files = [...(event.dataTransfer?.files ?? [])];
        reset();
        if (files.length > 0) onFiles(files);
      }}
    >
      {children}
      {over && (
        <div
          className="absolute inset-0 z-10 m-2 flex flex-col items-center justify-center rounded-[16px] border-2 border-dashed border-primary bg-primary/5 text-primary"
          role="status"
        >
          <Upload size={36} aria-hidden />
          <p className="mt-2 font-heading font-semibold">Отпустите файлы, чтобы прикрепить</p>
          <p className="text-sm text-primary/80">Любые файлы до 25 МБ</p>
        </div>
      )}
    </div>
  );
}
