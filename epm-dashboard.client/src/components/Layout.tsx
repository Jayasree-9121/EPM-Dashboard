import { useEffect, useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useIsFetching, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../api/client'

type Theme = 'system' | 'light' | 'dark'

const NAV = [
  { to: '/', label: 'Dashboard', icon: '▦', end: true },
  { to: '/jobs', label: 'Jobs', icon: '☰', end: false },
  { to: '/environments', label: 'Environments', icon: '◉', end: false },
]

function loadTheme(): Theme {
  try {
    const t = localStorage.getItem('theme')
    if (t === 'light' || t === 'dark') return t
  } catch {
    /* storage unavailable */
  }
  return 'system'
}

export function Layout() {
  const [theme, setTheme] = useState<Theme>(loadTheme)
  const [navOpen, setNavOpen] = useState(false)
  const queryClient = useQueryClient()
  const fetching = useIsFetching()
  const envsQ = useQuery({ queryKey: ['environments'], queryFn: api.environments })

  useEffect(() => {
    if (theme === 'system') document.documentElement.removeAttribute('data-theme')
    else document.documentElement.setAttribute('data-theme', theme)
    try {
      localStorage.setItem('theme', theme)
    } catch {
      /* storage unavailable */
    }
  }, [theme])

  const envs = envsQ.data ?? []
  const down = envs.filter((e) => !e.reachable).length
  const nextTheme: Record<Theme, Theme> = { system: 'light', light: 'dark', dark: 'system' }

  return (
    <div className="shell">
      <header className="header">
        <button className="icon-btn menu-btn" onClick={() => setNavOpen((o) => !o)} aria-label="Toggle menu">
          ☰
        </button>
        <div className="brand">
          {/* <span className="logo">E</span> */}
          <span className="brand-name text-center">EPM Job Monitor</span>
        </div>

        <div className="header-spacer" />

        <span
          className={`health ${envs.length === 0 ? '' : down === 0 ? 'ok' : 'bad'}`}
          title={envs.map((e) => `${e.name}: ${e.reachable ? 'OK' : e.error}`).join('\n')}
        >
          {envs.length === 0
            ? 'Checking…'
            : down === 0
              ? `${envs.length} environments healthy`
              : `${down} of ${envs.length} unreachable`}
        </span>

        <span className="muted updated">
          {envsQ.dataUpdatedAt ? `Updated ${new Date(envsQ.dataUpdatedAt).toLocaleTimeString()}` : ''}
        </span>

        <button
          className="icon-btn"
          onClick={() => queryClient.invalidateQueries()}
          disabled={fetching > 0}
          title="Refresh now"
          aria-label="Refresh"
        >
          <span className={fetching > 0 ? 'spin' : ''}>⟳</span>
        </button>
        <button
          className="icon-btn theme-btn"
          onClick={() => setTheme(nextTheme[theme])}
          title={`Theme: ${theme} (click to change)`}
          aria-label="Change theme"
        >
          {theme === 'dark' ? '☾' : theme === 'light' ? '☀' : '◐'}
        </button>
      </header>

      <nav className={`sidebar ${navOpen ? 'open' : ''}`}>
        {NAV.map((n) => (
          <NavLink
            key={n.to}
            to={n.to}
            end={n.end}
            className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}
            onClick={() => setNavOpen(false)}
          >
            <span className="nav-icon">{n.icon}</span>
            {n.label}
          </NavLink>
        ))}
        <div className="sidebar-footer muted">Oracle EPM Cloud</div>
      </nav>

      <main className="content">
        <Outlet />
      </main>
    </div>
  )
}
