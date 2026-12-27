import React, { ReactNode, useCallback } from 'react';
import Alert from 'Components/Alert';
import Button from 'Components/Link/Button';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import useModalOpenState from 'Helpers/Hooks/useModalOpenState';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import multifileRequest from './multifileRequest';
import { useMultifileChange } from './useMultifile';

interface ActionButtonProps<T> {
  path: string;
  label: string;
  message: string;
  renderResult: (result: T) => ReactNode;
}

/** A button for an action on the whole library. A person confirms it in a
 * dialog, and afterwards we show the result in the same dialog. */
function ActionButton<T>({
  path,
  label,
  message,
  renderResult,
}: ActionButtonProps<T>) {
  const [isOpen, open, close] = useModalOpenState(false);

  const {
    mutate,
    isPending,
    data: result,
    error,
    reset,
  } = useMultifileChange<void, T>(() => multifileRequest('POST', path));

  const handleOpen = useCallback(() => {
    reset();
    open();
  }, [reset, open]);

  const handleConfirm = useCallback(() => {
    if (result) {
      close();
    } else {
      mutate();
    }
  }, [result, close, mutate]);

  return (
    <>
      <Button onPress={handleOpen}>{label}</Button>

      <ConfirmModal
        isOpen={isOpen}
        title={label}
        message={
          <>
            {error ? <Alert kind={kinds.DANGER}>{error.message}</Alert> : null}
            {result ? renderResult(result) : message}
          </>
        }
        confirmLabel={translate(result ? 'Close' : 'Confirm')}
        hideCancelButton={!!result}
        isSpinning={isPending}
        onConfirm={handleConfirm}
        onCancel={close}
      />
    </>
  );
}

export default ActionButton;
