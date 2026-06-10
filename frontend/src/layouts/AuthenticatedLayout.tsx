import { Outlet } from 'react-router-dom'
import { useInactivityTimer } from '../hooks/useInactivityTimer'
import { InactivityWarningModal } from '../components/auth/InactivityWarningModal'
import { ToastProvider } from '../contexts/ToastContext'
import { AuthProvider } from '../contexts/AuthContext'

export function AuthenticatedLayout() {
  const { showWarning, stayLoggedIn, warningThresholdMs } = useInactivityTimer()

  return (
    <ToastProvider>
      <AuthProvider>
        <Outlet />
        {showWarning && (
          <InactivityWarningModal
            warningThresholdMs={warningThresholdMs}
            onStayLoggedIn={stayLoggedIn}
          />
        )}
      </AuthProvider>
    </ToastProvider>
  )
}
