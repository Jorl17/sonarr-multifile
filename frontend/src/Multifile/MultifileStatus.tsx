import React, { ReactNode, useCallback } from 'react';
import Alert from 'Components/Alert';
import FieldSet from 'Components/FieldSet';
import Icon, { IconProps } from 'Components/Icon';
import IconButton from 'Components/Link/IconButton';
import SpinnerIconButton from 'Components/Link/SpinnerIconButton';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import ProgressBar from 'Components/ProgressBar';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import TableRow from 'Components/Table/TableRow';
import { icons, kinds, sizes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import KeepAllButton from './KeepAllButton';
import multifileRequest from './multifileRequest';
import multifileText from './multifileText';
import OwnerLink from './OwnerLink';
import PrepareForOfficialButton from './PrepareForOfficialButton';
import {
  MultifileStatus as Status,
  useMultifileChange,
  useMultifileStatus,
} from './useMultifile';
import useRecycleBin, { RecycleBinState } from './useRecycleBin';
import styles from './MultifileStatus.css';

const columns: Column[] = [
  { name: 'icon', label: '', isVisible: true },
  { name: 'message', label: () => translate('Message'), isVisible: true },
  { name: 'actions', label: '', isVisible: true },
];

interface StatusRowProps {
  icon: IconProps['name'];
  kind: IconProps['kind'];
  isSpinning?: boolean;
  children: ReactNode;
  action?: ReactNode;
}

function StatusRow({
  icon,
  kind,
  isSpinning,
  children,
  action,
}: StatusRowProps) {
  return (
    <TableRow>
      <TableRowCell className={styles.icon}>
        <Icon name={icon} kind={kind} isSpinning={isSpinning} />
      </TableRowCell>

      <TableRowCell className={styles.message}>{children}</TableRowCell>

      <TableRowCell className={styles.actions}>{action}</TableRowCell>
    </TableRow>
  );
}

function FirstScanRow({ done, total }: { done: number; total: number }) {
  return (
    <StatusRow icon={icons.SPINNER} kind={kinds.INFO} isSpinning={true}>
      {multifileText('FirstScan')}:{' '}
      {multifileText('FirstScanProgress', { done, total })}
      <ProgressBar
        progress={total ? (done / total) * 100 : 0}
        kind={kinds.PRIMARY}
        size={sizes.SMALL}
      />
    </StatusRow>
  );
}

interface RemovableRowProps {
  icon: IconProps['name'];
  kind: IconProps['kind'];
  seriesId: number;
  title: string;
  message: string;
  removeTitle: string;
  removePath: string;
}

/** An entry that a person removes after reading it. */
function RemovableRow({
  icon,
  kind,
  seriesId,
  title,
  message,
  removeTitle,
  removePath,
}: RemovableRowProps) {
  const { mutate, isPending, error } = useMultifileChange<void>(() =>
    multifileRequest('DELETE', removePath)
  );

  const handlePress = useCallback(() => {
    mutate();
  }, [mutate]);

  return (
    <StatusRow
      icon={icon}
      kind={kind}
      action={
        <SpinnerIconButton
          name={icons.REMOVE}
          title={removeTitle}
          isSpinning={isPending}
          onPress={handlePress}
        />
      }
    >
      <OwnerLink seriesId={seriesId} title={title} />
      <div>{message}</div>
      {error ? <Alert kind={kinds.DANGER}>{error.message}</Alert> : null}
    </StatusRow>
  );
}

function getVanishedFilePath(seriesId: number, relativePath: string) {
  const query = new URLSearchParams({
    seriesId: seriesId.toString(),
    relativePath,
  });

  return `/vanished?${query}`;
}

function hasIssues(status: Status) {
  return (
    !status.recycleBinSet ||
    status.firstScan.running ||
    !!status.blockedOwners.length ||
    !!status.vanishedFiles.length ||
    !!status.warnings.length
  );
}

interface StatusTableProps {
  status: Status;
  recycleBin: RecycleBinState;
}

function StatusTable({ status, recycleBin }: StatusTableProps) {
  const { firstScan, blockedOwners, vanishedFiles, warnings } = status;

  if (!hasIssues(status)) {
    return (
      <div className={styles.noIssues}>{multifileText('NoVersionIssues')}</div>
    );
  }

  return (
    <Table columns={columns}>
      <TableBody>
        {firstScan.running ? (
          <FirstScanRow done={firstScan.done} total={firstScan.total} />
        ) : null}

        {recycleBin === 'available' ? null : (
          <StatusRow
            icon={icons.WARNING}
            kind={kinds.WARNING}
            action={
              <IconButton
                name={icons.SETTINGS}
                title={multifileText('OpenMediaManagement')}
                to="/settings/mediamanagement"
              />
            }
          >
            {multifileText(
              recycleBin === 'notSet' ? 'NoRecycleBin' : 'RecycleBinUnavailable'
            )}
          </StatusRow>
        )}

        {blockedOwners.map(({ seriesId, title, reason }) => (
          <StatusRow
            key={`${seriesId}-${reason}`}
            icon={icons.BLOCKLIST}
            kind={kinds.DANGER}
          >
            <OwnerLink seriesId={seriesId} title={title} />
            <div>{reason}</div>
          </StatusRow>
        ))}

        {vanishedFiles.map(({ seriesId, title, relativePath }) => (
          <RemovableRow
            key={`${seriesId}-${relativePath}`}
            icon={icons.FILE_MISSING}
            kind={kinds.WARNING}
            seriesId={seriesId}
            title={title}
            message={multifileText('VanishedFile', { relativePath })}
            removeTitle={multifileText('ForgetVanishedFile')}
            removePath={getVanishedFilePath(seriesId, relativePath)}
          />
        ))}

        {warnings.map(({ id, seriesId, title, message }) => (
          <RemovableRow
            key={id}
            icon={icons.WARNING}
            kind={kinds.WARNING}
            seriesId={seriesId}
            title={title}
            message={message}
            removeTitle={multifileText('RemoveWarning')}
            removePath={`/warning/${id}`}
          />
        ))}
      </TableBody>
    </Table>
  );
}

function MultifileStatus() {
  const { data: status } = useMultifileStatus();
  const { state: recycleBin, isLoading, error } = useRecycleBin();

  return (
    <FieldSet legend={multifileText('Versions')}>
      {isLoading ? <LoadingIndicator /> : null}

      {error ? (
        <Alert kind={kinds.DANGER}>{multifileText('StatusLoadError')}</Alert>
      ) : null}

      {status && recycleBin ? (
        <StatusTable status={status} recycleBin={recycleBin} />
      ) : null}

      <div className={styles.buttons}>
        <KeepAllButton />
        <PrepareForOfficialButton />
      </div>
    </FieldSet>
  );
}

export default MultifileStatus;
