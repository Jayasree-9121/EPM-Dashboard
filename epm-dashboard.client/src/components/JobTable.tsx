import type { Job } from '../api/types'
import { formatDuration, formatTime } from '../lib/format'

interface Props {
  jobs: Job[]
  onSelect: (job: Job) => void
}

export function JobTable({ jobs, onSelect }: Props) {
  return (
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
          {jobs.map((j) => (
            <tr key={`${j.environment}-${j.application}-${j.id}`} onClick={() => onSelect(j)}>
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
          {jobs.length === 0 && (
            <tr>
              <td colSpan={8} className="empty">
                No jobs match the current filters.
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </div>
  )
}
