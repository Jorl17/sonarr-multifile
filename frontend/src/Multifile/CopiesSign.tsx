import React from 'react';
import { CopiesSummary } from './Copy';
import CopySign from './CopySign';
import useCopies from './useCopies';

interface CopiesSignProps extends CopiesSummary {
  className: string;
}

/** The signs for an item with files of more than one copy, or with a file of
 * which the copy is unknown. */
function CopiesSign({ copyIds, hasUnknownCopy, className }: CopiesSignProps) {
  const { data: copies = [] } = useCopies();

  if (!copyIds.length && !hasUnknownCopy) {
    return null;
  }

  return (
    <span className={className}>
      {copies
        .filter(({ id }) => copyIds.includes(id))
        .map(({ id }) => (
          <CopySign key={id} copyId={id} />
        ))}
      {hasUnknownCopy ? <CopySign /> : null}
    </span>
  );
}

export default CopiesSign;
