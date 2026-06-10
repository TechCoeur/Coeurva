import { Outlet } from 'react-router-dom'
import { useInactivityTimer } from '../hooks/useInactivityTimer'
import { InactivityWarningModal } from '../components/auth/InactivityWarningModal'

export function AuthenticatedLayout() {
  const { showWarning, stayLoggedIn, warningThresholdMs } = useInactivityTimer()

  return (
    <>
      <Outlet />
      {showWarning && (
        <InactivityWarningModal
          warningThresholdMs={warningThresholdMs}
          onStayLoggedIn={stayLoggedIn}
        />
      )}
    </>
  )
}
