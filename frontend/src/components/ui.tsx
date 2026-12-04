import { useId, useState, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes } from 'react'
import { ApiError } from '../api/client'

const formatters = new Map<string, Intl.NumberFormat>()
export function formatMoney(amount: number, currency = 'USD'): string {
  if (!formatters.has(currency)) formatters.set(currency, new Intl.NumberFormat('en-US', { style: 'currency', currency }))
  return formatters.get(currency)!.format(amount)
}

export function Money({ amount, currency = 'USD', signed }: { amount: number; currency?: string; signed?: 'Debit' | 'Credit' }) {
  const value = signed === 'Debit' ? -Math.abs(amount) : amount
  const cls = signed ? (signed === 'Credit' ? 'money credit' : 'money debit') : value < 0 ? 'money debit' : 'money'
  return <span className={cls}>{signed === 'Credit' ? '+' : ''}{formatMoney(value, currency)}</span>
}

export const formatDate = (iso: string) => new Date(iso).toLocaleString('en-US', { dateStyle: 'medium', timeStyle: 'short' })
export const formatDay = (iso: string) => new Date(iso + (iso.length === 10 ? 'T00:00:00' : '')).toLocaleDateString('en-US', { dateStyle: 'medium' })
export const maskAccount = (n: string) => `••••${n.slice(-4)}`

const tone: Record<string, string> = {
  Active: 'ok', Verified: 'ok', Approved: 'ok', Posted: 'ok', PaidOff: 'ok', Paid: 'ok',
  Frozen: 'warn', Pending: 'warn', PendingVerification: 'warn', Due: 'neutral', Suspended: 'warn', NotStarted: 'neutral',
  Closed: 'muted', Cancelled: 'muted', Rejected: 'bad', Declined: 'bad', Reversed: 'bad',
}
export function Badge({ value }: { value: string }) {
  return <span className={`badge ${tone[value] ?? 'neutral'}`}>{value.replace(/([a-z])([A-Z])/g, '$1 $2')}</span>
}

export function errorMessage(e: unknown): string {
  if (e instanceof ApiError) {
    const fieldErrors = e.problem.errors ? Object.values(e.problem.errors).flat() : []
    return fieldErrors.length ? fieldErrors.join(' ') : e.message
  }
  if (e instanceof TypeError) return 'The bank could not be reached. Check your connection and try again.'
  if (e instanceof Error) return e.message // client-side validation messages
  return 'Something went wrong. Please try again.'
}

export function ErrorAlert({ error }: { error: unknown }) {
  if (!error) return null
  const trace = error instanceof ApiError ? error.problem.traceId : undefined
  return (
    <div className="alert error" role="alert">
      {errorMessage(error)}
      {trace && <small className="trace">Reference: {trace}</small>}
    </div>
  )
}

export function SuccessAlert({ children }: { children: ReactNode }) {
  return <div className="alert success" role="status">{children}</div>
}

export function Loading({ label = 'Loading…' }: { label?: string }) {
  return <p className="loading" role="status" aria-live="polite">{label}</p>
}

export function Section({ title, actions, children }: { title: string; actions?: ReactNode; children: ReactNode }) {
  return (
    <section className="panel" aria-labelledby={title.replace(/\W+/g, '-').toLowerCase()}>
      <header className="panel-head">
        <h2 id={title.replace(/\W+/g, '-').toLowerCase()}>{title}</h2>
        {actions && <div className="panel-actions">{actions}</div>}
      </header>
      {children}
    </section>
  )
}

export function Field({ label, hint, error, ...props }: InputHTMLAttributes<HTMLInputElement> & { label: string; hint?: string; error?: string }) {
  const id = useId()
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <input id={id} aria-describedby={hint ? `${id}-hint` : undefined} aria-invalid={!!error || undefined} {...props} />
      {hint && <small id={`${id}-hint`} className="hint">{hint}</small>}
      {error && <small className="field-error">{error}</small>}
    </div>
  )
}

export function Select({ label, children, ...props }: SelectHTMLAttributes<HTMLSelectElement> & { label: string }) {
  const id = useId()
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <select id={id} {...props}>{children}</select>
    </div>
  )
}

export function Pager({ page, totalPages, onPage }: { page: number; totalPages: number; onPage: (p: number) => void }) {
  if (totalPages <= 1) return null
  return (
    <nav className="pager" aria-label="Pagination">
      <button type="button" className="btn ghost" disabled={page <= 1} onClick={() => onPage(page - 1)}>Previous</button>
      <span>Page {page} of {totalPages}</span>
      <button type="button" className="btn ghost" disabled={page >= totalPages} onClick={() => onPage(page + 1)}>Next</button>
    </nav>
  )
}

/** Runs an async action with busy/error state; used by forms and action buttons. */
export function useAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)
  async function run<T>(fn: () => Promise<T>): Promise<T | undefined> {
    setBusy(true); setError(null)
    try { return await fn() } catch (e) { setError(e); return undefined } finally { setBusy(false) }
  }
  return { busy, error, run, setError }
}

export function Empty({ children }: { children: ReactNode }) {
  return <p className="empty">{children}</p>
}
