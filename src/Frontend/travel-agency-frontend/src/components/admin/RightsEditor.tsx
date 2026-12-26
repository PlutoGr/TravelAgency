import { useEffect, useMemo, useState } from 'react';
import { ChevronDown } from 'lucide-react';
import toast from 'react-hot-toast';
import { Button, Modal } from '@/components/ui';
import { adminUserErrorMessage, changeAdminUserRights } from '@/api/adminUsers';
import type { AdminUser } from '@/domain/adminUsers';
import {
  MANAGER_SET,
  RIGHT,
  RIGHT_COPY,
  RIGHT_GROUPS,
  RIGHTS_TOTAL,
  SENIOR_MANAGER_SET,
  canEditTargetRights,
  canToggleRight,
  normalizeRights,
  rightsDifferFromSets,
  rightsLockReason,
  sameRights,
  toggleRightReason,
  type ManagerRight,
} from '@/domain/rights';

interface RightsEditorProps {
  user: AdminUser;
  actorId: string;
  actorRole: string | undefined;
  actorRights: readonly string[] | undefined;
  showPresets: boolean;
  onSaved: (user: AdminUser) => void;
}

function toggleCode(codes: ManagerRight[], code: ManagerRight): ManagerRight[] {
  return codes.includes(code) ? codes.filter((item) => item !== code) : normalizeRights([...codes, code]);
}

export default function RightsEditor({
  user,
  actorId,
  actorRole,
  actorRights,
  showPresets,
  onSaved,
}: RightsEditorProps) {
  const saved = useMemo(() => normalizeRights(user.rights), [user.rights]);
  const [draft, setDraft] = useState<ManagerRight[]>(saved);
  const [openGroups, setOpenGroups] = useState<Record<string, boolean>>({});
  const [openHint, setOpenHint] = useState<ManagerRight | null>(null);
  const [saving, setSaving] = useState(false);
  const [seniorConfirm, setSeniorConfirm] = useState<'grant' | 'revoke' | null>(null);

  useEffect(() => {
    const dirty = !sameRights(draft, saved);
    if (!dirty) return;
    const onLeave = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = '';
    };
    window.addEventListener('beforeunload', onLeave);
    return () => window.removeEventListener('beforeunload', onLeave);
  }, [draft, saved]);

  const editable = canEditTargetRights(actorRole, actorRights, actorId, user);
  const lock = rightsLockReason(actorRole, actorRights, actorId, user);
  const dirty = !sameRights(draft, saved);
  const granted = draft.filter((code) => !saved.includes(code));
  const revoked = saved.filter((code) => !draft.includes(code));
  const managerPreset = sameRights(draft, MANAGER_SET);
  const seniorPreset = sameRights(draft, SENIOR_MANAGER_SET);
  const changedFromSet = rightsDifferFromSets(draft);

  function applyPreset(next: readonly ManagerRight[]) {
    if (!editable) return;
    setDraft(normalizeRights(next));
  }

  function requestSave() {
    const seniorChange =
      granted.includes(RIGHT.manageManagerRights) || revoked.includes(RIGHT.manageManagerRights);
    if (seniorChange) {
      setSeniorConfirm(granted.includes(RIGHT.manageManagerRights) ? 'grant' : 'revoke');
      return;
    }
    void save();
  }

  async function save() {
    setSaving(true);
    try {
      const result = await changeAdminUserRights(user.id, draft);
      onSaved(result.user);
      setDraft(normalizeRights(result.user.rights));
      setSeniorConfirm(null);
      toast.success(result.message);
    } catch (error) {
      toast.error(adminUserErrorMessage(error, 'Не удалось сохранить права'));
    } finally {
      setSaving(false);
    }
  }

  const name = `${user.firstName} ${user.lastName}`.trim();

  return (
    <div className="space-y-3">
      <section className="rounded-[16px] border border-sand bg-white p-5 sm:p-6">
        <h2 className="font-heading text-lg font-semibold text-dark">Права</h2>
        <p className="mt-2 text-sm text-warm-gray">
          {showPresets ? 'Новый менеджер начинает без прав.' : 'Можно менять только те права, которые есть у вас.'}
        </p>
        {lock && <p className="mt-3 rounded-xl bg-sand px-3 py-2 text-sm text-dark">{lock}</p>}
        {showPresets && editable && (
          <div className="mt-4 flex flex-wrap items-center gap-3">
            <span id="rights-set-label" className="text-sm font-medium text-dark">
              Набор
            </span>
            <div
              className="inline-flex rounded-xl border border-sand p-1"
              role="radiogroup"
              aria-labelledby="rights-set-label"
            >
              <button
                type="button"
                role="radio"
                aria-checked={managerPreset}
                className={`rounded-xl px-3 py-1.5 text-sm ${managerPreset ? 'bg-primary text-white' : 'text-dark'}`}
                onClick={() => applyPreset(MANAGER_SET)}
              >
                Менеджер
              </button>
              <button
                type="button"
                role="radio"
                aria-checked={seniorPreset}
                className={`rounded-xl px-3 py-1.5 text-sm ${seniorPreset ? 'bg-primary text-white' : 'text-dark'}`}
                onClick={() => applyPreset(SENIOR_MANAGER_SET)}
              >
                Главный менеджер
              </button>
            </div>
          </div>
        )}
        <p className="mt-3 text-sm text-warm-gray">
          Включено {draft.length} из {RIGHTS_TOTAL}
          {showPresets && changedFromSet ? ' · набор изменён' : ''}
        </p>
      </section>

      {RIGHT_GROUPS.map((group) => {
        const onCount = group.codes.filter((code) => draft.includes(code)).length;
        const changed = group.codes.some((code) => saved.includes(code) !== draft.includes(code));
        const open = openGroups[group.title] === true;
        const panelId = `rights-${group.title}`;
        return (
          <section key={group.title} className="rounded-[16px] border border-sand bg-white">
            <h3>
              <button
                type="button"
                className="flex w-full items-center gap-2 px-4 py-3 text-left"
                aria-expanded={open}
                aria-controls={panelId}
                onClick={() => setOpenGroups((current) => ({ ...current, [group.title]: !open }))}
              >
                <ChevronDown
                  className={`h-4 w-4 shrink-0 text-warm-gray transition-transform ${open ? '' : '-rotate-90'}`}
                  aria-hidden="true"
                />
                <span className="font-heading text-sm font-semibold text-dark">{group.title}</span>
                <span className="ml-auto text-sm text-warm-gray">
                  включено {onCount} из {group.codes.length}
                  {changed ? ' · изменено' : ''}
                </span>
              </button>
            </h3>
            {open && (
              <div id={panelId} className="space-y-3 border-t border-sand px-4 py-3">
                {group.codes.map((code) => {
                  const on = draft.includes(code);
                  const mark = saved.includes(code) !== on;
                  const canToggle = editable && canToggleRight(actorRole, actorRights, code);
                  const reason = editable ? toggleRightReason(actorRole, actorRights, code) : null;
                  const copy = RIGHT_COPY[code];
                  return (
                    <div key={code} className="flex items-start justify-between gap-3">
                      <div className="min-w-0">
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="text-sm text-dark">{copy.title}</span>
                          <button
                            type="button"
                            className="inline-flex h-6 w-6 items-center justify-center rounded-full border border-sand text-xs text-warm-gray"
                            aria-expanded={openHint === code}
                            aria-label={`Подробнее: ${copy.title}`}
                            onClick={() => setOpenHint((current) => (current === code ? null : code))}
                          >
                            ?
                          </button>
                          {mark && <span className="text-xs font-medium text-terracotta">изменено</span>}
                        </div>
                        {reason && <p className="mt-1 text-xs text-warm-gray">{reason}</p>}
                        {openHint === code && (
                          <p role="tooltip" className="mt-2 text-sm text-warm-gray">
                            {copy.hint}
                          </p>
                        )}
                      </div>
                      <button
                        type="button"
                        role="switch"
                        aria-checked={on}
                        aria-label={copy.title}
                        disabled={!canToggle}
                        onClick={() => canToggle && setDraft((current) => toggleCode(current, code))}
                        className={`relative mt-0.5 h-6 w-11 shrink-0 rounded-full transition-colors ${
                          on ? 'bg-primary' : 'bg-sand'
                        } disabled:opacity-50`}
                      >
                        <span
                          className={`absolute top-0.5 left-0.5 h-5 w-5 rounded-full bg-white shadow-card transition-transform ${
                            on ? 'translate-x-5' : 'translate-x-0'
                          }`}
                        />
                      </button>
                    </div>
                  );
                })}
              </div>
            )}
          </section>
        );
      })}

      <p className="text-sm text-warm-gray">
        Выключенное право действует сразу, включённое не позже чем через 15 минут или при следующем входе.
      </p>

      {dirty && editable && (
        <div
          role="status"
          className="sticky bottom-4 flex flex-wrap items-center justify-between gap-3 rounded-[16px] border border-sand bg-white p-4 shadow-card"
        >
          <p className="text-sm text-dark">
            <b>Не сохранено: {granted.length + revoked.length}</b>
            {granted.length + revoked.length <= 2 && (
              <span className="text-warm-gray">
                {granted.length > 0 ? ` включено: ${granted.map((code) => RIGHT_COPY[code].title).join(', ')}` : ''}
                {granted.length > 0 && revoked.length > 0 ? '; ' : ''}
                {revoked.length > 0 ? ` выключено: ${revoked.map((code) => RIGHT_COPY[code].title).join(', ')}` : ''}
              </span>
            )}
          </p>
          <div className="flex gap-2">
            <Button type="button" size="sm" variant="secondary" onClick={() => setDraft(saved)}>
              Отменить
            </Button>
            <Button type="button" size="sm" isLoading={saving} onClick={requestSave}>
              Сохранить
            </Button>
          </div>
        </div>
      )}

      <Modal
        isOpen={seniorConfirm !== null}
        onClose={() => setSeniorConfirm(null)}
        title={seniorConfirm === 'grant' ? 'Назначить главным менеджером?' : 'Снять права главного менеджера?'}
        size="sm"
      >
        <p>
          {seniorConfirm === 'grant'
            ? `${name} сможет менять права обычных менеджеров в границах своих прав.`
            : `${name} больше не сможет менять права других менеджеров.`}
        </p>
        <div className="mt-4 flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={() => setSeniorConfirm(null)}>
            Отмена
          </Button>
          <Button type="button" isLoading={saving} onClick={() => void save()}>
            Подтвердить
          </Button>
        </div>
      </Modal>
    </div>
  );
}
