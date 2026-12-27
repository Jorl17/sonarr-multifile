import multifileText from './multifileText';

/** The columns we add to the official table with the files of an episode. */
export const versionColumns = [
  {
    name: 'copy',
    label: () => multifileText('Copy'),
    isVisible: true,
  },
  {
    name: 'keep',
    label: () => multifileText('Keep'),
    isVisible: true,
  },
];
