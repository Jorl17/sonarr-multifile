import React from 'react';
import ActionButton from './ActionButton';
import multifileText from './multifileText';

function renderResult({ changed }: { changed: number }) {
  return multifileText('KeepAllDone', { changed });
}

/** Turns on Keep for every file. */
function KeepAllButton() {
  return (
    <ActionButton
      path="/actions/keep-all"
      label={multifileText('KeepAll')}
      message={multifileText('KeepAllMessage')}
      renderResult={renderResult}
    />
  );
}

export default KeepAllButton;
