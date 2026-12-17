import { Search } from 'lucide-react'
import { useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { type SampleLine, statusOrder, useGet, useSetup, when } from '../api'
import { Button, Empty, Loading, Page, StatusPill, statusText } from '../ui'
import { NewSample } from './bench/Pick'

export default function Samples() {
  const { data: all, error } = useGet<SampleLine[]>('/samples')
  const methods = useSetup()?.methods ?? []
  const [params, setParams] = useSearchParams()
  const [q, setQ] = useState(''),
    [adding, setAdding] = useState(false)
  const go = useNavigate()
  if (!all) return <Loading error={error} />
  const status = params.get('status')
  const text = q.trim().toLowerCase()
  const name = (id: string) => methods.find((m) => m.id === id)?.name ?? ''
  const list = all.filter(
    (s) =>
      (!status || s.status === status) &&
      (!text || `${s.id} ${s.product} ${s.batch} ${s.analyst} ${name(s.methodId)}`.toLowerCase().includes(text)),
  )
  return (
    <Page
      title="Samples"
      lead="Every sample this lab was given, and where it stands."
      actions={<Button onClick={() => setAdding(true)}>New sample</Button>}
    >
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <label className="relative w-72">
          <Search size={16} className="absolute top-1/2 left-3 -translate-y-1/2 text-faint" />
          <input
            type="search"
            aria-label="Search samples"
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder="Sample, product, batch or person"
            className="field pl-9! placeholder:text-faint"
          />
        </label>
        {[null, ...statusOrder].map((s) => (
          <button
            key={s ?? 'all'}
            aria-pressed={status === s}
            onClick={() => setParams(s ? { status: s } : {})}
            className={`min-h-9 rounded-full border px-3.5 text-sm ${status === s ? 'border-ink bg-ink text-white' : 'border-line bg-card text-soft hover:border-ink'}`}
          >
            {s ? statusText(s) : 'All'} {s ? all.filter((x) => x.status === s).length : all.length}
          </button>
        ))}
      </div>
      {list.length === 0 ? (
        <Empty title="No samples match">Try a shorter search, or show all.</Empty>
      ) : (
        <div className="card overflow-x-auto">
          <table className="w-full text-left text-[15px]">
            <thead className="text-sm text-soft">
              <tr className="border-b border-line">
                {['Sample', 'Product', 'Test', 'Tested by', 'Added', 'Status', 'Problems'].map((h) => (
                  <th key={h} className="px-4 py-2.5 font-medium whitespace-nowrap">
                    {h}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {list.map((s) => (
                <tr
                  key={s.id}
                  onClick={() => go(`/samples/${s.id}`)}
                  className="cursor-pointer border-b border-line last:border-0 hover:bg-bench/60"
                >
                  <td className="px-4 py-2.5 font-mono text-sm">
                    <a
                      href={`/samples/${s.id}`}
                      onClick={(e) => {
                        e.preventDefault()
                        e.stopPropagation()
                        go(`/samples/${s.id}`)
                      }}
                      className="hover:underline"
                    >
                      {s.id}
                    </a>
                  </td>
                  <td className="px-4 py-2.5">
                    {s.product}
                    <span className="block font-mono text-[13px] text-faint">{s.batch}</span>
                  </td>
                  <td className="px-4 py-2.5 whitespace-nowrap">{name(s.methodId)}</td>
                  <td className="px-4 py-2.5 whitespace-nowrap">{s.analyst}</td>
                  <td className="px-4 py-2.5 whitespace-nowrap text-soft">{when(s.createdAt)}</td>
                  <td className="px-4 py-2.5">
                    <StatusPill status={s.status} />
                  </td>
                  <td className={`px-4 py-2.5 font-mono ${s.openCount + s.confirmedCount ? 'text-bad' : 'text-faint'}`}>
                    {s.openCount + s.confirmedCount || '0'}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <NewSample open={adding} onClose={() => setAdding(false)} methods={methods} />
    </Page>
  )
}
