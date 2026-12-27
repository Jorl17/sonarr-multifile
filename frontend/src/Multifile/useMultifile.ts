import { useMutation, useQuery } from '@tanstack/react-query';
import { sumBy } from 'lodash';
import { useMemo } from 'react';
import { CopiesSummary, getCopiesSummary } from './Copy';
import multifileRequest, {
  QUERY_KEY,
  queryClient,
  refreshMultifile,
} from './multifileRequest';
import Version, { VersionOwner } from './Version';

export interface MultifileStatus {
  firstScan: { running: boolean; done: number; total: number };
  recycleBinSet: boolean;
  blockedOwners: { seriesId: number; title: string; reason: string }[];
  vanishedFiles: { seriesId: number; title: string; relativePath: string }[];
  warnings: { id: number; seriesId: number; title: string; message: string }[];
  version: string;
  modifiedBuild: string;
}

export interface RemovalConfig {
  removeDownloads: boolean;
  removeAfterDays: number;
  removeAtRatio: number | null;
}

export function useMultifileQuery<T>(path: string, staleTime = 0) {
  return useQuery(
    {
      queryKey: [QUERY_KEY, path],
      queryFn: () => multifileRequest<T>('GET', path),
      staleTime,
      retry: 1,
    },
    queryClient
  );
}

export function useVersions(seriesId: number, episodeId: number) {
  return useMultifileQuery<Version[]>(
    `/version?seriesId=${seriesId}&episodeId=${episodeId}`
  );
}

/** Every episode with more than one file. Each poster in the series list uses
 * this, so we load it once and again only after a change. */
export function useVersionOverview() {
  return useMultifileQuery<VersionOwner[]>('/overview', Infinity);
}

export function useEpisodeCopies(episodeId: number): CopiesSummary {
  const { data } = useVersionOverview();

  return useMemo(() => {
    const versions = (data ?? [])
      .flatMap((o) => o.versions)
      .filter((v) => v.episodeIds.includes(episodeId));

    return getCopiesSummary([versions]);
  }, [data, episodeId]);
}

/** The copies of all episodes of a series that have more than one. */
export function useSeriesCopies(seriesId: number): CopiesSummary {
  const { data } = useVersionOverview();

  return useMemo(() => {
    const owners = data?.filter((o) => o.seriesId === seriesId) ?? [];

    return getCopiesSummary(owners.map((o) => o.versions));
  }, [data, seriesId]);
}

function getExtraSize(owners: VersionOwner[]) {
  return sumBy(
    owners.flatMap((o) => o.versions),
    (v) => (v.isMain || v.missing ? 0 : v.size)
  );
}

/** The size of all files of a series or season. The official size contains
 * only the main files. */
export function useTotalSize(
  seriesId: number,
  officialSize: number,
  seasonNumber?: number
) {
  const { data } = useVersionOverview();

  return useMemo(() => {
    const owners = data?.filter(
      (o) =>
        o.seriesId === seriesId &&
        (seasonNumber === undefined || o.seasonNumber === seasonNumber)
    );

    return officialSize + getExtraSize(owners ?? []);
  }, [data, seriesId, seasonNumber, officialSize]);
}

/** The size of all extra files of some series. */
export function useLibraryExtraSize(series: { id: number }[]) {
  const { data } = useVersionOverview();

  return useMemo(() => {
    const ids = new Set(series.map(({ id }) => id));

    return getExtraSize(data?.filter((o) => ids.has(o.seriesId)) ?? []);
  }, [data, series]);
}

export function useMultifileStatus() {
  return useMultifileQuery<MultifileStatus>('/status');
}

export function useRemovalConfig() {
  return useMultifileQuery<RemovalConfig>('/config');
}

/** A change on the server. Afterwards we load the shown data again. */
export function useMultifileChange<TVariables, TResult = unknown>(
  change: (variables: TVariables) => Promise<TResult>,
  {
    onSuccess,
    onError,
    isRefreshedOnError = true,
  }: {
    onSuccess?: (result: TResult) => void;
    onError?: (error: Error) => void;
    /** False when new data can remove the component that shows the error. */
    isRefreshedOnError?: boolean;
  } = {}
) {
  return useMutation(
    {
      mutationFn: change,
      onSuccess,
      onError,
      onSettled: (_result, error) => {
        if (error && !isRefreshedOnError) {
          return;
        }

        refreshMultifile();
        refreshMultifile.flush();
      },
    },
    queryClient
  );
}
