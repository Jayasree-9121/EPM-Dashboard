import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'
import type { Job, JobFilters, Summary } from '../api/types'
import { JobDrawer } from '../components/JobDrawer'
import { JobTable } from '../components/JobTable'
import { StatusTiles } from '../components/StatusTiles'
import { STATUSES } from '../lib/format'

export function JobsPage() {
  const [filters, setFilters] = useState<JobFilters>({
    environment: '',
    application: '',
    status: '',
    hours: 0,
  })
  const [selected, setSelected] = useState<Job | null>(null)

  const jobsQ = useQuery({ queryKey: ['jobs', filters], queryFn: () => api.jobs(filters) })
  const tilesQ = useQuery({
    queryKey: ['jobs', { ...filters, status: '' }],
    queryFn: () => api.jobs({ ...filters, status: '' }),
  })
  const summary: Summary | undefined = tilesQ.data && {
    total: tilesQ.data.length,
    byStatus: STATUSES.map((s) => ({ status: s, count: tilesQ.data.filter((j) => j.status === s).length })),
    hoursWindow: filters.hours,
    generatedUtc: '',
  }
  const envsQ = useQuery({ queryKey: ['environments'], queryFn: api.environments })
  // Unfiltered list, used only to populate the application dropdown.
  const allJobsQ = useQuery({
    queryKey: ['jobs', 'all', filters.hours],
    queryFn: () => api.jobs({ environment: '', application: '', status: '', hours: filters.hours }),
  })

  const applications = useMemo(
    () => [...new Set((allJobsQ.data ?? []).map((j) => j.application))].sort(),
    [allJobsQ.data],
  )
  const set = (patch: Partial<JobFilters>) => setFilters((f) => ({ ...f, ...patch }))

  return (
    <>
      <div className="page-head">
        <h1>Jobs</h1>
        <span className="muted">{jobsQ.data ? `${jobsQ.data.length} jobs` : ''}</span>
      </div>

      <StatusTiles
        summary={summary}
        active={filters.status}
        onToggle={(s) => set({ status: filters.status === s ? '' : s })}
      />

      <section className="filters">
        <label>
          Environment
          <select value={filters.environment} onChange={(e) => set({ environment: e.target.value })}>
            <option value="">All</option>
            {(envsQ.data ?? []).map((e) => (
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
            <option value={0}>All time</option>
            <option value={24}>Last 24 hours</option>
            <option value={72}>Last 3 days</option>
            <option value={168}>Last 7 days</option>
          </select>
        </label>
      </section>

      {jobsQ.isError && <div className="banner">Could not load jobs: {String(jobsQ.error)}</div>}

      <JobTable jobs={jobsQ.data ?? []} onSelect={setSelected} />

      {selected && <JobDrawer job={selected} onClose={() => setSelected(null)} />}
    </>
  )
}
