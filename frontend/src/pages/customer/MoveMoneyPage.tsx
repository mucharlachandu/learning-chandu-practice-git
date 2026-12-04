import { useMemo, useState, type FormEvent } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { api, newIdempotencyKey } from '../../api/client'
import type { Account, Receipt } from '../../api/types'
import { useApi } from '../../components/useApi'
import { ErrorAlert, Field, Loading, Section, Select, formatMoney, useAction } from '../../components/ui'

type Mode = 'transfer' | 'deposit' | 'withdrawal'

export function MoveMoneyPage() {
  const [params] = useSearchParams()
  const navigate = useNavigate()
  const accounts = useApi(s => api.get<Account[]>('/api/accounts', s), [])
  const [mode, setMode] = useState<Mode>('transfer')
  const [form, setForm] = useState({ from: params.get('from') ?? '', to: '', amount: '', description: '' })
  const { busy, error, run, setError } = useAction()
  // One key per logical submission: a network retry or double click reuses it, so the money moves at most once.
  const [idempotencyKey, setIdempotencyKey] = useState(newIdempotencyKey)
  const open = useMemo(() => (accounts.data ?? []).filter(a => a.status !== 'Closed'), [accounts.data])
  const debitable = open.filter(a => a.kind === 'Checking' || a.kind === 'Savings')

  if (accounts.loading) return <Loading />
  const source = mode === 'deposit' ? open : debitable
  const selected = form.from || source[0]?.id || ''

  async function submit(e: FormEvent) {
    e.preventDefault()
    const amount = Number(form.amount)
    if (!/^\d+(\.\d{1,2})?$/.test(form.amount) || amount <= 0) { setError(new Error('Enter an amount greater than zero with at most two decimals.')); return }
    const description = form.description || undefined
    const receipt = await run(() => mode === 'transfer'
      ? api.post<Receipt>('/api/transactions/transfers', { fromAccountId: selected, toAccountNumber: form.to.replace(/\s/g, ''), amount, description }, idempotencyKey)
      : api.post<Receipt>(`/api/transactions/${mode === 'deposit' ? 'deposits' : 'withdrawals'}`, { accountId: selected, amount, description }, idempotencyKey))
    if (receipt) {
      setIdempotencyKey(newIdempotencyKey())
      navigate(`/transactions/${receipt.reference}`, { state: { justPosted: true } })
    }
  }

  const change = (patch: Partial<typeof form>) => { setForm({ ...form, ...patch }); setIdempotencyKey(newIdempotencyKey()) }
  const own = (id: string) => open.find(a => a.id === id)

  return (
    <>
      <h1>Move money</h1>
      <div className="tabs" role="tablist" aria-label="Transaction type">
        {(['transfer', 'deposit', 'withdrawal'] as Mode[]).map(m => (
          <button key={m} role="tab" aria-selected={mode === m} className={mode === m ? 'tab active' : 'tab'} onClick={() => { setMode(m); setError(null) }}>
            {m === 'transfer' ? 'Transfer' : m === 'deposit' ? 'Deposit (simulated cash)' : 'Withdraw (simulated cash)'}
          </button>
        ))}
      </div>
      <Section title={mode === 'transfer' ? 'Transfer between accounts' : mode === 'deposit' ? 'Deposit' : 'Withdrawal'}>
        {source.length === 0 ? <p>You need an open account first.</p> : (
          <form onSubmit={submit} className="form-narrow" noValidate>
            <ErrorAlert error={error} />
            <Select label={mode === 'deposit' ? 'To account' : 'From account'} value={selected} onChange={e => change({ from: e.target.value })}>
              {source.map(a => <option key={a.id} value={a.id}>{a.name} ({a.accountNumber}) · {formatMoney(a.availableBalance, a.currency)} available</option>)}
            </Select>
            {mode === 'transfer' && <>
              <Field label="Recipient account number" inputMode="numeric" pattern="\d{12}" maxLength={14} required placeholder="12 digits"
                hint="Any account at Quillstone Digital Bank, including your own." value={form.to} onChange={e => change({ to: e.target.value })} />
              {open.filter(a => a.id !== selected).length > 0 && (
                <p className="chips">Your accounts: {open.filter(a => a.id !== selected).map(a => (
                  <button type="button" key={a.id} className="chip" onClick={() => change({ to: a.accountNumber })}>{a.name}</button>))}
                </p>
              )}
            </>}
            <Field label={`Amount (${own(selected)?.currency ?? 'USD'})`} inputMode="decimal" required value={form.amount} onChange={e => change({ amount: e.target.value })} />
            <Field label="Description (optional)" maxLength={140} value={form.description} onChange={e => change({ description: e.target.value })} />
            <button className="btn primary" disabled={busy}>{busy ? 'Processing…' : 'Submit'}</button>
          </form>
        )}
      </Section>
    </>
  )
}
