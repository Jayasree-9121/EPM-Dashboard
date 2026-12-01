export type JobStatus = 'Queued' | 'Running' | 'Succeeded' | 'Failed' | 'Cancelled' | 'Unknown'

/** Server-side page returned by GET /api/jobs. */
export interface PagedResult<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
  totalPages: number
}

/** Shape of one item in GET /api/jobs (JobModel). */
export interface JobDto {
  application: string
  jobName: string
  jobType: string
  jobId: number | null
  status: number | null
  state: JobStatus
  descriptiveStatus: string | null
  details: string | null
  links: { relation: string; href: string; action: string }[]
}

export interface Job {
  id: string
  environment: string
  application: string
  name: string
  type: string
  status: JobStatus
  rawStatusCode: number | null
  rawStatusText: string | null
  startTime: string | null
  endTime: string | null
  user: string | null
  details: string | null
  durationSeconds: number | null
}

export interface StatusCount {
  status: JobStatus
  count: number
}

export interface Summary {
  total: number
  byStatus: StatusCount[]
}

export interface EnvironmentStatus {
  name: string
  reachable: boolean
  error: string | null
  lastRefreshedUtc: string
  jobCount: number
}

export interface JobFilters {
  application: string
  status: string
  search: string
  page: number
  pageSize: number
}
