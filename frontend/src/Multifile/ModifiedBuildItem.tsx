import React from 'react';
import DescriptionListItem from 'Components/DescriptionList/DescriptionListItem';
import multifileText from './multifileText';
import { useMultifileStatus } from './useMultifile';

function ModifiedBuildItem() {
  const { data } = useMultifileStatus();

  if (!data) {
    return null;
  }

  return (
    <DescriptionListItem
      title={multifileText('ModifiedBuild')}
      data={data.modifiedBuild}
    />
  );
}

export default ModifiedBuildItem;
