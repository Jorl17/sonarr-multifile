import React from 'react';
import Column from 'Components/Table/Column';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import EpisodeFileRow from 'Episode/Summary/EpisodeFileRow';
import Version from './Version';
import { versionColumns } from './versionColumns';

interface EpisodeVersionsTableProps {
  versions: Version[];
  officialColumns: Column[];
  qualityCutoffNotMet: boolean;
  onDeleteEpisodeFile: () => void;
}

/** The official file table of an episode with a row for each version. */
function EpisodeVersionsTable({
  versions,
  officialColumns,
  qualityCutoffNotMet,
  onDeleteEpisodeFile,
}: EpisodeVersionsTableProps) {
  const columns = [...versionColumns, ...officialColumns];

  return (
    <Table columns={columns}>
      <TableBody>
        {versions.map((version) => (
          <EpisodeFileRow
            key={version.id}
            {...version}
            version={version}
            qualityCutoffNotMet={version.isMain && qualityCutoffNotMet}
            columns={columns}
            onDeleteEpisodeFile={onDeleteEpisodeFile}
          />
        ))}
      </TableBody>
    </Table>
  );
}

export default EpisodeVersionsTable;
