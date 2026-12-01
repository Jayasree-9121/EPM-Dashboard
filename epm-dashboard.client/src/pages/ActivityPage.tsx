import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'
import type { UserActivity } from '../api/types'

type View = 'last' | 'all'

interface LastLogin extends UserActivity {
  logins: number
}

function fmt(t: string | null) {
  return t ? new Date(t).toLocaleString() : '—'
}

export function ActivityPage() {
  const [view, setView] = useState<View>('last')
  const [hours, setHours] = useState(720)
  const [environment, setEnvironment] = useState('')
  const [search, setSearch] = useState('')

  const q = useQuery({ queryKey: ['activity', hours], queryFn: () => api.activity(hours) })
  const failed = (q.data?.environments ?? []).filter((e) => !e.reachable)

  const events = useMemo(() => {
    const term = search.trim().toLowerCase()
    return (q.data?.items ?? []).filter(
      (a) => (!environment || a.environment === environment) && (!term || a.userName.toLowerCase().includes(term)),
    )
  }, [q.data, environment, search])

  // One row per user per environment: their most recent login and how many logins in the window.
  const lastLogins = useMemo(() => {
    const map = new Map<string, LastLogin>()
    for (const a of events) {
      const key = `${a.environment}|${a.userName.toLowerCase()}`
      const cur = map.get(key)
      if (!cur) map.set(key, { ...a, logins: 1 })
      else {
        cur.logins++
        if ((a.timestamp ?? '') > (cur.timestamp ?? '')) {
          cur.timestamp = a.timestamp
          cur.ipAddress = a.ipAddress
        }
      }
    }
    return [...map.values()].sort((x, y) => (y.timestamp ?? '').localeCompare(x.timestamp ?? ''))
  }, [events])

  const count = view === 'last' ? lastLogins.length : events.length

  return (
    <>
      <div className="page-head">
        <h1>User Activity</h1>
        <span className="muted">{q.data ? `${count} ${view === 'last' ? 'users' : 'events'}` : ''}</span>
      </div>

      <section className="filters">
        <label>
          View
          <select value={view} onChange={(e) => setView(e.target.value as View)}>
            <option value="last">Last login per user</option>
            <option value="all">All login events</option>
          </select>
        </label>
        <label>
          Environment
          <select value={environment} onChange={(e) => setEnvironment(e.target.value)}>
            <option value="">All</option>
            {(q.data?.environments ?? []).map((e) => (
              <option key={e.environment}>{e.environment}</option>
            ))}
          </select>
        </label>
        <label>
          User
          <input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Search user…" />
        </label>
        <label>
          Window
          <select value={hours} onChange={(e) => setHours(Number(e.target.value))}>
            <option value={24}>Last 24 hours</option>
            <option value={168}>Last 7 days</option>
            <option value={720}>Last 30 days</option>
            <option value={2160}>Last 90 days</option>
            <option value={2880}>Last 120 days</option>
          </select>
        </label>
      </section>

      {q.isError && <div className="banner">Could not load user activity: {String(q.error)}</div>}
      {failed.map((e) => (
        <div key={e.environment} className="banner">
          {e.environment}: {e.error}
        </div>
      ))}

      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>User</th>
              <th>Environment</th>
              <th>{view === 'last' ? 'Last login' : 'Time'}</th>
              <th>IP address</th>
              {view === 'last' ? <th>Logins in window</th> : <th>Action</th>}
            </tr>
          </thead>
          <tbody>
            {view === 'last'
              ? lastLogins.map((a) => (
                  <tr key={`${a.environment}|${a.userName}`}>
                    <td>{a.userName}</td>
                    <td>{a.environment}</td>
                    <td>{fmt(a.timestamp)}</td>
                    <td>{a.ipAddress ?? '—'}</td>
                    <td>{a.logins}</td>
                  </tr>
                ))
              : events.map((a, i) => (
                  <tr key={i}>
                    <td>{a.userName}</td>
                    <td>{a.environment}</td>
                    <td>{fmt(a.timestamp)}</td>
                    <td>{a.ipAddress ?? '—'}</td>
                    <td>{a.action}</td>
                  </tr>
                ))}
            {q.isLoading && (
              <tr>
                <td colSpan={5}>Loading…</td>
              </tr>
            )}
            {!q.isLoading && count === 0 && (
              <tr>
                <td colSpan={5}>No logins found in this window.</td>
              </tr>
            )}
          </tbody>
        </table>
      </div>
    </>
  )
}
