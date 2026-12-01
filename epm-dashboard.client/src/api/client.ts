import type {
  EnvironmentStatus,
  Job,
  JobDto,
  JobFilters,
  PagedResult,
  Summary,
} from './types'

const ENVIRONMENT = 'EPM'

/** Error message used while the server is still doing its first load from EPM (HTTP 503). */
export const LOADING = 'EPM_LOADING'

/** react-query helper: keep polling every few seconds while the server is still loading, otherwise stop. */
export const refetchWhileLoading = (q: { state: { error: Error | null } }) =>
  q.state.error?.message === LOADING ? 4000 : false

function toJob(d: JobDto): Job {
  return {
    id: d.jobId != null ? String(d.jobId) : d.jobName,
    environment: ENVIRONMENT,
    application: d.application,
    name: d.jobName,
    type: d.jobType,
    status: d.state,
    rawStatusCode: d.status,
    rawStatusText: d.descriptiveStatus,
    startTime: null,
    endTime: null,
    user: null,
    details: d.details,
    durationSeconds: null,
  }
}

async function get<T>(path: string, params: Record<string, string | number> = {}): Promise<T> {
  const qs = new URLSearchParams()
  for (const [k, v] of Object.entries(params)) if (v !== '' && v != null) qs.set(k, String(v))
  const query = qs.toString()
  const res = await fetch(`/api/${path}${query ? `?${query}` : ''}`)
  if (res.status === 503) throw new Error(LOADING)
  if (!res.ok) {
    let detail = ''
    try {
      detail = (await res.json()).detail ?? ''
    } catch {
      /* not JSON */
    }
    throw new Error(detail || `/api/${path} failed: ${res.status}`)
  }
  return res.json() as Promise<T>
}

// Filtering, paging and counting all happen on the server (against its 5-hour cache);
// the browser only ever holds the current page.
export const api = {
  jobs: async (f: JobFilters): Promise<PagedResult<Job>> => {
    const r = await get<PagedResult<JobDto>>('jobs', { ...f })
    return { ...r, items: r.items.map(toJob) }
  },

  summary: (application = ''): Promise<Summary> => get<Summary>('jobs/summary', { application }),

  applications: (): Promise<string[]> => get<string[]>('applications'),

  refresh: (): Promise<Response> => fetch('/api/cache/refresh', { method: 'POST' }),

  environments: async (): Promise<EnvironmentStatus[]> => {
    try {
      const c = await get<{
        loaded: boolean
        loadedUtc: string | null
        jobCount: number
        errors: Record<string, string>
        loading: boolean
        loadError: string | null
      }>('cache')
      const errs = Object.entries(c.errors).map(([app, e]) => `${app}: ${e}`)
      return [
        {
          name: ENVIRONMENT,
          reachable: (c.loaded || c.loading) && errs.length === 0 && !c.loadError,
          error: errs.length
            ? errs.join('\n')
            : (c.loadError ?? (c.loaded ? null : c.loading ? 'Loading from EPM…' : 'Not loaded yet')),
          lastRefreshedUtc: c.loadedUtc ?? new Date().toISOString(),
          jobCount: c.jobCount,
        },
      ]
    } catch (e) {
      return [
        {
          name: ENVIRONMENT,
          reachable: false,
          error: String(e),
          lastRefreshedUtc: new Date().toISOString(),
          jobCount: 0,
        },
      ]
    }
  },
}
