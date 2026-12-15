import { useAuth, type TenantRole } from '../contexts/AuthContext'

type Action =
  | 'create:invoice'
  | 'view:reports'
  | 'manage:team'
  | 'manage:billing'
  | 'record:payment'
  | 'create:expense'
  | 'view:audit-log'
  | 'void:payment'
  | 'manage:chart'
  | 'manage:tax'
  | 'view:tax'
  | 'view:bills'
  | 'create:bill'
  | 'manage:bills'

const rolePermissions: Record<TenantRole, Action[]> = {
  owner: [
    'create:invoice',
    'view:reports',
    'manage:team',
    'manage:billing',
    'record:payment',
    'create:expense',
    'view:audit-log',
    'void:payment',
    'manage:chart',
    'manage:tax',
    'view:tax',
    'view:bills',
    'create:bill',
    'manage:bills',
  ],
  accountant: [
    'create:invoice',
    'view:reports',
    'record:payment',
    'create:expense',
    'view:audit-log',
    'void:payment',
    'manage:chart',
    'view:tax',
    'view:bills',
    'create:bill',
    'manage:bills',
  ],
  staff: [
    'create:invoice',
    'record:payment',
    'create:expense',
    'view:bills',
    'create:bill',
  ],
  viewer: [
    'view:reports',
    'view:bills',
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
