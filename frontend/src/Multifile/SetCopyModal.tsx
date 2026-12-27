import React, { useCallback, useState } from 'react';
import Alert from 'Components/Alert';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Button from 'Components/Link/Button';
import SpinnerButton from 'Components/Link/SpinnerButton';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { inputTypes, kinds, sizes } from 'Helpers/Props';
import { InputChanged } from 'typings/inputs';
import translate from 'Utilities/String/translate';
import { getRangeName } from './Copy';
import multifileRequest from './multifileRequest';
import multifileText from './multifileText';
import useCopies from './useCopies';
import { useMultifileChange } from './useMultifile';
import Version from './Version';

const MEASURED_KEY = 'measured';

interface SetCopyModalContentProps {
  version: Version;
  onModalClose: () => void;
}

function SetCopyModalContent({
  version,
  onModalClose,
}: SetCopyModalContentProps) {
  const { id, copyId, copySetByUser, relativePath, mediaInfo } = version;
  const { data: copies = [] } = useCopies();
  const [selected, setSelected] = useState<number | null>(
    copySetByUser && copyId ? copyId : null
  );

  const { mutate, isPending, error } = useMultifileChange(
    (newCopyId: number | null) =>
      multifileRequest('PUT', `/version/${id}/copy`, { copyId: newCopyId }),
    { onSuccess: onModalClose }
  );

  const handleChange = useCallback(
    ({ value }: InputChanged<number | string>) => {
      setSelected(value === MEASURED_KEY ? null : Number(value));
    },
    []
  );

  const options = [
    ...copies.map((copy) => ({
      key: copy.id,
      value: copy.name,
      hint: getRangeName(copy),
    })),
    { key: MEASURED_KEY, value: multifileText('CopyMeasured') },
  ];

  const handleSave = useCallback(() => {
    mutate(selected);
  }, [mutate, selected]);

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>{multifileText('SetCopy')}</ModalHeader>

      <ModalBody>
        {error ? <Alert kind={kinds.DANGER}>{error.message}</Alert> : null}

        <p>
          {relativePath}
          {mediaInfo?.resolution ? ` (${mediaInfo.resolution})` : null}
        </p>

        <Form>
          <FormGroup>
            <FormLabel>{multifileText('Copy')}</FormLabel>

            <FormInputGroup
              type={inputTypes.SELECT}
              name="copy"
              value={selected ?? MEASURED_KEY}
              values={options}
              onChange={handleChange}
            />
          </FormGroup>
        </Form>
      </ModalBody>

      <ModalFooter>
        <Button onPress={onModalClose}>{translate('Cancel')}</Button>

        <SpinnerButton
          kind={kinds.SUCCESS}
          isSpinning={isPending}
          onPress={handleSave}
        >
          {translate('Save')}
        </SpinnerButton>
      </ModalFooter>
    </ModalContent>
  );
}

interface SetCopyModalProps extends SetCopyModalContentProps {
  isOpen: boolean;
}

/** The dialog in which a person sets the copy of a file. */
function SetCopyModal({ isOpen, ...props }: SetCopyModalProps) {
  return (
    <Modal
      isOpen={isOpen}
      size={sizes.MEDIUM}
      onModalClose={props.onModalClose}
    >
      <SetCopyModalContent {...props} />
    </Modal>
  );
}

export default SetCopyModal;
