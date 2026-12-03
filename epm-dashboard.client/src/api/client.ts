import type { EnvironmentStatus, Job, JobFilters, Summary, UserActivitySnapshot } from './types'

async function get<T>(path: string, params: Record<string, string | number>): Promise<T> {
  const qs = new URLSearchParams()
  for (const [k, v] of Object.entries(params)) {
    if (v !== '' && v !== undefined) qs.set(k, String(v))
  }
  const res = await fetch(`${path}?${qs}`)
  if (!res.ok) throw new Error(`${path} failed: ${res.status}`)
  return res.json() as Promise<T>
}

// The server returns every stored job; filtering happens here. hours <= 0 means "all time".
export function filterJobs(jobs: Job[], f: JobFilters): Job[] {
  const cutoff = f.hours > 0 ? Date.now() - f.hours * 3600_000 : null
  return jobs.filter((j) => {
    if (f.environment && j.environment.toLowerCase() !== f.environment.toLowerCase()) return false
    if (f.application && j.application.toLowerCase() !== f.application.toLowerCase()) return false
    if (f.status && j.status !== f.status) return false
    if (cutoff !== null && j.status !== 'Running') {
      const t = j.startTime ? new Date(j.startTime).getTime() : 0
      if (t < cutoff) return false
    }
    return true
  })
}

export const api = {
  jobs: async (f: JobFilters) => filterJobs(await get<Job[]>('/api/jobs', {}), f),
  summary: (f: JobFilters) =>
    get<Summary>('/api/summary', {
      environment: f.environment,
      application: f.application,
      hours: f.hours,
    }),
  environments: () => get<EnvironmentStatus[]>('/api/environments', {}),
  activity: (hours: number) => get<UserActivitySnapshot>('/api/activity', { hours }),
}
