import React from 'react';
import Icon, { IconProps } from 'Components/Icon';
import Popover from 'Components/Tooltip/Popover';
import { icons, kinds, tooltipPositions } from 'Helpers/Props';
import CopySign from './CopySign';
import multifileText, { MultifileTextKey } from './multifileText';
import { ReleaseOutcome, ReleaseResult } from './Version';

const signs: Record<
  ReleaseOutcome,
  { icon: IconProps['name']; kind: IconProps['kind']; title: MultifileTextKey }
> = {
  replace: {
    icon: icons.REPLACE,
    kind: kinds.WARNING,
    title: 'ReleaseReplaces',
  },
  add: { icon: icons.ADD, kind: kinds.SUCCESS, title: 'ReleaseAdds' },
  refuse: {
    icon: icons.BLOCKLIST,
    kind: kinds.DANGER,
    title: 'ReleaseRefused',
  },
};

interface ReleaseResultSignProps {
  result: ReleaseResult;
}

function ReleaseResultSign({ result }: ReleaseResultSignProps) {
  const { outcome, copyId, replaces, message } = result;
  const { icon, kind, title } = signs[outcome];

  return (
    <Popover
      anchor={<Icon name={icon} kind={kind} />}
      title={multifileText(title)}
      body={
        <div>
          <CopySign copyId={copyId} /> {message}
          {replaces.map((relativePath) => (
            <div key={relativePath}>{relativePath}</div>
          ))}
        </div>
      }
      position={tooltipPositions.LEFT}
    />
  );
}

export default ReleaseResultSign;
