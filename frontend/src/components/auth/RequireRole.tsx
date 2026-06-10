import { useEffect, type ReactNode } from 'react'
import { Navigate } from 'react-router-dom'
import { usePermissions } from '../../hooks/usePermissions'
import { useToast } from '../../contexts/ToastContext'
import { useAuth } from '../../contexts/AuthContext'
import type { TenantRole } from '../../contexts/AuthContext'

interface RequireRoleProps {
  action: Parameters<ReturnType<typeof usePermissions>['can']>[0]
  children: ReactNode
  message?: string
  /** Roles allowed as an alternative to action-based check */
  roles?: TenantRole[]
}

export function RequireRole({ action, children, roles, message }: RequireRoleProps) {
  const { can, role } = usePermissions()
  const { loading } = useAuth()
  const showToast = useToast()

  const allowed = loading
    ? null // still resolving
    : roles
      ? role !== null && roles.includes(role)
      : can(action)

  useEffect(() => {
    if (allowed === false) {
      showToast(message ?? "You don't have permission to access that page.", 'error')
    }
  }, [allowed, message, showToast])

  if (loading || allowed === null) return null
  if (!allowed) return <Navigate to="/dashboard" replace />
  return <>{children}</>
}
