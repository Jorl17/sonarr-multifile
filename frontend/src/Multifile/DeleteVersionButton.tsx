import React, { useCallback } from 'react';
import Alert from 'Components/Alert';
import IconButton from 'Components/Link/IconButton';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import useModalOpenState from 'Helpers/Hooks/useModalOpenState';
import { icons, kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import multifileRequest from './multifileRequest';
import multifileText from './multifileText';
import { useMultifileChange } from './useMultifile';
import useRecycleBin, { RecycleBinState } from './useRecycleBin';
import Version from './Version';

function getMessage(recycleBin: RecycleBinState | undefined) {
  switch (recycleBin) {
    case 'available':
      return multifileText('DeleteVersionToRecycleBin');
    case 'notSet':
      return multifileText('DeleteVersionForGood');
    default:
      return multifileText('DeleteVersionUnknown');
  }
}

interface DeleteVersionButtonProps {
  version: Version;
}

function DeleteVersionButton({ version }: DeleteVersionButtonProps) {
  const { id, relativePath } = version;
  const [isOpen, open, close] = useModalOpenState(false);
  const { state: recycleBin, isLoading } = useRecycleBin();
  const isRefused = recycleBin === 'unavailable';

  const { mutate, isPending, error, reset } = useMultifileChange<void>(
    () => multifileRequest('DELETE', `/version/${id}`),
    { onSuccess: close }
  );

  const handleOpen = useCallback(() => {
    reset();
    open();
  }, [open, reset]);

  const handleConfirm = useCallback(() => {
    mutate();
  }, [mutate]);

  return (
    <>
      <IconButton
        title={translate('DeleteFile')}
        aria-label={translate('DeleteFile')}
        name={icons.REMOVE}
        onPress={handleOpen}
      />

      <ConfirmModal
        isOpen={isOpen}
        kind={kinds.DANGER}
        title={multifileText('DeleteVersion')}
        message={
          <>
            {error && !isRefused ? (
              <Alert kind={kinds.DANGER}>{error.message}</Alert>
            ) : null}
            <p>{relativePath}</p>
            {isRefused ? (
              <Alert kind={kinds.DANGER}>
                {multifileText('RecycleBinUnavailable')}
              </Alert>
            ) : (
              <div>{isLoading ? null : getMessage(recycleBin)}</div>
            )}
          </>
        }
        confirmLabel={translate('Delete')}
        isSpinning={isPending || isLoading}
        isConfirmDisabled={isRefused}
        onConfirm={handleConfirm}
        onCancel={close}
      />
    </>
  );
}

export default DeleteVersionButton;
