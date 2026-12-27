import React, { Fragment } from 'react';

interface FileNameProps {
  name: string;
}

// A separator that is not the dot of the extension.
const BREAK_AFTER = /(?<=[._\-/\\])(?!\w{2,4}$)/;

/** A file name that wraps after a separator instead of inside a word or
 * before the extension. */
function FileName({ name }: FileNameProps) {
  const parts = name.split(BREAK_AFTER);

  return (
    <>
      {parts.map((part, index) => (
        <Fragment key={index}>
          {part}
          <wbr />
        </Fragment>
      ))}
    </>
  );
}

export default FileName;
