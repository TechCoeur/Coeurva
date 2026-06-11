import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom'
import { AuthCallbackPage } from './pages/AuthCallbackPage'
import { OnboardingPage } from './pages/OnboardingPage'
import { DashboardPage } from './pages/DashboardPage'
import { LoginPage } from './pages/LoginPage'
import { RegisterPage } from './pages/RegisterPage'
import { VerifyEmailPage } from './pages/VerifyEmailPage'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage'
import { ResetPasswordPage } from './pages/ResetPasswordPage'
import { InvoicesPage } from './pages/InvoicesPage'
import { PaymentsPage } from './pages/PaymentsPage'
import { AccountingPage } from './pages/AccountingPage'
import { ReportsPage } from './pages/ReportsPage'
import { ConsolidatedPLPage } from './pages/reports/ConsolidatedPL'
import { TeamPage } from './pages/TeamPage'
import { ProfileSettingsPage } from './pages/settings/Profile'
import { TeamSettingsPage } from './pages/settings/Team'
import { SubAccountsSettingsPage } from './pages/settings/SubAccounts'
import { AuditLogPage } from './pages/settings/AuditLog'
import { JoinAcceptPage } from './pages/JoinAcceptPage'
import { AuthenticatedLayout } from './layouts/AuthenticatedLayout'
import { RequireRole } from './components/auth/RequireRole'
import { ToastProvider } from './contexts/ToastContext'

export default function App() {
  return (
    <BrowserRouter>
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/register" element={<RegisterPage />} />
        <Route path="/verify-email" element={<VerifyEmailPage />} />
        <Route path="/forgot-password" element={<ForgotPasswordPage />} />
        <Route path="/reset-password" element={<ResetPasswordPage />} />
        <Route path="/auth/callback" element={<AuthCallbackPage />} />
        <Route path="/onboarding" element={<OnboardingPage />} />
        <Route path="/join" element={<ToastProvider><JoinAcceptPage /></ToastProvider>} />

        <Route element={<AuthenticatedLayout />}>
          <Route path="/dashboard" element={<DashboardPage />} />
          <Route path="/invoices" element={<InvoicesPage />} />
          <Route path="/payments" element={<PaymentsPage />} />
          <Route path="/accounting" element={<AccountingPage />} />

          <Route
            path="/reports"
            element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <ReportsPage />
              </RequireRole>
            }
          />
          <Route
            path="/reports/ai"
            element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <ReportsPage />
              </RequireRole>
            }
          />
          <Route
            path="/reports/consolidated/pl"
            element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <ConsolidatedPLPage />
              </RequireRole>
            }
          />
          <Route
            path="/team"
            element={
              <RequireRole action="manage:team" message="You don't have permission to manage the team">
                <TeamPage />
              </RequireRole>
            }
          />
          <Route path="/settings" element={<ProfileSettingsPage />} />
          <Route path="/settings/profile" element={<ProfileSettingsPage />} />
          <Route
            path="/settings/sub-accounts"
            element={
              <RequireRole action="manage:billing" message="Only owners can manage sub-accounts">
                <SubAccountsSettingsPage />
              </RequireRole>
            }
          />
          <Route
            path="/settings/team"
            element={
              <RequireRole action="manage:team" message="You don't have permission to manage the team">
                <TeamSettingsPage />
              </RequireRole>
            }
          />
          <Route
            path="/settings/audit-log"
            element={
              <RequireRole action="view:audit-log" message="You don't have permission to view the audit log">
                <AuditLogPage />
              </RequireRole>
            }
          />
          <Route
            path="/settings/billing"
            element={
              <RequireRole action="manage:billing" message="You don't have permission to access Billing">
                <ProfileSettingsPage />
              </RequireRole>
            }
          />
        </Route>

        <Route path="*" element={<Navigate to="/login" replace />} />
      </Routes>
    </BrowserRouter>
  )
}
