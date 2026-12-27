import classNames from 'classnames';
import React from 'react';
import Label from 'Components/Label';
import { kinds } from 'Helpers/Props';
import multifileText from './multifileText';
import useCopies from './useCopies';
import styles from './CopySign.css';

const positionStyles = [
  styles.first,
  styles.second,
  styles.third,
  styles.fourth,
];

interface CopyLabelProps {
  copies: { name: string }[];
  /** The position in the list, which also sets the colour. */
  index: number;
  title?: string;
}

/** The name of a copy in the colour of its position. */
export function CopyLabel({ copies, index, title }: CopyLabelProps) {
  const { name } = copies[index];

  return (
    <Label
      className={classNames(styles.sign, positionStyles[index])}
      title={title ?? name}
    >
      {name || '\u00a0'}
    </Label>
  );
}

interface CopySignProps {
  copyId?: number | null;
  title?: string;
}

/** The sign for the copy of a file, or a question mark when the copy is
 * unknown. */
function CopySign({ copyId, title }: CopySignProps) {
  const { data: copies } = useCopies();

  if (!copyId) {
    return (
      <Label
        className={styles.sign}
        kind={kinds.WARNING}
        title={title ?? multifileText('CopyUnknown')}
      >
        ?
      </Label>
    );
  }

  const index = copies?.findIndex((copy) => copy.id === copyId) ?? -1;

  if (!copies || index === -1) {
    return null;
  }

  return <CopyLabel copies={copies} index={index} title={title} />;
}

export default CopySign;
