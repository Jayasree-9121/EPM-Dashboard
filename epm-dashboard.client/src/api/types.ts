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
  id: number
  name: string
  url: string
}

export interface JobFilters {
  environment: string
  application: string
  status: string
  hours: number
}

export interface UserActivity {
  environment: string
  userName: string
  action: string
  timestamp: string | null
  ipAddress: string | null
  details: string | null
}

export interface EnvironmentActivityStatus {
  environment: string
  reachable: boolean
  error: string | null
  count: number
}

export interface UserActivitySnapshot {
  items: UserActivity[]
  environments: EnvironmentActivityStatus[]
}
