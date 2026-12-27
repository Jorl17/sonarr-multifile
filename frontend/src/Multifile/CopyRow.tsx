import React, { useCallback } from 'react';
import FormInputGroup from 'Components/Form/FormInputGroup';
import IconButton from 'Components/Link/IconButton';
import { icons, inputTypes } from 'Helpers/Props';
import { InputChanged } from 'typings/inputs';
import { COPY_STARTS, getRangeName, getStartName, LOWEST_START } from './Copy';
import { CopyLabel } from './CopySign';
import multifileText from './multifileText';
import { CopyDraft } from './useCopies';
import styles from './CopyRow.css';

export interface CopyRowValues extends CopyDraft {
  /** Stays the same while a person changes the name or the start. */
  key: string;
}

interface CopyRowProps {
  rows: CopyRowValues[];
  index: number;
  freeStarts: number[];
  nameError?: string;
  onChange: (row: CopyRowValues) => void;
  onRemovePress: (key: string) => void;
}

/** One copy in the settings: its sign, its name and where it starts. */
function CopyRow({
  rows,
  index,
  freeStarts,
  nameError,
  onChange,
  onRemovePress,
}: CopyRowProps) {
  const row = rows[index];
  const { key, name, start } = row;
  const upTo = rows[index - 1]?.start;

  const startOptions = COPY_STARTS.filter(
    (option) => option === start || freeStarts.includes(option)
  ).map((option) => ({ key: option, value: getStartName(option) }));

  const handleNameChange = useCallback(
    ({ value }: InputChanged<string>) => {
      onChange({ ...row, name: value });
    },
    [row, onChange]
  );

  const handleStartChange = useCallback(
    ({ value }: InputChanged<number>) => {
      onChange({ ...row, start: value });
    },
    [row, onChange]
  );

  const handleRemovePress = useCallback(() => {
    onRemovePress(key);
  }, [key, onRemovePress]);

  return (
    <div className={styles.row}>
      <div className={styles.sign}>
        <CopyLabel copies={rows} index={index} />
      </div>

      <div className={styles.name}>
        <FormInputGroup
          type={inputTypes.TEXT}
          name={`copyName${index}`}
          value={name}
          placeholder={multifileText('CopyName')}
          helpText={getRangeName({ start, upTo })}
          errors={nameError ? [{ message: nameError }] : []}
          onChange={handleNameChange}
        />
      </div>

      <div className={styles.start} title={multifileText('CopyStart')}>
        <FormInputGroup
          type={inputTypes.SELECT}
          name={`copyStart${index}`}
          value={start}
          values={startOptions}
          isDisabled={start === LOWEST_START}
          onChange={handleStartChange}
        />
      </div>

      <div className={styles.remove}>
        {rows.length > 1 ? (
          <IconButton
            name={icons.REMOVE}
            title={multifileText('RemoveCopy')}
            aria-label={multifileText('RemoveCopy')}
            onPress={handleRemovePress}
          />
        ) : null}
      </div>
    </div>
  );
}

export default CopyRow;
