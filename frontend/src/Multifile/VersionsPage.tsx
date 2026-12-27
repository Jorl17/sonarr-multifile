import React, { useCallback, useMemo, useState } from 'react';
import Alert from 'Components/Alert';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import FilterMenu from 'Components/Menu/FilterMenu';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import TableRow from 'Components/Table/TableRow';
import EpisodeQuality from 'Episode/EpisodeQuality';
import { align, kinds } from 'Helpers/Props';
import formatBytes from 'Utilities/Number/formatBytes';
import translate from 'Utilities/String/translate';
import DeleteVersionButton from './DeleteVersionButton';
import EditCopyButton from './EditCopyButton';
import FileName from './FileName';
import getEpisodeName from './getEpisodeName';
import multifileText from './multifileText';
import OwnerLink from './OwnerLink';
import { useVersionOverview } from './useMultifile';
import Version, { VersionOwner } from './Version';
import VersionCell from './VersionCell';
import { versionColumns } from './versionColumns';
import styles from './VersionsPage.css';

const columns: Column[] = [
  { name: 'title', label: () => translate('Series'), isVisible: true },
  { name: 'episode', label: () => multifileText('Episode'), isVisible: true },
  ...versionColumns,
  {
    name: 'resolution',
    label: () => multifileText('Resolution'),
    isVisible: true,
  },
  { name: 'quality', label: () => translate('Quality'), isVisible: true },
  { name: 'size', label: () => translate('Size'), isVisible: true },
  { name: 'name', label: () => translate('RelativePath'), isVisible: true },
  { name: 'actions', label: '', isVisible: true },
];

const filterLabels = {
  all: () => translate('All'),
  unknownCopy: () => multifileText('FilterUnknownCopy'),
  sameCopy: () => multifileText('FilterSameCopy'),
  replaceable: () => multifileText('FilterReplaceable'),
};

type FilterKey = keyof typeof filterLabels;

const predicates: Record<FilterKey, (versions: Version[]) => boolean> = {
  all: () => true,
  unknownCopy: (versions) => versions.some((v) => !v.copyId),
  sameCopy: (versions) =>
    new Set(versions.map((v) => v.copyId)).size < versions.length,
  replaceable: (versions) => versions.some((v) => !v.keep),
};

const filters = Object.entries(filterLabels).map(([key, label]) => ({
  key,
  label,
  filters: [],
}));

interface VersionRowProps {
  owner: VersionOwner;
  version: Version;
  isFirst: boolean;
}

function VersionRow({ owner, version, isFirst }: VersionRowProps) {
  const { seriesId, title } = owner;
  const { quality, size, mediaInfo, relativePath } = version;

  return (
    <TableRow className={isFirst ? undefined : styles.continued}>
      <TableRowCell className={styles.title}>
        {isFirst ? <OwnerLink seriesId={seriesId} title={title} /> : null}
      </TableRowCell>

      <TableRowCell className={styles.title}>
        {isFirst ? getEpisodeName(owner) : null}
      </TableRowCell>

      {versionColumns.map(({ name }) => (
        <VersionCell key={name} name={name} version={version} />
      ))}

      <TableRowCell className={styles.resolution}>
        {mediaInfo?.resolution}
      </TableRowCell>

      <TableRowCell>
        <EpisodeQuality quality={quality} />
      </TableRowCell>

      <TableRowCell className={styles.size}>{formatBytes(size)}</TableRowCell>

      <TableRowCell className={styles.name}>
        <FileName name={relativePath} />
      </TableRowCell>

      <TableRowCell className={styles.actions}>
        <EditCopyButton version={version} />
        <DeleteVersionButton version={version} />
      </TableRowCell>
    </TableRow>
  );
}

/** Every episode with more than one file, to check how the files are sorted. */
function VersionsPage() {
  const { data, isLoading, error } = useVersionOverview();
  const [filterKey, setFilterKey] = useState<FilterKey>('all');

  const owners = useMemo(
    () => (data ?? []).filter((owner) => predicates[filterKey](owner.versions)),
    [data, filterKey]
  );

  const handleFilterSelect = useCallback((key: string | number) => {
    setFilterKey(key as FilterKey);
  }, []);

  return (
    <PageContent title={multifileText('Versions')}>
      <PageToolbar>
        <PageToolbarSection alignContent={align.RIGHT}>
          <FilterMenu
            alignMenu={align.RIGHT}
            selectedFilterKey={filterKey}
            filters={filters}
            customFilters={[]}
            onFilterSelect={handleFilterSelect}
          />
        </PageToolbarSection>
      </PageToolbar>

      <PageContentBody>
        {isLoading ? <LoadingIndicator /> : null}

        {error ? (
          <Alert kind={kinds.DANGER}>
            {multifileText('VersionsLoadError')}
          </Alert>
        ) : null}

        {data && !owners.length ? (
          <Alert kind={kinds.INFO}>
            {multifileText(
              data.length ? 'VersionsFilterEmpty' : 'VersionsEmpty'
            )}
          </Alert>
        ) : null}

        {owners.length ? (
          <Table columns={columns}>
            <TableBody>
              {owners.flatMap((owner) =>
                owner.versions.map((version, index) => (
                  <VersionRow
                    key={version.id}
                    owner={owner}
                    version={version}
                    isFirst={index === 0}
                  />
                ))
              )}
            </TableBody>
          </Table>
        ) : null}
      </PageContentBody>
    </PageContent>
  );
}

export default VersionsPage;
