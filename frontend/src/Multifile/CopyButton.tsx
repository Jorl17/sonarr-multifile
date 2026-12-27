import React from 'react';
import Link from 'Components/Link/Link';
import useModalOpenState from 'Helpers/Hooks/useModalOpenState';
import { getRangeName } from './Copy';
import CopySign from './CopySign';
import multifileText from './multifileText';
import SetCopyModal from './SetCopyModal';
import useCopies from './useCopies';
import Version from './Version';

interface CopyButtonProps {
  version: Version;
}

/** The copy that a file belongs to. Clicking it opens the dialog to set
 * another one. */
function CopyButton({ version }: CopyButtonProps) {
  const { copyId, copySetByUser } = version;
  const { data: copies } = useCopies();
  const [isOpen, open, close] = useModalOpenState(false);

  const copy = copies?.find(({ id }) => id === copyId);
  const name = copy
    ? multifileText('CopyWithRange', {
        copy: copy.name,
        range: getRangeName(copy),
      })
    : multifileText('CopyUnknown');
  const title = copySetByUser
    ? multifileText('CopySetByUser', { copy: name })
    : name;

  return (
    <>
      <Link title={title} onPress={open}>
        <CopySign copyId={copyId} title={title} />
      </Link>

      <SetCopyModal isOpen={isOpen} version={version} onModalClose={close} />
    </>
  );
}

export default CopyButton;
