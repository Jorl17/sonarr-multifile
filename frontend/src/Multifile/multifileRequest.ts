import { QueryClient } from '@tanstack/react-query';
import { debounce } from 'lodash';

type Method = 'GET' | 'PUT' | 'POST' | 'DELETE';

const { apiRoot, apiKey } = window.Sonarr;

export const QUERY_KEY = 'multifile';

export const queryClient = new QueryClient();

export async function apiRequest<T>(
  method: Method,
  path: string,
  body?: unknown
): Promise<T> {
  const response = await fetch(`${apiRoot}${path}`, {
    method,
    headers: { 'X-Api-Key': apiKey, 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });

  const text = await response.text();

  if (response.ok) {
    return (text ? JSON.parse(text) : undefined) as T;
  }

  throw new Error(getErrorMessage(text) ?? `Request failed: ${path}`);
}

export default function multifileRequest<T>(
  method: Method,
  path: string,
  body?: unknown
) {
  return apiRequest<T>(method, `/multifile${path}`, body);
}

/** The message of a bad request begins with the name of the error, and only
 * the content is the text for a person. Other errors have no content. */
function getErrorMessage(text: string): string | undefined {
  try {
    const { content, message } = JSON.parse(text);

    return content ?? message;
  } catch {
    return undefined;
  }
}

/** Load the data of all multifile queries on the page again. During an import
 * of many files this is called often, so we wait until the calls stop. */
export const refreshMultifile = debounce(
  () => {
    queryClient.invalidateQueries({ queryKey: [QUERY_KEY] });
  },
  500,
  { maxWait: 5000 }
);
