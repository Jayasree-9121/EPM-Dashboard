import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'

export function EnvironmentsPage() {
  const envsQ = useQuery({ queryKey: ['environments'], queryFn: api.environments })
  const envs = envsQ.data ?? []

  return (
    <>
      <div className="page-head">
        <h1>Environments</h1>
        <span className="muted">{envs.length} configured</span>
      </div>

      {envsQ.isError && <div className="banner">Could not load environments: {String(envsQ.error)}</div>}

      <div className="env-grid">
        {envs.map((e) => (
          <div key={e.name} className={`env-card ${e.reachable ? 'ok' : 'bad'}`}>
            <div className="env-title">
              <h2>{e.name}</h2>
              <span className={`badge ${e.reachable ? 'status-Succeeded' : 'status-Failed'}`}>
                {e.reachable ? 'Reachable' : 'Unreachable'}
              </span>
            </div>
            <dl>
              <dt>Jobs loaded</dt>
              <dd>{e.jobCount}</dd>
              <dt>Last refreshed</dt>
              <dd>{new Date(e.lastRefreshedUtc).toLocaleString()}</dd>
              {e.error && (
                <>
                  <dt>Error</dt>
                  <dd className="details">{e.error}</dd>
                </>
              )}
            </dl>
          </div>
        ))}
      </div>
    </>
  )
}
