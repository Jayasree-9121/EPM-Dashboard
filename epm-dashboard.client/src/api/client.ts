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

export const api = {
  jobs: (f: JobFilters) =>
    get<Job[]>('/api/jobs', {
      environment: f.environment,
      application: f.application,
      status: f.status,
      hours: f.hours,
    }),
  summary: (f: JobFilters) =>
    get<Summary>('/api/summary', {
      environment: f.environment,
      application: f.application,
      hours: f.hours,
    }),
  environments: () => get<EnvironmentStatus[]>('/api/environments', {}),
  activity: (hours: number) => get<UserActivitySnapshot>('/api/activity', { hours }),
}
