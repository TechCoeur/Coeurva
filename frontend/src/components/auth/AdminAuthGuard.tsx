import { Navigate } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'
import type { ReactNode } from 'react'

export function AdminAuthGuard({ children }: { children: ReactNode }) {
  const { session, isAdmin, loading } = useAdminAuth()

  if (loading) {
    return (
      <div className="admin-loading">
        <div className="admin-spinner" />
      </div>
    )
  }

  if (!session || !isAdmin) {
    return <Navigate to="/admin/login" replace />
  }

  return <>{children}</>
}
