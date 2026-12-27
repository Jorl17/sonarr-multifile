import React from 'react';
import Icon from 'Components/Icon';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import { icons, kinds } from 'Helpers/Props';
import CopyButton from './CopyButton';
import KeepButton from './KeepButton';
import multifileText from './multifileText';
import Version from './Version';
import { versionColumns } from './versionColumns';
import styles from './VersionCell.css';

export function isVersionColumn(name: string) {
  return versionColumns.some((column) => column.name === name);
}

interface VersionCellProps {
  name: string;
  version?: Version;
}

/** A cell of one of our columns. It is empty until the versions are loaded. */
function VersionCell({ name, version }: VersionCellProps) {
  if (!version) {
    return <TableRowCell />;
  }

  if (name === 'keep') {
    return (
      <TableRowCell className={styles.keep}>
        <KeepButton version={version} />
      </TableRowCell>
    );
  }

  return (
    <TableRowCell className={styles.copy}>
      <CopyButton version={version} />

      {version.missing ? (
        <Icon
          containerClassName={styles.missing}
          name={icons.FILE_MISSING}
          kind={kinds.DANGER}
          title={multifileText('FileMissing')}
        />
      ) : null}
    </TableRowCell>
  );
}

export default VersionCell;
