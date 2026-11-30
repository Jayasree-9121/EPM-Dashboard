import type { Job } from '../api/types'
import { formatDuration, formatTime } from '../lib/format'

interface Props {
  job: Job
  onClose: () => void
}

export function JobDrawer({ job, onClose }: Props) {
  return (
    <aside className="drawer">
      <button className="close" onClick={onClose} aria-label="Close">
        ×
      </button>
      <h2>{job.name}</h2>
      <span className={`badge status-${job.status}`}>{job.status}</span>
      <dl>
        <dt>Job ID</dt>
        <dd>{job.id}</dd>
        <dt>Environment / App</dt>
        <dd>
          {job.environment} / {job.application}
        </dd>
        <dt>Type</dt>
        <dd>{job.type}</dd>
        <dt>Started</dt>
        <dd>{formatTime(job.startTime)}</dd>
        <dt>Ended</dt>
        <dd>{formatTime(job.endTime)}</dd>
        <dt>Duration</dt>
        <dd>{formatDuration(job.durationSeconds)}</dd>
        <dt>User</dt>
        <dd>{job.user ?? '-'}</dd>
        <dt>Oracle status</dt>
        <dd>
          {job.rawStatusCode ?? '-'} {job.rawStatusText ?? ''}
        </dd>
        <dt>Details</dt>
        <dd className="details">{job.details ?? 'None'}</dd>
      </dl>
    </aside>
  )
}
