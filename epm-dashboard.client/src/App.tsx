import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api } from './api/client'
import type { Job, JobFilters, JobStatus } from './api/types'
import './App.css'

const STATUSES: JobStatus[] = ['Running', 'Succeeded', 'Failed', 'Queued', 'Cancelled']

function formatDuration(seconds: number | null): string {
  if (seconds == null) return '-'
  const s = Math.round(seconds)
  const h = Math.floor(s / 3600)
  const m = Math.floor((s % 3600) / 60)
  const sec = s % 60
  if (h > 0) return `${h}h ${m}m`
  if (m > 0) return `${m}m ${sec}s`
  return `${sec}s`
}

function formatTime(iso: string | null): string {
  return iso ? new Date(iso).toLocaleString() : '-'
}

function App() {
  const [filters, setFilters] = useState<JobFilters>({
    environment: '',
    application: '',
    status: '',
    hours: 24,
  })
  const [selected, setSelected] = useState<Job | null>(null)

  const jobsQ = useQuery({ queryKey: ['jobs', filters], queryFn: () => api.jobs(filters) })
  const summaryQ = useQuery({ queryKey: ['summary', filters], queryFn: () => api.summary(filters) })
  const envsQ = useQuery({ queryKey: ['environments'], queryFn: api.environments })
  // Unfiltered list, used only to populate the filter dropdowns.
  const allJobsQ = useQuery({
    queryKey: ['jobs', 'all', filters.hours],
    queryFn: () => api.jobs({ environment: '', application: '', status: '', hours: filters.hours }),
  })

  const applications = useMemo(
    () => [...new Set((allJobsQ.data ?? []).map((j) => j.application))].sort(),
    [allJobsQ.data],
  )
  const environments = envsQ.data ?? []
  const countOf = (s: JobStatus) => summaryQ.data?.byStatus.find((c) => c.status === s)?.count ?? 0
  const set = (patch: Partial<JobFilters>) => setFilters((f) => ({ ...f, ...patch }))

  return (
    <div className="app">
      <header className="topbar">
        <h1>EPM Job Dashboard</h1>
        <span className="muted">
          {summaryQ.dataUpdatedAt
            ? `Updated ${new Date(summaryQ.dataUpdatedAt).toLocaleTimeString()}`
            : 'Loading...'}
        </span>
      </header>

      {environments.some((e) => !e.reachable) && (
        <div className="banner">
          {environments
            .filter((e) => !e.reachable)
            .map((e) => (
              <div key={e.name}>
                <strong>{e.name}</strong> unreachable: {e.error}
              </div>
            ))}
        </div>
      )}

      <section className="tiles">
        {STATUSES.map((s) => (
          <button
            key={s}
            className={`tile status-${s} ${filters.status === s ? 'active' : ''}`}
            onClick={() => set({ status: filters.status === s ? '' : s })}
          >
            <span className="tile-count">{countOf(s)}</span>
            <span className="tile-label">{s}</span>
          </button>
        ))}
      </section>

      <section className="filters">
        <label>
          Environment
          <select value={filters.environment} onChange={(e) => set({ environment: e.target.value })}>
            <option value="">All</option>
            {environments.map((e) => (
              <option key={e.name}>{e.name}</option>
            ))}
          </select>
        </label>
        <label>
          Application
          <select value={filters.application} onChange={(e) => set({ application: e.target.value })}>
            <option value="">All</option>
            {applications.map((a) => (
              <option key={a}>{a}</option>
            ))}
          </select>
        </label>
        <label>
          Status
          <select value={filters.status} onChange={(e) => set({ status: e.target.value })}>
            <option value="">All</option>
            {STATUSES.map((s) => (
              <option key={s}>{s}</option>
            ))}
          </select>
        </label>
        <label>
          Window
          <select value={filters.hours} onChange={(e) => set({ hours: Number(e.target.value) })}>
            <option value={1}>Last hour</option>
            <option value={6}>Last 6 hours</option>
            <option value={24}>Last 24 hours</option>
            <option value={72}>Last 3 days</option>
            <option value={168}>Last 7 days</option>
          </select>
        </label>
      </section>

      {jobsQ.isError && <div className="banner">Could not load jobs: {String(jobsQ.error)}</div>}

      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Status</th>
              <th>Environment</th>
              <th>Application</th>
              <th>Job</th>
              <th>Type</th>
              <th>Started</th>
              <th>Duration</th>
              <th>User</th>
            </tr>
          </thead>
          <tbody>
            {(jobsQ.data ?? []).map((j) => (
              <tr key={`${j.environment}-${j.application}-${j.id}`} onClick={() => setSelected(j)}>
                <td>
                  <span className={`badge status-${j.status}`}>{j.status}</span>
                </td>
                <td>{j.environment}</td>
                <td>{j.application}</td>
                <td>{j.name}</td>
                <td>{j.type}</td>
                <td>{formatTime(j.startTime)}</td>
                <td>{formatDuration(j.durationSeconds)}</td>
                <td>{j.user ?? '-'}</td>
              </tr>
            ))}
            {jobsQ.data?.length === 0 && (
              <tr>
                <td colSpan={8} className="empty">
                  No jobs match the current filters.
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </div>

      {selected && (
        <aside className="drawer">
          <button className="close" onClick={() => setSelected(null)}>
            ×
          </button>
          <h2>{selected.name}</h2>
          <span className={`badge status-${selected.status}`}>{selected.status}</span>
          <dl>
            <dt>Job ID</dt>
            <dd>{selected.id}</dd>
            <dt>Environment / App</dt>
            <dd>
              {selected.environment} / {selected.application}
            </dd>
            <dt>Type</dt>
            <dd>{selected.type}</dd>
            <dt>Started</dt>
            <dd>{formatTime(selected.startTime)}</dd>
            <dt>Ended</dt>
            <dd>{formatTime(selected.endTime)}</dd>
            <dt>Duration</dt>
            <dd>{formatDuration(selected.durationSeconds)}</dd>
            <dt>User</dt>
            <dd>{selected.user ?? '-'}</dd>
            <dt>Oracle status</dt>
            <dd>
              {selected.rawStatusCode ?? '-'} {selected.rawStatusText ?? ''}
            </dd>
            <dt>Details</dt>
            <dd className="details">{selected.details ?? 'None'}</dd>
          </dl>
        </aside>
      )}
    </div>
  )
}

export default App
