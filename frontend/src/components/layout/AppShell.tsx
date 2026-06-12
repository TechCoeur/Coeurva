import { useState, type ReactNode } from 'react'
import { Sidebar } from './Sidebar'
import { Topbar } from './Topbar'

interface AppShellProps {
  title: string
  subtitle?: string
  overdueCount?: number
  children: ReactNode
}

export function AppShell({ title, subtitle, overdueCount, children }: AppShellProps) {
  const [sidebarOpen, setSidebarOpen] = useState(false)

  return (
    <div className="app-shell">
      <div className={`sidebar-overlay${sidebarOpen ? ' open' : ''}`} onClick={() => setSidebarOpen(false)} />
      <Sidebar isOpen={sidebarOpen} overdueCount={overdueCount} />
      <div className="main">
        <Topbar title={title} subtitle={subtitle} onMenuClick={() => setSidebarOpen(o => !o)} />
        <div className="content">{children}</div>
      </div>
    </div>
  )
}
