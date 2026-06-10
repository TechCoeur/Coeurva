import { useAuth, type TenantRole } from '../contexts/AuthContext'

type Action =
  | 'create:invoice'
  | 'view:reports'
  | 'manage:team'
  | 'manage:billing'
  | 'record:payment'
  | 'create:expense'

const rolePermissions: Record<TenantRole, Action[]> = {
  owner: [
    'create:invoice',
    'view:reports',
    'manage:team',
    'manage:billing',
    'record:payment',
    'create:expense',
  ],
  accountant: [
    'create:invoice',
    'view:reports',
    'record:payment',
    'create:expense',
  ],
  staff: [
    'create:invoice',
    'record:payment',
    'create:expense',
  ],
  viewer: [
    'view:reports',
  ],
}

export function usePermissions() {
  const { role } = useAuth()

  const can = (action: Action): boolean => {
    if (!role) return false
    return rolePermissions[role].includes(action)
  }

  return { can, role }
}
