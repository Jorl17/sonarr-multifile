import { isEqual, sortBy, uniqueId } from 'lodash';
import React, { useCallback, useMemo, useState } from 'react';
import Alert from 'Components/Alert';
import FieldSet from 'Components/FieldSet';
import Icon from 'Components/Icon';
import Button from 'Components/Link/Button';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import { icons, kinds } from 'Helpers/Props';
import SettingsToolbarConnector from 'Settings/SettingsToolbarConnector';
import { COPY_STARTS, getStartName, LOWEST_START } from './Copy';
import CopyChangePreview, { hasEffects } from './CopyChangePreview';
import CopyChangesModal from './CopyChangesModal';
import CopyRow, { CopyRowValues } from './CopyRow';
import multifileText from './multifileText';
import useCopies, {
  CopyDraft,
  useCopiesPreview,
  useSaveCopies,
} from './useCopies';
import styles from './CopySettings.css';

function toDrafts(rows: CopyRowValues[]): CopyDraft[] {
  return rows.map(({ id, name, start }) => ({ id, name: name.trim(), start }));
}

function sortByStart(rows: CopyRowValues[]) {
  return sortBy(rows, (row) => -row.start);
}

function getNameError(name: string, rows: CopyRowValues[]) {
  const usedName = name.trim().toLowerCase();

  if (!usedName) {
    return multifileText('CopyNameRequired');
  }

  const isUnique =
    rows.filter((row) => row.name.trim().toLowerCase() === usedName).length < 2;

  return isUnique ? undefined : multifileText('CopyNameUsed');
}

/** Remove a copy. There is always one copy with the lowest start, so when a
 * person removes that one, the next higher copy gets its start. */
function removeRow(rows: CopyRowValues[], key: string) {
  const otherRows = rows.filter((row) => row.key !== key);
  const lastIndex = otherRows.length - 1;

  return otherRows.map((row, index) =>
    index === lastIndex ? { ...row, start: LOWEST_START } : row
  );
}

/** The settings page with the list of copies. */
function CopySettings() {
  const { data: copies, isLoading, error: loadError } = useCopies();
  const [changedRows, setChangedRows] = useState<CopyRowValues[] | null>(null);
  const [preview, setPreview] = useState<CopyChangePreview | null>(null);

  const savedRows = useMemo<CopyRowValues[]>(
    () =>
      (copies ?? []).map(({ id, name, start }) => ({
        key: String(id),
        id,
        name,
        start,
      })),
    [copies]
  );

  const rows = changedRows ?? savedRows;
  const hasPendingChanges = !isEqual(toDrafts(rows), toDrafts(savedRows));
  const nameErrors = rows.map(({ name }) => getNameError(name, rows));
  const freeStarts = COPY_STARTS.filter(
    (start) => !rows.some((row) => row.start === start)
  );

  const handleRowChange = useCallback(
    (changedRow: CopyRowValues) => {
      setChangedRows(
        sortByStart(
          rows.map((row) => (row.key === changedRow.key ? changedRow : row))
        )
      );
    },
    [rows]
  );

  const handleRemovePress = useCallback(
    (key: string) => {
      setChangedRows(removeRow(rows, key));
    },
    [rows]
  );

  const handleAddPress = useCallback(() => {
    const [start] = freeStarts;
    const newRow = {
      key: uniqueId('new'),
      id: null,
      name: getStartName(start),
      start,
    };

    setChangedRows(sortByStart([...rows, newRow]));
  }, [rows, freeStarts]);

  const handleModalClose = useCallback(() => {
    setPreview(null);
  }, []);

  const save = useSaveCopies({
    onSuccess: () => {
      setChangedRows(null);
      setPreview(null);
    },
    // The files can have changed since the preview, so we show a new one.
    onError: () => getPreview.mutate(toDrafts(rows)),
  });

  const getPreview = useCopiesPreview((newPreview) => {
    if (preview || save.isError || hasEffects(newPreview)) {
      setPreview(newPreview);
      return;
    }

    save.mutate({ token: newPreview.token, copies: toDrafts(rows) });
  });

  const handleSavePress = useCallback(() => {
    if (nameErrors.some(Boolean)) {
      return;
    }

    save.reset();
    getPreview.mutate(toDrafts(rows));
  }, [nameErrors, rows, save, getPreview]);

  const handleConfirm = useCallback(() => {
    if (preview) {
      save.mutate({ token: preview.token, copies: toDrafts(rows) });
    }
  }, [preview, rows, save]);

  const error = save.error ?? getPreview.error;

  return (
    <PageContent title={multifileText('Copies')}>
      <SettingsToolbarConnector
        // eslint-disable-next-line @typescript-eslint/ban-ts-comment
        // @ts-ignore
        isSaving={getPreview.isPending || save.isPending}
        hasPendingChanges={hasPendingChanges}
        onSavePress={handleSavePress}
      />

      <PageContentBody>
        {isLoading ? <LoadingIndicator /> : null}

        {loadError ? (
          <Alert kind={kinds.DANGER}>{multifileText('CopiesLoadError')}</Alert>
        ) : null}

        {error && !preview ? (
          <Alert kind={kinds.DANGER}>{error.message}</Alert>
        ) : null}

        {copies ? (
          <FieldSet legend={multifileText('Copies')}>
            {rows.map((row, index) => (
              <CopyRow
                key={row.key}
                rows={rows}
                index={index}
                freeStarts={freeStarts}
                nameError={nameErrors[index]}
                onChange={handleRowChange}
                onRemovePress={handleRemovePress}
              />
            ))}

            {freeStarts.length ? (
              <Button
                className={styles.add}
                title={multifileText('AddCopy')}
                aria-label={multifileText('AddCopy')}
                onPress={handleAddPress}
              >
                <Icon name={icons.ADD} />
              </Button>
            ) : null}
          </FieldSet>
        ) : null}

        <CopyChangesModal
          preview={preview}
          newCopies={rows}
          isSaving={getPreview.isPending || save.isPending}
          error={error}
          onConfirm={handleConfirm}
          onModalClose={handleModalClose}
        />
      </PageContentBody>
    </PageContent>
  );
}

export default CopySettings;
