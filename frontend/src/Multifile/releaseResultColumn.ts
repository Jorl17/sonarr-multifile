import React from 'react';
import Icon from 'Components/Icon';
import Column from 'Components/Table/Column';
import { icons } from 'Helpers/Props';
import multifileText from './multifileText';

/** The column we add to the interactive search, before the rejections. */
const releaseResultColumn: Column = {
  name: 'multifile',
  label: React.createElement(Icon, {
    name: icons.REPLACE,
    title: () => multifileText('ReleaseResult'),
  }),
  isVisible: true,
};

export default releaseResultColumn;
