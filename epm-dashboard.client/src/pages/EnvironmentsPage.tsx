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
          <div key={e.id} className="env-card">
            <div className="env-title">
              <h2>{e.name}</h2>
            </div>
            <dl>
              <dt>URL</dt>
              <dd className="details">
                {/^https?:\/\//i.test(e.url) ? (
                  <a
                    className="env-link"
                    href={`${e.url.replace(/\/+$/, '')}/HyperionPlanning`}
                    title={`${e.url.replace(/\/+$/, '')}/HyperionPlanning`}
                    target="_blank"
                    rel="noopener noreferrer"
                  >
                    {`${e.url.replace(/\/+$/, '')}/HyperionPlanning`}
                  </a>
                ) : (
                  e.url
                )}
              </dd>
            </dl>
          </div>
        ))}
      </div>
    </>
  )
}
