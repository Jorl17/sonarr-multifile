import React from 'react';
import { Error } from 'App/State/AppSectionState';
import Alert from 'Components/Alert';
import { kinds } from 'Helpers/Props';
import getErrorMessage from 'Utilities/Object/getErrorMessage';

const CONFLICT = 409;

/** The reason why the server refused to save. The official forms show only the
 * errors of single fields. */
function ConflictAlert({ error }: { error?: Error }) {
  if (error?.status !== CONFLICT) {
    return null;
  }

  return <Alert kind={kinds.DANGER}>{getErrorMessage(error)}</Alert>;
}

export default ConflictAlert;
