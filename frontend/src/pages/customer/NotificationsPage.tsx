import { useState } from 'react'
import { api, query } from '../../api/client'
import type { Notification, Paged } from '../../api/types'
import { useApi } from '../../components/useApi'
import { Badge, Empty, ErrorAlert, Loading, Pager, Section, formatDate, useAction } from '../../components/ui'

export function NotificationsPage() {
  const [page, setPage] = useState(1)
  const [unreadOnly, setUnreadOnly] = useState(false)
  const list = useApi(s => api.get<Paged<Notification>>(`/api/notifications${query({ page, pageSize: 20, unreadOnly })}`, s), [page, unreadOnly])
  const action = useAction()
  return (
    <Section title="Notifications" actions={<>
      <label className="check"><input type="checkbox" checked={unreadOnly} onChange={e => { setUnreadOnly(e.target.checked); setPage(1) }} /> Unread only</label>
      <button className="btn small" disabled={action.busy} onClick={() => void action.run(() => api.post('/api/notifications/read-all')).then(() => list.reload())}>Mark all read</button>
    </>}>
      <ErrorAlert error={list.error ?? action.error} />
      {list.loading && <Loading />}
      {list.data?.items.length === 0 && <Empty>No notifications.</Empty>}
      <ul className="feed">
        {list.data?.items.map(n => (
          <li key={n.id} className={n.readAt ? '' : 'unread'}>
            <strong>{n.title} <Badge value={n.category} /></strong><span>{n.body}</span><time>{formatDate(n.createdAt)}</time>
            {!n.readAt && <button className="btn link" onClick={() => void api.post(`/api/notifications/${n.id}/read`).then(list.reload)}>Mark read</button>}
          </li>
        ))}
      </ul>
      {list.data && <Pager page={list.data.page} totalPages={list.data.totalPages} onPage={setPage} />}
    </Section>
  )
}
