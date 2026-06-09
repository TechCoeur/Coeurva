interface TopbarProps {
  title: string
  subtitle?: string
  initials?: string
}

export function Topbar({ title, subtitle, initials = 'JT' }: TopbarProps) {
  return (
    <header className="topbar">
      <div className="topbar-left">
        <h1>{title}</h1>
        {subtitle && <p>{subtitle}</p>}
      </div>
      <div className="topbar-right">
        <span className="topbar-badge">PHP ₱</span>
        <button className="topbar-icon">
          <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
            <path d="M18 8A6 6 0 0 0 6 8c0 7-3 9-3 9h18s-3-2-3-9"/>
            <path d="M13.73 21a2 2 0 0 1-3.46 0"/>
          </svg>
        </button>
        <div className="avatar">{initials}</div>
      </div>
    </header>
  )
}
