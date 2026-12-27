import React, { useCallback, useLayoutEffect, useMemo, useState } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import AppState from 'App/State/AppState';
import Alert from 'Components/Alert';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import usePrevious from 'Helpers/Hooks/usePrevious';
import { inputTypes, kinds, sizes } from 'Helpers/Props';
import { showMessage } from 'Store/Actions/appActions';
import { InputChanged } from 'typings/inputs';
import QualityProfile, {
  QualityProfileQualityItem,
} from 'typings/QualityProfile';
import Copy, { getRangeName, isInRange } from './Copy';
import multifileRequest from './multifileRequest';
import multifileText from './multifileText';
import useCopies, { ProfileCopy, useProfileCopies } from './useCopies';
import { useMultifileChange } from './useMultifile';

/** The values a person can change. The stop quality null is the default. */
interface CopyValues {
  upgradesEnabled: boolean;
  stopQualityId: number | null;
}

const DEFAULT_KEY = 'default';
const UNKNOWN_QUALITY_ID = 0;

function getSavedValues(saved: ProfileCopy | undefined): CopyValues {
  return {
    upgradesEnabled: saved?.upgradesEnabled ?? true,
    stopQualityId: saved?.stopQualityIsDefault
      ? null
      : saved?.stopQualityId ?? null,
  };
}

function hasDefaultValues({ upgradesEnabled, stopQualityId }: CopyValues) {
  return upgradesEnabled && stopQualityId === null;
}

/** Whether a quality belongs to a copy. A group belongs to every copy that has
 * one of its qualities. */
function isInCopy(
  { quality, items }: QualityProfileQualityItem,
  copy: Copy
): boolean {
  if (!quality) {
    return items.some((item) => isInCopy(item, copy));
  }

  return (
    quality.id !== UNKNOWN_QUALITY_ID && isInRange(quality.resolution, copy)
  );
}

interface QualityOption {
  key: number;
  value: string;
}

function toOption({ id, name, quality }: QualityProfileQualityItem) {
  return { key: quality?.id ?? id!, value: quality?.name ?? name! };
}

/** The allowed qualities and groups of a copy, best first. The selected one is
 * always in the list, also when it is not in the range of the copy. */
function getStopQualities(
  items: QualityProfileQualityItem[],
  copy: Copy,
  selectedId: number | null
): QualityOption[] {
  return items
    .filter(
      (item) =>
        (item.allowed && isInCopy(item, copy)) ||
        toOption(item).key === selectedId
    )
    .map(toOption)
    .reverse();
}

/** The text of the default stop quality. The quality is known only for saved
 * values, because it is calculated on the server. */
function getDefaultName(
  items: QualityProfileQualityItem[],
  saved: ProfileCopy | undefined
) {
  if (!saved?.stopQualityIsDefault) {
    return multifileText('StopQualityOther');
  }

  const quality = items
    .map(toOption)
    .find(({ key }) => key === saved.effectiveStopQualityId);

  return multifileText('StopQualityDefault', {
    quality: quality?.value ?? multifileText('StopQualityAny'),
  });
}

interface CopyFieldsProps {
  copy: Copy;
  /** Missing when the values in the dialog are not the saved ones. */
  saved?: ProfileCopy;
  values: CopyValues;
  items: QualityProfileQualityItem[];
  upgradeAllowed: boolean;
  onChange: (copyId: number, values: CopyValues) => void;
}

function CopyFields({
  copy,
  saved,
  values,
  items,
  upgradeAllowed,
  onChange,
}: CopyFieldsProps) {
  const { id, name } = copy;
  const { stopQualityId } = values;

  // While the official switch is off, nothing is upgraded, so we show our
  // switches as off too. The saved value stays the same.
  const isUpgraded = upgradeAllowed && values.upgradesEnabled;

  const stopQualities = useMemo(
    () => getStopQualities(items, copy, stopQualityId),
    [items, copy, stopQualityId]
  );

  const handleSwitchChange = useCallback(
    ({ value }: InputChanged<boolean>) => {
      onChange(id, { ...values, upgradesEnabled: value });
    },
    [id, values, onChange]
  );

  const handleStopQualityChange = useCallback(
    ({ value }: InputChanged<number | string>) => {
      onChange(id, {
        ...values,
        stopQualityId: value === DEFAULT_KEY ? null : Number(value),
      });
    },
    [id, values, onChange]
  );

  if (!stopQualities.length) {
    return null;
  }

  const options = [
    { key: DEFAULT_KEY, value: getDefaultName(items, saved) },
    ...stopQualities,
  ];

  return (
    <>
      <FormGroup size={sizes.EXTRA_SMALL}>
        <FormLabel size={sizes.SMALL}>
          {multifileText('UpgradeCopy', { copy: name })}
        </FormLabel>

        <FormInputGroup
          type={inputTypes.CHECK}
          name={`copy${id}UpgradesEnabled`}
          value={isUpgraded}
          helpText={getRangeName(copy)}
          isDisabled={!upgradeAllowed}
          onChange={handleSwitchChange}
        />
      </FormGroup>

      {isUpgraded ? (
        <FormGroup size={sizes.EXTRA_SMALL}>
          <FormLabel size={sizes.SMALL}>
            {multifileText('UpgradeCopyUntil', { copy: name })}
          </FormLabel>

          <FormInputGroup
            type={inputTypes.SELECT}
            name={`copy${id}StopQuality`}
            value={stopQualityId ?? DEFAULT_KEY}
            values={options}
            onChange={handleStopQualityChange}
          />
        </FormGroup>
      ) : null}
    </>
  );
}

function findNewProfileId(
  profiles: QualityProfile[],
  previousProfiles: QualityProfile[] | undefined
) {
  return profiles.find((p) => !previousProfiles?.some((o) => o.id === p.id))
    ?.id;
}

interface ProfileCopiesFieldsProps {
  qualityProfileId?: number;
  upgradeAllowed: boolean;
  cutoff: number;
  items: QualityProfileQualityItem[];
}

/** The switch and the stop quality of each copy in a quality profile. We
 * save them after the official profile is saved, because a new profile has no
 * id before that. */
function ProfileCopiesFields({
  qualityProfileId,
  upgradeAllowed,
  cutoff,
  items,
}: ProfileCopiesFieldsProps) {
  const dispatch = useDispatch();
  const {
    isSaving,
    saveError,
    items: profiles,
  } = useSelector((state: AppState) => state.settings.qualityProfiles);
  const wasSaving = usePrevious(isSaving);
  const previousProfiles = usePrevious(profiles);

  const { data: copies = [], error: copiesError } = useCopies();
  const { data, error: profileError } = useProfileCopies();
  const saved = data?.find((p) => p.qualityProfileId === qualityProfileId);
  const [changes, setChanges] = useState<Record<number, CopyValues>>({});
  const error = copiesError ?? profileError;

  // The default stop quality follows the cutoff, so with another cutoff in the
  // dialog the saved one is not correct.
  const isCutoffSaved =
    profiles.find((p) => p.id === qualityProfileId)?.cutoff === cutoff;

  const profileCopies = copies.map((copy) => {
    const savedCopy = saved?.copies.find((c) => c.copyId === copy.id);

    return {
      copy,
      saved: isCutoffSaved ? savedCopy : undefined,
      values: changes[copy.id] ?? getSavedValues(savedCopy),
    };
  });

  // The dialog is closed when we get the error, so we show it as a message.
  const handleSaveError = useCallback(
    ({ message }: Error) => {
      dispatch(
        showMessage({
          id: 'multifileProfileCopies',
          name: 'Multifile',
          message: `${multifileText('ProfileCopiesSaveError')}: ${message}`,
          type: 'error',
          hideAfter: 0,
        })
      );
    },
    [dispatch]
  );

  const { mutate } = useMultifileChange(
    (id: number) =>
      multifileRequest('PUT', `/profilecopy/${id}`, {
        copies: profileCopies
          .filter((v) => !hasDefaultValues(v.values))
          .map((v) => ({ copyId: v.copy.id, ...v.values })),
      }),
    { onError: handleSaveError }
  );

  const handleChange = useCallback((copyId: number, newValues: CopyValues) => {
    setChanges((previous) => ({ ...previous, [copyId]: newValues }));
  }, []);

  // The dialog closes as soon as the profile is saved, so we use a layout
  // effect, which runs before that.
  useLayoutEffect(() => {
    if (!wasSaving || isSaving || saveError || !Object.keys(changes).length) {
      return;
    }

    const id = qualityProfileId ?? findNewProfileId(profiles, previousProfiles);

    if (id) {
      mutate(id);
    }
  }, [
    wasSaving,
    isSaving,
    saveError,
    changes,
    qualityProfileId,
    profiles,
    previousProfiles,
    mutate,
  ]);

  if (error) {
    return (
      <Alert kind={kinds.DANGER}>
        {multifileText('ProfileCopiesLoadError')}
      </Alert>
    );
  }

  return (
    <>
      {profileCopies.map((v) => (
        <CopyFields
          key={v.copy.id}
          copy={v.copy}
          saved={v.saved}
          values={v.values}
          items={items}
          upgradeAllowed={upgradeAllowed}
          onChange={handleChange}
        />
      ))}
    </>
  );
}

export default ProfileCopiesFields;
