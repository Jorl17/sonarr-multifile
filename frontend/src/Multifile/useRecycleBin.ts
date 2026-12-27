import { useQuery } from '@tanstack/react-query';
import { apiRequest, QUERY_KEY, queryClient } from './multifileRequest';
import { MultifileStatus, useMultifileStatus } from './useMultifile';

/** Unavailable means that a path is set, but its folder is missing or empty. */
export type RecycleBinState = 'available' | 'unavailable' | 'notSet';

interface MediaManagementConfig {
  recycleBin?: string;
}

function getState(
  status: MultifileStatus | undefined,
  config: MediaManagementConfig | undefined
): RecycleBinState | undefined {
  if (status?.recycleBinSet) {
    return 'available';
  }

  if (!status || !config) {
    return undefined;
  }

  return config.recycleBin ? 'unavailable' : 'notSet';
}

/** The state is undefined while we load it, and when that failed. */
export default function useRecycleBin() {
  const status = useMultifileStatus();
  const config = useQuery(
    {
      queryKey: [QUERY_KEY, 'mediaManagement'],
      queryFn: () =>
        apiRequest<MediaManagementConfig>('GET', '/config/mediamanagement'),
      retry: 1,
    },
    queryClient
  );

  return {
    state: getState(status.data, config.data),
    isLoading: status.isLoading || config.isLoading,
    error: status.error ?? config.error,
  };
}
