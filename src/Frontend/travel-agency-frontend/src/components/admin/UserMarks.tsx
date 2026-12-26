import { Badge } from '@/components/ui';
import { roleLabel } from '@/domain/adminUsers';

export function UserMarks({
  role,
  isSenior,
  hasNoRights,
}: {
  role: string;
  isSenior?: boolean;
  hasNoRights?: boolean;
}) {
  return (
    <span className="inline-flex flex-wrap items-center gap-1">
      <Badge variant={role === 'Admin' ? 'purple' : role === 'Manager' ? 'blue' : 'gray'} size="sm">
        {roleLabel(role)}
      </Badge>
      {isSenior && (
        <Badge variant="amber" size="sm">
          Главный
        </Badge>
      )}
      {hasNoRights && (
        <Badge variant="gray" size="sm">
          Без прав
        </Badge>
      )}
    </span>
  );
}
