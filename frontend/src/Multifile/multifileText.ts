// The texts of the multifile additions. The official translations come from
// the server and are not changed, so that they can be merged without conflicts.
const texts = {
  Copy: 'Copy',
  CopyUnknown: 'Unknown resolution',
  CopyMeasured: 'Measured from the file',
  CopySetByUser: '{copy}, set by you',
  SetCopy: 'Set Copy',

  Copies: 'Copies',
  CopiesSummary: 'The copies to keep side by side, such as 4K and 1080p',
  CopiesLoadError: 'Unable to load the copies',
  CopyName: 'Name',
  CopyStart: 'Lowest resolution of this copy',
  LowestStart: 'Lowest',
  RangeAll: 'All resolutions',
  RangeUpTo: 'Up to {resolution}',
  RangeBelow: 'Below {resolution}',
  RangeBetween: '{from} to {to}',
  CopyWithRange: '{copy} ({range})',
  AddCopy: 'Add Copy',
  RemoveCopy: 'Remove Copy',
  CopyNameRequired: 'Enter a name',
  CopyNameUsed: 'Another copy has this name',
  ChangeCopies: 'Change Copies',
  FilesChangeCopy: 'Files that change copy: {count}',
  FilesBecomeKept: 'Files that become kept: {count}',
  MoreFiles: 'And {count} more',

  Keep: 'Keep',
  KeepOn: 'Kept, never replaced. Click to allow replacing',
  KeepOff: 'Can be replaced by a better file. Click to keep',
  KeepError: 'Unable to change Keep',

  FileMissing: 'File is missing from disk',
  VersionsLoadError: 'Unable to load the versions',

  DeleteVersion: 'Delete File',
  DeleteVersionToRecycleBin: 'Move this file to the recycle bin?',
  DeleteVersionForGood:
    'Delete this file for good? There is no recycle bin, so it cannot be restored.',
  DeleteVersionUnknown:
    'Delete this file? Unable to check whether a recycle bin is set.',

  ReleaseResult: 'Result',
  ReleaseReplaces: 'Replaces',
  ReleaseAdds: 'Added as another file',
  ReleaseRefused: 'Refused',

  Versions: 'Versions',
  Episode: 'Episode',
  VersionsEmpty: 'No episode has more than one file',
  VersionsFilterEmpty: 'No episode matches the filter',
  FilterUnknownCopy: 'Unknown resolution',
  FilterSameCopy: 'Several files of one copy',
  FilterReplaceable: 'Can be replaced',
  Resolution: 'Resolution',

  UpgradeUntilHelpText: 'The default for the stop quality of each copy below',
  UpgradeCopy: 'Upgrade {copy} Copy',
  UpgradeCopyUntil: 'Upgrade {copy} Copy Until',
  StopQualityAny: 'Any',
  StopQualityDefault: '{quality} (default)',
  StopQualityOther: 'Default',
  ProfileCopiesLoadError: 'Unable to load the upgrade settings of the copies',
  ProfileCopiesSaveError:
    'The profile was saved, but not the upgrade settings of its copies',

  RemoveDownloads: 'Imported Downloads',
  RemoveDownloadsEnable: 'Remove Imported Downloads',
  RemoveDownloadsEnableHelpText:
    'Remove finished downloads and their data from the download client after import',
  RemoveAfterDays: 'Remove After',
  RemoveAfterDaysHelpText: '0 removes them right after import',
  RemoveAtRatio: 'Or At Ratio',
  RemoveAtRatioHelpText: 'Torrents only. Leave empty to use only the days',
  RemoveDownloadsLoadError: 'Unable to load the removal settings',
  Days: 'days',
  DaysRequired: 'Enter a number of days',

  NoRecycleBin:
    'No recycle bin is set, so no file can be replaced. Set one in the media management settings.',
  RecycleBinUnavailable:
    'The recycle bin is not available, so no file can be replaced or deleted. Check that its disk is mounted. To use an emptied folder, remove its path from the media management settings, save, and enter it again.',
  OpenMediaManagement: 'Media management settings',
  FirstScan: 'First scan',
  FirstScanProgress: '{done} of {total}',
  VanishedFile: 'Missing from disk: {relativePath}',
  ForgetVanishedFile: 'Allow automatic downloads again',
  RemoveWarning: 'Remove this warning',
  StatusLoadError: 'Unable to load the status of the versions',
  NoVersionIssues: 'No issues',
  ModifiedBuild: 'Modified Build',

  KeepAll: 'Keep All Files',
  KeepAllMessage:
    'Keep every file in the library? No file is replaced until you turn Keep off for it.',
  KeepAllDone: 'Files changed: {changed}',
  PrepareForOfficial: 'Prepare for the Official Version',
  PrepareForOfficialMessage:
    'The official version does not know Keep. This turns off upgrades in every profile and stops preferring propers and repacks.',
  PrepareForOfficialChanges: 'Changed',
  PrepareForOfficialNoChanges: 'Nothing had to be changed.',
  PrepareForOfficialExtraFiles:
    'These files stay on disk, but the official version does not manage them',
} as const;

export type MultifileTextKey = keyof typeof texts;

export default function multifileText(
  key: MultifileTextKey,
  tokens: Record<string, string | number> = {}
) {
  return texts[key].replace(/\{([a-z]+)\}/gi, (match, token) =>
    String(tokens[token] ?? match)
  );
}
