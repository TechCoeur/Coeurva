import type { ReactNode } from 'react'
import { Sidebar } from './Sidebar'
import { Topbar } from './Topbar'

interface AppShellProps {
  title: string
  subtitle?: string
  children: ReactNode
}

export function AppShell({ title, subtitle, children }: AppShellProps) {
  return (
    <div className="app-shell">
      <Sidebar />
      <div className="main">
        <Topbar title={title} subtitle={subtitle} />
        <div className="content">{children}</div>
      </div>
    </div>
  )
}
