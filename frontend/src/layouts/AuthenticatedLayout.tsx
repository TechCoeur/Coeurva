import { Outlet } from 'react-router-dom'
import { useInactivityTimer } from '../hooks/useInactivityTimer'
import { InactivityWarningModal } from '../components/auth/InactivityWarningModal'
import { ToastProvider } from '../contexts/ToastContext'
import { AuthProvider } from '../contexts/AuthContext'
import { ModalProvider } from '../contexts/ModalContext'
import { CurrencyProvider } from '../contexts/CurrencyContext'

export function AuthenticatedLayout() {
  const { showWarning, stayLoggedIn, warningThresholdMs } = useInactivityTimer()

  return (
    <ToastProvider>
      <AuthProvider>
        <CurrencyProvider>
        <ModalProvider>
        <Outlet />
        {showWarning && (
          <InactivityWarningModal
            warningThresholdMs={warningThresholdMs}
            onStayLoggedIn={stayLoggedIn}
          />
        )}
        </ModalProvider>
        </CurrencyProvider>
      </AuthProvider>
    </ToastProvider>
  )
}
