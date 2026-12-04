import { useState, type FormEvent } from 'react'
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useAuth } from '../../auth/AuthContext'
import { ErrorAlert, Field, SuccessAlert, useAction } from '../../components/ui'

const PASSWORD_HINT = 'At least 12 characters with upper- and lower-case letters, a digit and a symbol.'

export function LoginPage() {
  const { login } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const { busy, error, run } = useAction()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')

  async function submit(e: FormEvent) {
    e.preventDefault()
    const ok = await run(async () => { await login(email, password); return true })
    if (ok) navigate((location.state as { from?: string } | null)?.from ?? '/', { replace: true })
  }

  return (
    <form onSubmit={submit} noValidate>
      <h1>Sign in</h1>
      <ErrorAlert error={error} />
      <Field label="Email" type="email" autoComplete="username" required value={email} onChange={e => setEmail(e.target.value)} />
      <Field label="Password" type="password" autoComplete="current-password" required value={password} onChange={e => setPassword(e.target.value)} />
      <button className="btn primary block" disabled={busy}>{busy ? 'Signing in…' : 'Sign in'}</button>
      <p className="auth-links"><Link to="/forgot-password">Forgot password?</Link> · <Link to="/register">Open a profile</Link></p>
    </form>
  )
}

export function RegisterPage() {
  const { register } = useAuth()
  const navigate = useNavigate()
  const { busy, error, run } = useAction()
  const [form, setForm] = useState({ firstName: '', lastName: '', email: '', password: '' })
  const [pending, setPending] = useState(false)

  async function submit(e: FormEvent) {
    e.preventDefault()
    const signedIn = await run(() => register(form))
    if (signedIn) navigate('/profile', { replace: true })
    else if (signedIn === false) setPending(true)
  }

  if (pending) return <SuccessAlert>If this email can be registered, your profile is ready. Check your (simulated) inbox, then sign in.</SuccessAlert>

  return (
    <form onSubmit={submit} noValidate>
      <h1>Open a profile</h1>
      <ErrorAlert error={error} />
      <div className="row">
        <Field label="First name" autoComplete="given-name" required value={form.firstName} onChange={e => setForm({ ...form, firstName: e.target.value })} />
        <Field label="Last name" autoComplete="family-name" required value={form.lastName} onChange={e => setForm({ ...form, lastName: e.target.value })} />
      </div>
      <Field label="Email" type="email" autoComplete="email" required value={form.email} onChange={e => setForm({ ...form, email: e.target.value })} />
      <Field label="Password" type="password" autoComplete="new-password" required minLength={12} hint={PASSWORD_HINT}
        value={form.password} onChange={e => setForm({ ...form, password: e.target.value })} />
      <button className="btn primary block" disabled={busy}>{busy ? 'Creating…' : 'Create profile'}</button>
      <p className="auth-links">Already registered? <Link to="/login">Sign in</Link></p>
    </form>
  )
}

export function ForgotPasswordPage() {
  const { busy, error, run } = useAction()
  const [email, setEmail] = useState('')
  const [sent, setSent] = useState(false)
  async function submit(e: FormEvent) {
    e.preventDefault()
    if (await run(() => api.post('/api/auth/forgot-password', { email }).then(() => true))) setSent(true)
  }
  return (
    <form onSubmit={submit} noValidate>
      <h1>Reset your password</h1>
      {sent ? <SuccessAlert>If the email is registered, a reset link has been written to the simulated mailbox (the <code>.mail</code> folder).</SuccessAlert> : <>
        <ErrorAlert error={error} />
        <Field label="Email" type="email" autoComplete="email" required value={email} onChange={e => setEmail(e.target.value)} />
        <button className="btn primary block" disabled={busy}>Send reset link</button>
      </>}
      <p className="auth-links"><Link to="/login">Back to sign in</Link></p>
    </form>
  )
}

export function ResetPasswordPage() {
  const [params] = useSearchParams()
  const { busy, error, run } = useAction()
  const [password, setPassword] = useState('')
  const [done, setDone] = useState(false)
  async function submit(e: FormEvent) {
    e.preventDefault()
    const ok = await run(() => api.post('/api/auth/reset-password', { email: params.get('email'), token: params.get('token'), newPassword: password }).then(() => true))
    if (ok) setDone(true)
  }
  return (
    <form onSubmit={submit} noValidate>
      <h1>Choose a new password</h1>
      {done ? <SuccessAlert>Password changed. <Link to="/login">Sign in</Link></SuccessAlert> : <>
        <ErrorAlert error={error} />
        <Field label="New password" type="password" autoComplete="new-password" hint={PASSWORD_HINT} required value={password} onChange={e => setPassword(e.target.value)} />
        <button className="btn primary block" disabled={busy}>Change password</button>
      </>}
    </form>
  )
}
