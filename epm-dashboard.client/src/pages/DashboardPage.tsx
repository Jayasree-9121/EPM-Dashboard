import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { api, LOADING, refetchWhileLoading } from '../api/client'
import type { Job, JobFilters } from '../api/types'
import { JobDrawer } from '../components/JobDrawer'
import { JobTable } from '../components/JobTable'
import { StatusTiles } from '../components/StatusTiles'

const base: JobFilters = { application: '', status: '', search: '', page: 1, pageSize: 8 }

export function DashboardPage() {
  const [selected, setSelected] = useState<Job | null>(null)
  const poll = { retry: false, refetchInterval: refetchWhileLoading } as const
  const summaryQ = useQuery({ queryKey: ['summary', ''], queryFn: () => api.summary(), ...poll })
  const failedQ = useQuery({
    queryKey: ['jobs', { ...base, status: 'Failed' }],
    queryFn: () => api.jobs({ ...base, status: 'Failed' }),
    ...poll,
  })
  const runningQ = useQuery({
    queryKey: ['jobs', { ...base, status: 'Running' }],
    queryFn: () => api.jobs({ ...base, status: 'Running' }),
    ...poll,
  })
  const loading = summaryQ.error?.message === LOADING
  const failed = !loading && (summaryQ.isError || failedQ.isError || runningQ.isError)

  return (
    <>
      <div className="page-head">
        <h1>Dashboard</h1>
        <span className="muted">Latest run per job</span>
      </div>

      {loading && (
        <div className="banner">
          Loading jobs and statuses from Oracle EPM. The first load runs every job and can take several minutes; this page
          updates automatically.
        </div>
      )}
      {failed && <div className="banner">Could not load jobs: {String(summaryQ.error ?? failedQ.error ?? runningQ.error)}</div>}

      <StatusTiles summary={summaryQ.data} />

      <div className="section-head">
        <h2>Needs attention: failed jobs</h2>
        <Link to="/jobs">View all jobs →</Link>
      </div>
      <JobTable jobs={failedQ.data?.items ?? []} onSelect={setSelected} />

      <div className="section-head">
        <h2>Currently running</h2>
      </div>
      <JobTable jobs={runningQ.data?.items ?? []} onSelect={setSelected} />

      {selected && <JobDrawer job={selected} onClose={() => setSelected(null)} />}
    </>
  )
}
