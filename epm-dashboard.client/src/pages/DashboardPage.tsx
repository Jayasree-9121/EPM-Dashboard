import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { api } from '../api/client'
import type { Job, JobFilters } from '../api/types'
import { JobDrawer } from '../components/JobDrawer'
import { JobTable } from '../components/JobTable'
import { StatusTiles } from '../components/StatusTiles'

const base: JobFilters = { environment: '', application: '', status: '', hours: 24 }

export function DashboardPage() {
  const [selected, setSelected] = useState<Job | null>(null)
  const summaryQ = useQuery({ queryKey: ['summary', base], queryFn: () => api.summary(base) })
  const failedQ = useQuery({
    queryKey: ['jobs', { ...base, status: 'Failed' }],
    queryFn: () => api.jobs({ ...base, status: 'Failed' }),
  })
  const runningQ = useQuery({
    queryKey: ['jobs', { ...base, status: 'Running' }],
    queryFn: () => api.jobs({ ...base, status: 'Running' }),
  })

  return (
    <>
      <div className="page-head">
        <h1>Dashboard</h1>
        <span className="muted">Last 24 hours</span>
      </div>

      <StatusTiles summary={summaryQ.data} />

      <div className="section-head">
        <h2>Needs attention: failed jobs</h2>
        <Link to="/jobs">View all jobs →</Link>
      </div>
      <JobTable jobs={(failedQ.data ?? []).slice(0, 8)} onSelect={setSelected} />

      <div className="section-head">
        <h2>Currently running</h2>
      </div>
      <JobTable jobs={(runningQ.data ?? []).slice(0, 8)} onSelect={setSelected} />

      {selected && <JobDrawer job={selected} onClose={() => setSelected(null)} />}
    </>
  )
}
