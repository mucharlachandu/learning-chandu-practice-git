import { useCallback, useEffect, useState } from 'react'

/**
 * Loads data on mount and whenever `deps` change; exposes a reload for after mutations.
 * `loading` is true only until the first successful load, so a reload keeps the current UI (and component state) mounted;
 * `refreshing` reports background reloads.
 */
export function useApi<T>(load: (signal: AbortSignal) => Promise<T>, deps: unknown[]) {
  const [data, setData] = useState<T | undefined>(undefined)
  const [error, setError] = useState<unknown>(null)
  const [refreshing, setRefreshing] = useState(false)
  const [version, setVersion] = useState(0)
  const [loading, setLoading] = useState(true)

  useEffect(() => {
    const controller = new AbortController()
    setRefreshing(true)
    load(controller.signal)
      .then(d => { setData(d); setError(null) })
      .catch(e => { if (!controller.signal.aborted) setError(e) })
      .finally(() => { if (!controller.signal.aborted) { setRefreshing(false); setLoading(false) } })
    return () => controller.abort()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...deps, version])

  const reload = useCallback(() => setVersion(v => v + 1), [])
  return { data, error, loading, refreshing, reload }
}
