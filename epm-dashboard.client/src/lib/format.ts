import type { JobStatus } from '../api/types'

export const STATUSES: JobStatus[] = ['Running', 'Succeeded', 'Failed', 'Queued', 'Cancelled', 'Unknown']

export function formatDuration(seconds: number | null): string {
  if (seconds == null) return '-'
  const s = Math.round(seconds)
  const h = Math.floor(s / 3600)
  const m = Math.floor((s % 3600) / 60)
  const sec = s % 60
  if (h > 0) return `${h}h ${m}m`
  if (m > 0) return `${m}m ${sec}s`
  return `${sec}s`
}

export function formatTime(iso: string | null): string {
  return iso ? new Date(iso).toLocaleString() : '-'
}
