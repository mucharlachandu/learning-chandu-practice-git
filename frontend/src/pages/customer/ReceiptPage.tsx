import { Link, useLocation, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { Receipt } from '../../api/types'
import { useApi } from '../../components/useApi'
import { Badge, ErrorAlert, Loading, Money, SuccessAlert, formatDate } from '../../components/ui'

export function ReceiptPage() {
  const { reference } = useParams()
  const location = useLocation()
  const receipt = useApi(s => api.get<Receipt>(`/api/transactions/${reference}`, s), [reference])
  if (receipt.loading) return <Loading />
  if (receipt.error) return <ErrorAlert error={receipt.error} />
  const r = receipt.data!
  return (
    <article className="receipt printable" aria-labelledby="receipt-title">
      {(location.state as { justPosted?: boolean } | null)?.justPosted && <SuccessAlert>Transaction completed.</SuccessAlert>}
      <h1 id="receipt-title">Transaction receipt</h1>
      <dl className="receipt-grid">
        <dt>Reference</dt><dd><strong>{r.reference}</strong></dd>
        <dt>Type</dt><dd>{r.type}</dd>
        <dt>Status</dt><dd><Badge value={r.status} /></dd>
        <dt>Amount</dt><dd><Money amount={r.amount} currency={r.currency} /></dd>
        <dt>Date</dt><dd>{formatDate(r.createdAt)}</dd>
        <dt>Description</dt><dd>{r.description}</dd>
        {r.reversalOfReference && <><dt>Reverses</dt><dd><Link to={`/transactions/${r.reversalOfReference}`}>{r.reversalOfReference}</Link></dd></>}
        {r.reversedByReference && <><dt>Reversed by</dt><dd><Link to={`/transactions/${r.reversedByReference}`}>{r.reversedByReference}</Link></dd></>}
      </dl>
      <h2>Ledger entries</h2>
      <table>
        <thead><tr><th>Account</th><th>Party</th><th>Entry</th><th className="num">Amount</th><th className="num">Balance after</th></tr></thead>
        <tbody>{r.entries.map((e, i) => (
          <tr key={i}><td>{e.account}</td><td>{e.accountName}</td><td>{e.direction}</td>
            <td className="num"><Money amount={e.amount} currency={r.currency} /></td>
            <td className="num">{e.balanceAfter === null ? '—' : <Money amount={e.balanceAfter} currency={r.currency} />}</td></tr>
        ))}</tbody>
      </table>
      <p className="actions no-print"><button className="btn ghost" onClick={() => window.print()}>Print receipt</button> <Link to="/">Done</Link></p>
    </article>
  )
}
