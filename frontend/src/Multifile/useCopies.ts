import { useMutation } from '@tanstack/react-query';
import Copy from './Copy';
import CopyChangePreview from './CopyChangePreview';
import multifileRequest, { QUERY_KEY, queryClient } from './multifileRequest';
import { useMultifileChange, useMultifileQuery } from './useMultifile';

const COPIES_PATH = '/copy';

/** The list of copies, highest start first. Every sign uses it, so we load it
 * once and again only after a change. */
export default function useCopies() {
  return useMultifileQuery<Copy[]>(COPIES_PATH, Infinity);
}

/** A copy in a changed list. A new copy has no id. */
export type CopyDraft = Pick<Copy, 'name' | 'start'> & { id: number | null };

/** Get the effects of a changed list on the files. Nothing is saved. */
export function useCopiesPreview(
  onSuccess: (preview: CopyChangePreview) => void
) {
  return useMutation(
    {
      mutationFn: (copies: CopyDraft[]) =>
        multifileRequest<CopyChangePreview>('POST', `${COPIES_PATH}/preview`, {
          copies,
        }),
      onSuccess,
    },
    queryClient
  );
}

interface CopiesSave {
  token: string;
  copies: CopyDraft[];
}

export function useSaveCopies({
  onSuccess,
  onError,
}: {
  onSuccess: () => void;
  onError: () => void;
}) {
  return useMultifileChange(
    (save: CopiesSave) => multifileRequest<Copy[]>('PUT', COPIES_PATH, save),
    {
      onSuccess: (copies) => {
        queryClient.setQueryData([QUERY_KEY, COPIES_PATH], copies);
        onSuccess();
      },
      onError,
    }
  );
}

export interface ProfileCopy {
  copyId: number;
  upgradesEnabled: boolean;
  stopQualityId?: number | null;
  stopQualityIsDefault: boolean;
  /** The stop quality in use. Missing when any file is good enough. */
  effectiveStopQualityId?: number | null;
}

export interface ProfileCopies {
  qualityProfileId: number;
  copies: ProfileCopy[];
}

export function useProfileCopies() {
  return useMultifileQuery<ProfileCopies[]>('/profilecopy');
}
