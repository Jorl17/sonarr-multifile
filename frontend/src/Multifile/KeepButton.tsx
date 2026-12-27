import React, { useCallback } from 'react';
import SpinnerIconButton from 'Components/Link/SpinnerIconButton';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import { icons, kinds } from 'Helpers/Props';
import multifileRequest, { refreshMultifile } from './multifileRequest';
import multifileText from './multifileText';
import { useMultifileChange } from './useMultifile';
import Version from './Version';

interface KeepButtonProps {
  version: Version;
}

function KeepButton({ version }: KeepButtonProps) {
  const { id, keep, size } = version;

  const { mutate, isPending, error, reset } = useMultifileChange(
    (newKeep: boolean) =>
      multifileRequest('PUT', `/version/${id}/keep`, { keep: newKeep, size }),
    { isRefreshedOnError: false }
  );

  const handlePress = useCallback(() => {
    mutate(!keep);
  }, [mutate, keep]);

  const handleErrorClose = useCallback(() => {
    reset();
    refreshMultifile();
  }, [reset]);

  const title = multifileText(keep ? 'KeepOn' : 'KeepOff');

  return (
    <>
      <SpinnerIconButton
        name={keep ? icons.LOCKED : icons.UNLOCKED}
        kind={keep ? kinds.INFO : kinds.WARNING}
        size={14}
        title={title}
        aria-label={title}
        aria-pressed={keep}
        isSpinning={isPending}
        onPress={handlePress}
      />

      <ConfirmModal
        isOpen={!!error}
        title={multifileText('KeepError')}
        message={error?.message ?? ''}
        hideCancelButton={true}
        onConfirm={handleErrorClose}
        onCancel={handleErrorClose}
      />
    </>
  );
}

export default KeepButton;
