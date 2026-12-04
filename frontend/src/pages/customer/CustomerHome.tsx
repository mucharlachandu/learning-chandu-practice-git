import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import type { Account, Customer, Notification, Paged } from '../../api/types'
import { useApi } from '../../components/useApi'
import { Badge, Empty, ErrorAlert, Loading, Money, Section, Select, Field, formatDate, useAction } from '../../components/ui'

export function CustomerHome() {
  const profile = useApi(s => api.get<Customer>('/api/customers/me', s), [])
  const accounts = useApi(s => api.get<Account[]>('/api/accounts', s), [])
  const notes = useApi(s => api.get<Paged<Notification>>('/api/notifications?pageSize=5', s), [])
  const [opening, setOpening] = useState(false)

  if (profile.loading) return <Loading />
  const active = profile.data?.status === 'Active'
  const deposits = (accounts.data ?? []).filter(a => a.kind !== 'CreditCard' && a.status !== 'Closed')
  const total = deposits.reduce((sum, a) => sum + a.balance, 0)

  return (
    <>
      <h1>Hello, {profile.data?.firstName}</h1>
      {!active && (
        <div className="alert info" role="status">
          {profile.data?.status === 'PendingVerification'
            ? <>Verify your identity to open accounts. <Link to="/profile">Complete verification</Link></>
            : <>Your profile is {profile.data?.status}. Contact the bank for help.</>}
        </div>
      )}
      <div className="grid two">
        <Section title="Your accounts" actions={active && <button className="btn primary small" onClick={() => setOpening(o => !o)}>{opening ? 'Cancel' : 'Open account'}</button>}>
          {opening && <OpenAccountForm onDone={() => { setOpening(false); accounts.reload() }} />}
          <ErrorAlert error={accounts.error} />
          {accounts.data?.length === 0 && <Empty>No accounts yet.</Empty>}
          <ul className="account-list">
            {accounts.data?.map(a => (
              <li key={a.id}>
                <Link to={`/accounts/${a.id}`} className="account-tile">
                  <span><strong>{a.name}</strong><small>{a.kind} · {a.accountNumber}</small></span>
                  <span className="tile-right"><Money amount={a.balance} currency={a.currency} />{a.status !== 'Active' && <Badge value={a.status} />}</span>
                </Link>
              </li>
            ))}
          </ul>
          {deposits.length > 1 && <p className="total">Total deposits <Money amount={total} /></p>}
        </Section>
        <Section title="Recent activity" actions={<Link to="/notifications">All notifications</Link>}>
          {notes.data?.items.length === 0 && <Empty>Nothing yet.</Empty>}
          <ul className="feed">
            {notes.data?.items.map(n => <li key={n.id} className={n.readAt ? '' : 'unread'}><strong>{n.title}</strong><span>{n.body}</span><time>{formatDate(n.createdAt)}</time></li>)}
          </ul>
        </Section>
      </div>
    </>
  )
}

function OpenAccountForm({ onDone }: { onDone: () => void }) {
  const [kind, setKind] = useState('Checking')
  const [name, setName] = useState('')
  const { busy, error, run } = useAction()
  async function submit(e: FormEvent) {
    e.preventDefault()
    if (await run(() => api.post('/api/accounts', { kind, name: name || undefined }))) onDone()
  }
  return (
    <form className="inline-form" onSubmit={submit}>
      <ErrorAlert error={error} />
      <Select label="Account type" value={kind} onChange={e => setKind(e.target.value)}>
        <option value="Checking">Checking</option><option value="Savings">Savings</option>
      </Select>
      <Field label="Nickname (optional)" maxLength={60} value={name} onChange={e => setName(e.target.value)} />
      <button className="btn primary" disabled={busy}>Open</button>
    </form>
  )
}
