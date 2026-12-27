import React from 'react';
import { useMultifileStatus } from './useMultifile';
import styles from './ModifiedBuildName.css';

/** The name of the modified build, for next to the logo. */
function ModifiedBuildName() {
  const { data } = useMultifileStatus();

  return data ? <div className={styles.name}>{data.modifiedBuild}</div> : null;
}

export default ModifiedBuildName;
