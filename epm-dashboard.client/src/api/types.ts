export type JobStatus = 'Queued' | 'Running' | 'Succeeded' | 'Failed' | 'Cancelled' | 'Unknown'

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
  hoursWindow: number
  generatedUtc: string
}

export interface EnvironmentStatus {
  name: string
  reachable: boolean
  error: string | null
  lastRefreshedUtc: string
  jobCount: number
}

export interface JobFilters {
  environment: string
  application: string
  status: string
  hours: number
}
