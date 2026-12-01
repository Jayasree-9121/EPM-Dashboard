import { useEffect, useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { api, LOADING, refetchWhileLoading } from '../api/client'
import type { Job, JobFilters } from '../api/types'
import { JobDrawer } from '../components/JobDrawer'
import { JobTable } from '../components/JobTable'
import { Pagination } from '../components/Pagination'
import { StatusTiles } from '../components/StatusTiles'
import { STATUSES } from '../lib/format'

export function JobsPage() {
  const [filters, setFilters] = useState<JobFilters>({
    application: '',
    status: '',
    search: '',
    page: 1,
    pageSize: 25,
  })
  const [searchText, setSearchText] = useState('')
  const [selected, setSelected] = useState<Job | null>(null)

  // Debounce typing so the API is not hit on every keystroke.
  useEffect(() => {
    const t = setTimeout(
      () => setFilters((f) => (f.search === searchText ? f : { ...f, search: searchText, page: 1 })),
      300,
    )
    return () => clearTimeout(t)
  }, [searchText])

  // Any filter change returns to page 1.
  const set = (patch: Partial<JobFilters>) => setFilters((f) => ({ ...f, page: 1, ...patch }))

  const jobsQ = useQuery({
    queryKey: ['jobs', filters],
    queryFn: () => api.jobs(filters),
    placeholderData: keepPreviousData, // keep the old page visible while the next one loads
    retry: false,
    refetchInterval: refetchWhileLoading,
  })
  const summaryQ = useQuery({
    queryKey: ['summary', filters.application],
    queryFn: () => api.summary(filters.application),
    retry: false,
    refetchInterval: refetchWhileLoading,
  })
  const appsQ = useQuery({
    queryKey: ['applications'],
    queryFn: api.applications,
    retry: false,
    refetchInterval: refetchWhileLoading,
  })
  const loading = jobsQ.error?.message === LOADING

  const result = jobsQ.data

  return (
    <>
      <div className="page-head">
        <h1>Jobs</h1>
        <span className="muted">{result ? `${result.total} jobs` : jobsQ.isLoading ? 'Loading…' : ''}</span>
      </div>

      <StatusTiles
        summary={summaryQ.data}
        active={filters.status}
        onToggle={(s) => set({ status: filters.status === s ? '' : s })}
      />

      <section className="filters">
        <label>
          Application
          <select value={filters.application} onChange={(e) => set({ application: e.target.value })}>
            <option value="">All</option>
            {(appsQ.data ?? []).map((a) => (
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
          Search
          <input value={searchText} onChange={(e) => setSearchText(e.target.value)} placeholder="Job name or type" />
        </label>
      </section>

      {loading && (
        <div className="banner">
          Loading jobs and statuses from Oracle EPM. The first load runs every job and can take several minutes; this page
          updates automatically.
        </div>
      )}
      {jobsQ.isError && !loading && <div className="banner">Could not load jobs: {String(jobsQ.error)}</div>}

      <JobTable jobs={result?.items ?? []} onSelect={setSelected} />

      {result && (
        <Pagination
          page={result.page}
          totalPages={result.totalPages}
          total={result.total}
          pageSize={result.pageSize}
          onPage={(page) => setFilters((f) => ({ ...f, page }))}
          onPageSize={(pageSize) => set({ pageSize })}
        />
      )}

      {selected && <JobDrawer job={selected} onClose={() => setSelected(null)} />}
    </>
  )
}
