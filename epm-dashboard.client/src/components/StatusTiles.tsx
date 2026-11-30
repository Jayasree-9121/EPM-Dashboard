import type { JobStatus, Summary } from '../api/types'
import { STATUSES } from '../lib/format'

interface Props {
  summary?: Summary
  active?: string
  onToggle?: (status: JobStatus) => void
}

export function StatusTiles({ summary, active, onToggle }: Props) {
  const countOf = (s: JobStatus) => summary?.byStatus.find((c) => c.status === s)?.count ?? 0
  return (
    <section className="tiles">
      {STATUSES.map((s) => (
        <button
          key={s}
          className={`tile status-${s} ${active === s ? 'active' : ''}`}
          onClick={() => onToggle?.(s)}
          disabled={!onToggle}
        >
          <span className="tile-count">{countOf(s)}</span>
          <span className="tile-label">{s}</span>
        </button>
      ))}
    </section>
  )
}
