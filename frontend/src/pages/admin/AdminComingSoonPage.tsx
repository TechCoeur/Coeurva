import { Link } from 'react-router-dom'

/**
 * Placeholder for sidebar entries whose pages are not built yet.
 * Replaces the old behaviour of silently rendering the Dashboard under a different URL,
 * which made the sidebar highlight and the page content disagree.
 */
export function AdminComingSoonPage({ title, hint }: { title: string; hint?: string }) {
  return (
    <div className="admin-empty-state">
      <h1 className="admin-empty-title">{title}</h1>
      <p className="admin-empty-text">This page is not available yet.{hint ? ` ${hint}` : ''}</p>
      <Link to="/admin/dashboard" className="admin-empty-link">← Back to dashboard</Link>
    </div>
  )
}
