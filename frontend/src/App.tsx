import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom'
import { AdminAuthProvider } from './contexts/AdminAuthContext'
import { AdminAuthGuard } from './components/auth/AdminAuthGuard'
import { AdminLayout } from './layouts/AdminLayout'
import { AdminLoginPage } from './pages/admin/AdminLoginPage'
import { AdminMfaPage } from './pages/admin/AdminMfaPage'
import { AdminComingSoonPage } from './pages/admin/AdminComingSoonPage'
import { AdminForgotPasswordPage } from './pages/admin/AdminForgotPasswordPage'
import { AdminDashboardPage } from './pages/admin/AdminDashboardPage'
import { HealthPage } from './pages/admin/HealthPage'
import { TenantsPage } from './pages/admin/TenantsPage'
import { TenantProfilePage } from './pages/admin/TenantProfilePage'
import { AgentDetailPage } from './pages/admin/AgentDetailPage'
import { AuthCallbackPage } from './pages/AuthCallbackPage'
import { OnboardingPage } from './pages/OnboardingPage'
import { DashboardPage } from './pages/DashboardPage'
import { LoginPage } from './pages/LoginPage'
import { RegisterPage } from './pages/RegisterPage'
import { VerifyEmailPage } from './pages/VerifyEmailPage'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage'
import { ResetPasswordPage } from './pages/ResetPasswordPage'
import { InvoiceList } from './pages/invoices/InvoiceList'
import { InvoiceDetail } from './pages/invoices/InvoiceDetail'
import { NewInvoice } from './pages/invoices/NewInvoice'
import { RecurringSchedules } from './pages/invoices/RecurringSchedules'
import { ClientList } from './pages/clients/ClientList'
import { ClientDetail } from './pages/clients/ClientDetail'
import { PayInvoice } from './pages/pay/PayInvoice'
import { PaymentSuccess } from './pages/pay/PaymentSuccess'
import { PaymentsPage } from './pages/PaymentsPage'
import { BillsPage } from './pages/bills/BillsPage'
import { BillFormPage } from './pages/bills/BillFormPage'
import { BillDetailPage } from './pages/bills/BillDetailPage'
import { VendorsPage } from './pages/vendors/VendorsPage'
import { AccountingPage } from './pages/AccountingPage'
import { NewJournalEntry } from './pages/accounting/NewJournalEntry'
import { JournalEntryDetail } from './pages/accounting/JournalEntryDetail'
import { GeneralLedger } from './pages/accounting/GeneralLedger'
import { Reconciliation } from './pages/accounting/Reconciliation'
import { ChartOfAccounts } from './pages/accounting/ChartOfAccounts'
import { ReportsPage } from './pages/ReportsPage'
import { ConsolidatedPLPage } from './pages/reports/ConsolidatedPL'
import { ArAgingPage } from './pages/reports/ArAging'
import { BalanceSheetPage } from './pages/reports/BalanceSheet'
import { CashFlowPage } from './pages/reports/CashFlow'
import { BirTaxReportPage } from './pages/reports/BirTaxReport'
import { AiAnalysisPage } from './pages/reports/AiAnalysis'
import { ApAgingPage } from './pages/reports/ApAging'
import { ProfileSettingsPage } from './pages/settings/Profile'
import { TeamSettingsPage } from './pages/settings/Team'
import { SubAccountsSettingsPage } from './pages/settings/SubAccounts'
import { AuditLogPage } from './pages/settings/AuditLog'
import { CurrenciesSettingsPage } from './pages/settings/Currencies'
import { RemindersSettingsPage } from './pages/settings/Reminders'
import { PaymentGatewaysSettingsPage } from './pages/settings/PaymentGateways'
import { JoinAcceptPage } from './pages/JoinAcceptPage'
import { OnboardCancelPage } from './pages/OnboardCancelPage'
import { OnboardWrongInfoPage } from './pages/OnboardWrongInfoPage'
import { PortalUsersPage } from './pages/admin/PortalUsersPage'
import { OnboardingTicketsPage } from './pages/admin/OnboardingTicketsPage'
import { OnboardingTicketDetailPage } from './pages/admin/OnboardingTicketDetailPage'
import { OnboardingPendingPage } from './pages/admin/OnboardingPendingPage'
import { OnboardingCancelledPage } from './pages/admin/OnboardingCancelledPage'
import { AuthenticatedLayout } from './layouts/AuthenticatedLayout'
import { RequireRole } from './components/auth/RequireRole'
import { ToastProvider } from './contexts/ToastContext'

export default function App() {
  return (
    <BrowserRouter>
      <Routes>
        {/* ── Admin portal ─────────────────────────────────────────────── */}
        <Route
          path="/admin"
          element={
            <AdminAuthProvider>
              <AdminAuthGuard>
                <AdminLayout />
              </AdminAuthGuard>
            </AdminAuthProvider>
          }
        >
          <Route index element={<Navigate to="/admin/dashboard" replace />} />
          <Route path="dashboard" element={<AdminDashboardPage />} />
          <Route path="infrastructure" element={<HealthPage />} />
          <Route path="health" element={<HealthPage />} />
          <Route path="tenants" element={<TenantsPage />} />
          <Route path="tenants/:tenantId" element={<TenantProfilePage />} />
          <Route path="errors" element={<AdminComingSoonPage title="Error Log" hint="Recent errors are listed on the dashboard." />} />
          <Route path="activity" element={<AdminComingSoonPage title="Activity Log" hint="Per-tenant and per-agent activity is on their profile pages." />} />
          <Route path="portal-users" element={<PortalUsersPage />} />
          <Route path="portal-users/:userId" element={<AgentDetailPage />} />
          <Route path="onboarding-tickets" element={<OnboardingTicketsPage />} />
          <Route path="onboarding-tickets/:ticketId" element={<OnboardingTicketDetailPage />} />
          <Route path="onboarding-pending" element={<OnboardingPendingPage />} />
          <Route path="onboarding-cancelled" element={<OnboardingCancelledPage />} />
          <Route path="*" element={<Navigate to="/admin/dashboard" replace />} />
        </Route>

        <Route
          path="/admin/mfa"
          element={
            <AdminAuthProvider>
              <AdminMfaPage />
            </AdminAuthProvider>
          }
        />

        <Route
          path="/admin/login"
          element={
            <AdminAuthProvider>
              <AdminLoginPage />
            </AdminAuthProvider>
          }
        />

        <Route
          path="/admin/forgot-password"
          element={
            <AdminAuthProvider>
              <AdminForgotPasswordPage />
            </AdminAuthProvider>
          }
        />

        {/* ── Tenant app ───────────────────────────────────────────────── */}
        <Route path="/login" element={<LoginPage />} />
        <Route path="/register" element={<RegisterPage />} />
        <Route path="/verify-email" element={<VerifyEmailPage />} />
        <Route path="/forgot-password" element={<ForgotPasswordPage />} />
        <Route path="/reset-password" element={<ResetPasswordPage />} />
        <Route path="/auth/callback" element={<AuthCallbackPage />} />
        <Route path="/onboarding" element={<OnboardingPage />} />
        <Route path="/join" element={<ToastProvider><JoinAcceptPage /></ToastProvider>} />
        <Route path="/onboard/cancel" element={<OnboardCancelPage />} />
        <Route path="/onboard/wrong-info" element={<OnboardWrongInfoPage />} />
        <Route path="/pay/:invoiceId" element={<PayInvoice />} />
        <Route path="/pay/:invoiceId/success" element={<PaymentSuccess />} />
        <Route path="/404" element={<div className="pay-invoice-page"><div className="card" style={{ maxWidth: 480, margin: '40px auto' }}>Page not found.</div></div>} />

        <Route element={<AuthenticatedLayout />}>
          <Route path="/dashboard" element={<DashboardPage />} />
          <Route path="/invoices" element={<InvoiceList />} />
          <Route path="/invoices/new" element={<NewInvoice />} />
          <Route path="/invoices/recurring" element={<RecurringSchedules />} />
          <Route path="/invoices/:id" element={<InvoiceDetail />} />
          <Route path="/clients" element={<ClientList />} />
          <Route path="/clients/:id" element={<ClientDetail />} />
          <Route path="/payments" element={<PaymentsPage />} />
          <Route path="/bills" element={<RequireRole action="view:bills" message="You don't have permission to view bills"><BillsPage /></RequireRole>} />
          <Route path="/bills/new" element={<RequireRole action="create:bill" message="You don't have permission to create bills"><BillFormPage /></RequireRole>} />
          <Route path="/bills/:id" element={<RequireRole action="view:bills" message="You don't have permission to view bills"><BillDetailPage /></RequireRole>} />
          <Route path="/bills/:id/edit" element={<RequireRole action="create:bill" message="You don't have permission to edit bills"><BillFormPage /></RequireRole>} />
          <Route path="/vendors" element={<RequireRole action="view:bills" message="You don't have permission to view vendors"><VendorsPage /></RequireRole>} />
          <Route path="/accounting" element={<AccountingPage />} />
          <Route path="/accounting/new" element={<NewJournalEntry />} />
          <Route path="/accounting/ledger" element={<GeneralLedger />} />
          <Route path="/accounting/reconciliation" element={<Reconciliation />} />
          <Route path="/accounting/chart-of-accounts" element={<ChartOfAccounts />} />
          <Route path="/accounting/:id" element={<JournalEntryDetail />} />

          <Route
            path="/reports"
            element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <ReportsPage />
              </RequireRole>
            }
          />
          <Route
            path="/reports/balance-sheet"
            element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <BalanceSheetPage />
              </RequireRole>
            }
          />
          <Route
            path="/reports/cash-flow"
            element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <CashFlowPage />
              </RequireRole>
            }
          />
          <Route
            path="/reports/bir"
            element={
              <RequireRole action="view:tax" message="You don't have permission to access the BIR Tax Report">
                <BirTaxReportPage />
              </RequireRole>
            }
          />
          <Route
            path="/reports/ai"
            element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <AiAnalysisPage />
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
            path="/reports/ar-aging"
            element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <ArAgingPage />
              </RequireRole>
            }
          />
          <Route
            path="/reports/ap-aging"
            element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <ApAgingPage />
              </RequireRole>
            }
          />
          <Route path="/team" element={<Navigate to="/settings/team" replace />} />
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
            path="/settings/payment-gateways"
            element={
              <RequireRole action="manage:billing" message="Only owners can connect payment gateways">
                <PaymentGatewaysSettingsPage />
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
          <Route path="/settings/reminders" element={<RemindersSettingsPage />} />
          <Route
            path="/settings/currencies"
            element={
              <RequireRole action="manage:billing" message="Only owners can manage exchange rates">
                <CurrenciesSettingsPage />
              </RequireRole>
            }
          />
        </Route>

        <Route path="*" element={<Navigate to="/login" replace />} />
      </Routes>
    </BrowserRouter>
  )
}
