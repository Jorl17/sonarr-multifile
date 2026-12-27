import React from 'react';
import ActionButton from './ActionButton';
import multifileText from './multifileText';
import styles from './PrepareForOfficialButton.css';

interface Preparation {
  changes: string[];
  extraFiles: string[];
}

function renderResult({ changes, extraFiles }: Preparation) {
  return (
    <>
      {changes.length ? (
        <>
          <div>{multifileText('PrepareForOfficialChanges')}</div>
          <ul>
            {changes.map((change) => (
              <li key={change}>{change}</li>
            ))}
          </ul>
        </>
      ) : (
        <p>{multifileText('PrepareForOfficialNoChanges')}</p>
      )}

      {extraFiles.length ? (
        <>
          <div>{multifileText('PrepareForOfficialExtraFiles')}</div>
          <ul className={styles.files}>
            {extraFiles.map((path) => (
              <li key={path}>{path}</li>
            ))}
          </ul>
        </>
      ) : null}
    </>
  );
}

/** Changes the settings with which the official version could replace or
 * delete kept files. */
function PrepareForOfficialButton() {
  return (
    <ActionButton
      path="/actions/prepare-for-official"
      label={multifileText('PrepareForOfficial')}
      message={multifileText('PrepareForOfficialMessage')}
      renderResult={renderResult}
    />
  );
}

export default PrepareForOfficialButton;
