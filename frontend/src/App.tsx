import { Navigate, Route, Routes, useLocation } from 'react-router-dom'
import type { ReactNode } from 'react'
import { useAuth } from './auth/AuthContext'
import { AppLayout, PublicLayout } from './components/Layout'
import { Loading } from './components/ui'
import { ForgotPasswordPage, LoginPage, RegisterPage, ResetPasswordPage } from './pages/auth/AuthPages'
import { AccountPage } from './pages/customer/AccountPage'
import { CardsPage } from './pages/customer/CardsPage'
import { CustomerHome } from './pages/customer/CustomerHome'
import { LoanDetailPage, LoansPage } from './pages/customer/LoansPage'
import { MoveMoneyPage } from './pages/customer/MoveMoneyPage'
import { NotificationsPage } from './pages/customer/NotificationsPage'
import { ProfilePage } from './pages/customer/ProfilePage'
import { ReceiptPage } from './pages/customer/ReceiptPage'
import { StaffAccountsPage, StaffCustomerPage, StaffCustomersPage, StaffDashboard, StaffLoansPage, StaffTransactionsPage } from './pages/staff/StaffPages'
import { AuditPage, ReconciliationPage, UsersPage } from './pages/admin/AdminPages'

function RequireAuth({ children, role }: { children: ReactNode; role?: 'customer' | 'staff' | 'admin' }) {
  const { me, loading, isStaff, isAdmin, isCustomer } = useAuth()
  const location = useLocation()
  if (loading) return <Loading />
  if (!me) return <Navigate to="/login" replace state={{ from: location.pathname }} />
  const allowed = !role || (role === 'customer' && isCustomer) || (role === 'staff' && isStaff) || (role === 'admin' && isAdmin)
  return allowed ? <>{children}</> : <Navigate to="/" replace />
}

function Home() {
  const { isCustomer, isStaff } = useAuth()
  if (isCustomer) return <CustomerHome />
  if (isStaff) return <Navigate to="/staff" replace />
  return <Loading />
}

export default function App() {
  return (
    <Routes>
      <Route element={<PublicLayout />}>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/register" element={<RegisterPage />} />
        <Route path="/forgot-password" element={<ForgotPasswordPage />} />
        <Route path="/reset-password" element={<ResetPasswordPage />} />
      </Route>
      <Route element={<RequireAuth><AppLayout /></RequireAuth>}>
        <Route index element={<Home />} />
        <Route path="notifications" element={<NotificationsPage />} />
        <Route path="transactions/:reference" element={<ReceiptPage />} />
        <Route path="accounts/:id" element={<AccountPage />} />
        <Route path="profile" element={<RequireAuth role="customer"><ProfilePage /></RequireAuth>} />
        <Route path="move-money" element={<RequireAuth role="customer"><MoveMoneyPage /></RequireAuth>} />
        <Route path="cards" element={<RequireAuth role="customer"><CardsPage /></RequireAuth>} />
        <Route path="loans" element={<RequireAuth role="customer"><LoansPage /></RequireAuth>} />
        <Route path="loans/:id" element={<LoanDetailPage />} />
        <Route path="staff" element={<RequireAuth role="staff"><StaffDashboard /></RequireAuth>} />
        <Route path="staff/customers" element={<RequireAuth role="staff"><StaffCustomersPage /></RequireAuth>} />
        <Route path="staff/customers/:id" element={<RequireAuth role="staff"><StaffCustomerPage /></RequireAuth>} />
        <Route path="staff/accounts" element={<RequireAuth role="staff"><StaffAccountsPage /></RequireAuth>} />
        <Route path="staff/transactions" element={<RequireAuth role="staff"><StaffTransactionsPage /></RequireAuth>} />
        <Route path="staff/loans" element={<RequireAuth role="staff"><StaffLoansPage /></RequireAuth>} />
        <Route path="admin/reconciliation" element={<RequireAuth role="admin"><ReconciliationPage /></RequireAuth>} />
        <Route path="admin/audit" element={<RequireAuth role="admin"><AuditPage /></RequireAuth>} />
        <Route path="admin/users" element={<RequireAuth role="admin"><UsersPage /></RequireAuth>} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}
