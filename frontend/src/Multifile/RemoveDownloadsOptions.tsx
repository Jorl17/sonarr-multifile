import React, { useCallback, useEffect, useMemo, useState } from 'react';
import Alert from 'Components/Alert';
import FieldSet from 'Components/FieldSet';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import { inputTypes, kinds, sizes } from 'Helpers/Props';
import { InputChanged } from 'typings/inputs';
import multifileRequest from './multifileRequest';
import multifileText from './multifileText';
import {
  RemovalConfig,
  useMultifileChange,
  useRemovalConfig,
} from './useMultifile';

interface SaveState {
  isSaving: boolean;
  hasPendingChanges: boolean;
}

interface RemoveDownloadsOptionsProps {
  onMounted: (save: () => void) => void;
  onStateChange: (state: SaveState) => void;
}

/** The rule for removing imported downloads. A person saves it together with
 * the official settings, with the save button of the page. */
function RemoveDownloadsOptions({
  onMounted,
  onStateChange,
}: RemoveDownloadsOptionsProps) {
  const { data: saved, isLoading, error: loadError } = useRemovalConfig();
  const [changes, setChanges] = useState<
    Partial<Record<keyof RemovalConfig, unknown>>
  >({});

  const {
    mutateAsync,
    isPending: isSaving,
    error: saveError,
  } = useMultifileChange((config: RemovalConfig) =>
    multifileRequest('PUT', '/config', config)
  );

  const config = useMemo(
    () => (saved ? ({ ...saved, ...changes } as RemovalConfig) : undefined),
    [saved, changes]
  );

  const isDaysMissing = !!config && config.removeAfterDays == null;
  const hasPendingChanges = !!Object.keys(changes).length && !isDaysMissing;

  const handleInputChange = useCallback(({ name, value }: InputChanged) => {
    setChanges((previous) => ({ ...previous, [name]: value }));
  }, []);

  const save = useCallback(() => {
    if (config && !isDaysMissing) {
      mutateAsync(config).then(
        () => setChanges({}),
        () => undefined
      );
    }
  }, [config, isDaysMissing, mutateAsync]);

  useEffect(() => {
    onMounted(save);
  }, [onMounted, save]);

  useEffect(() => {
    onStateChange({ isSaving, hasPendingChanges });
  }, [onStateChange, isSaving, hasPendingChanges]);

  return (
    <FieldSet legend={multifileText('RemoveDownloads')}>
      {isLoading ? <LoadingIndicator /> : null}

      {loadError ? (
        <Alert kind={kinds.DANGER}>
          {multifileText('RemoveDownloadsLoadError')}
        </Alert>
      ) : null}

      {saveError ? (
        <Alert kind={kinds.DANGER}>{saveError.message}</Alert>
      ) : null}

      {config ? (
        <Form>
          <FormGroup size={sizes.MEDIUM}>
            <FormLabel>{multifileText('RemoveDownloadsEnable')}</FormLabel>

            <FormInputGroup
              type={inputTypes.CHECK}
              name="removeDownloads"
              helpText={multifileText('RemoveDownloadsEnableHelpText')}
              value={config.removeDownloads}
              onChange={handleInputChange}
            />
          </FormGroup>

          {config.removeDownloads ? (
            <>
              <FormGroup size={sizes.MEDIUM}>
                <FormLabel>{multifileText('RemoveAfterDays')}</FormLabel>

                <FormInputGroup
                  type={inputTypes.NUMBER}
                  name="removeAfterDays"
                  min={0}
                  unit={multifileText('Days')}
                  helpText={multifileText('RemoveAfterDaysHelpText')}
                  errors={
                    isDaysMissing
                      ? [{ message: multifileText('DaysRequired') }]
                      : []
                  }
                  value={config.removeAfterDays}
                  onChange={handleInputChange}
                />
              </FormGroup>

              <FormGroup size={sizes.MEDIUM}>
                <FormLabel>{multifileText('RemoveAtRatio')}</FormLabel>

                <FormInputGroup
                  type={inputTypes.NUMBER}
                  name="removeAtRatio"
                  min={0}
                  step={0.1}
                  isFloat={true}
                  helpText={multifileText('RemoveAtRatioHelpText')}
                  value={config.removeAtRatio}
                  onChange={handleInputChange}
                />
              </FormGroup>
            </>
          ) : null}
        </Form>
      ) : null}
    </FieldSet>
  );
}

export default RemoveDownloadsOptions;
