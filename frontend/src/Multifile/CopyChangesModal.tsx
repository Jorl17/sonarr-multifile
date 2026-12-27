import React, { ReactNode, useCallback, useState } from 'react';
import Alert from 'Components/Alert';
import Icon, { IconProps } from 'Components/Icon';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import SpinnerButton from 'Components/Link/SpinnerButton';
import Modal from 'Components/Modal/Modal';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { icons, kinds, sizes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import CopyChangePreview, {
  ChangedFile,
  FileWithNewCopy,
} from './CopyChangePreview';
import CopySign, { CopyLabel } from './CopySign';
import getOwnerName from './getOwnerName';
import multifileText from './multifileText';
import styles from './CopyChangesModal.css';

/** With more files than this we show only the counts at first, so that both
 * counts are visible. */
const MAX_OPEN_FILES = 12;

interface EffectProps<T extends ChangedFile> {
  icon: IconProps['name'];
  text: string;
  total: number;
  files: T[];
  isOpenAtFirst: boolean;
  renderSign?: (file: T) => ReactNode;
}

/** One effect of the change: the number of files first, then the files. */
function Effect<T extends ChangedFile>({
  icon,
  text,
  total,
  files,
  isOpenAtFirst,
  renderSign,
}: EffectProps<T>) {
  const [isOpen, setIsOpen] = useState(isOpenAtFirst);
  const hiddenFiles = total - files.length;

  const shownFiles = isOpen ? files : [];

  const handlePress = useCallback(() => {
    setIsOpen((previous) => !previous);
  }, []);

  if (!total) {
    return null;
  }

  return (
    <div className={styles.effect}>
      <Link
        className={styles.count}
        aria-expanded={isOpen}
        onPress={handlePress}
      >
        <Icon className={styles.icon} name={icon} />
        {text}
        <Icon
          className={styles.expand}
          name={isOpen ? icons.COLLAPSE : icons.EXPAND}
        />
      </Link>

      {shownFiles.map((file) => (
        <div
          key={`${getOwnerName(file)}/${file.relativePath}`}
          className={styles.file}
        >
          {renderSign ? (
            <span className={styles.signs}>{renderSign(file)}</span>
          ) : null}

          <span className={styles.names}>
            {getOwnerName(file)}
            <span className={styles.path}>{file.relativePath}</span>
          </span>
        </div>
      ))}

      {isOpen && hiddenFiles > 0 ? (
        <div className={styles.file}>
          {multifileText('MoreFiles', { count: hiddenFiles })}
        </div>
      ) : null}
    </div>
  );
}

interface CopyChangesModalProps {
  preview: CopyChangePreview | null;
  newCopies: { name: string }[];
  isSaving: boolean;
  error: Error | null;
  onConfirm: () => void;
  onModalClose: () => void;
}

/** The dialog before a changed list of copies is saved, with the effects on
 * the files in the library. */
function CopyChangesModal({
  preview,
  newCopies,
  isSaving,
  error,
  onConfirm,
  onModalClose,
}: CopyChangesModalProps) {
  const renderCopies = useCallback(
    ({ fromCopyId, toName }: FileWithNewCopy) => {
      const index = newCopies.findIndex(({ name }) => name.trim() === toName);

      return (
        <>
          <CopySign copyId={fromCopyId} />
          <Icon name={icons.ARROW_RIGHT} size={10} />
          {index === -1 ? (
            <CopySign />
          ) : (
            <CopyLabel copies={newCopies} index={index} />
          )}
        </>
      );
    },
    [newCopies]
  );

  const isOpenAtFirst =
    !!preview &&
    preview.totalChangesCopy + preview.totalBecomesKept <= MAX_OPEN_FILES;

  return (
    <Modal isOpen={!!preview} size={sizes.LARGE} onModalClose={onModalClose}>
      {preview ? (
        <ModalContent onModalClose={onModalClose}>
          <ModalHeader>{multifileText('ChangeCopies')}</ModalHeader>

          <ModalBody>
            {error ? <Alert kind={kinds.DANGER}>{error.message}</Alert> : null}

            <Effect
              icon={icons.REPLACE}
              text={multifileText('FilesChangeCopy', {
                count: preview.totalChangesCopy,
              })}
              total={preview.totalChangesCopy}
              files={preview.changesCopy}
              isOpenAtFirst={isOpenAtFirst}
              renderSign={renderCopies}
            />

            <Effect
              icon={icons.LOCKED}
              text={multifileText('FilesBecomeKept', {
                count: preview.totalBecomesKept,
              })}
              total={preview.totalBecomesKept}
              files={preview.becomesKept}
              isOpenAtFirst={isOpenAtFirst}
            />
          </ModalBody>

          <ModalFooter>
            <Button onPress={onModalClose}>{translate('Cancel')}</Button>

            <SpinnerButton
              kind={kinds.SUCCESS}
              isSpinning={isSaving}
              onPress={onConfirm}
            >
              {translate('Save')}
            </SpinnerButton>
          </ModalFooter>
        </ModalContent>
      ) : null}
    </Modal>
  );
}

export default CopyChangesModal;
