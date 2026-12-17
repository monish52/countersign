import { useQuery } from '@tanstack/react-query'
import { Search } from 'lucide-react'
import { useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { type Bag, bags, call, daysText, groups, type Kind, percent, siteName, useNetwork } from '../api'
import { BagIcon, levelOf } from '../parts'
import { Page } from '../ui'

export default function Stock() {
  const n = useNetwork(),
    go = useNavigate()
  const [params, setParams] = useSearchParams()
  const [kind, setKind] = useState<Kind>('red'),
    [q, setQ] = useState(''),
    [tip, setTip] = useState<Bag | null>(null)
  const { data: all, error } = useQuery({ queryKey: ['stock'], queryFn: () => call<Bag[]>('/stock'), refetchInterval: 2000 })
  const data = all ?? []
  const only = params.get('site')
  const sites = n.sites.filter((s) => !only || s.id === only)
  const found = q.trim() ? data.find((b) => b.code.toLowerCase().includes(q.trim().toLowerCase())) : null
  const shown = tip ?? found
  const soon = kind === 'red' ? 7 : 1.5
  return (
    <Page
      title="Every bag on every shelf"
      lead="The level in each bag is the life it has left. Point at one to see it, or click to open its passport."
      actions={
        <>
          <div role="group" aria-label="Kind" className="flex rounded-[10px] border border-line bg-card p-1">
            {(['red', 'platelets'] as const).map((k) => (
              <button
                key={k}
                aria-pressed={kind === k}
                onClick={() => setKind(k)}
                className={`rounded-lg px-3 py-1 text-sm max-sm:min-h-10 ${kind === k ? 'bg-ink text-white' : 'text-soft hover:text-ink'}`}
              >
                {k === 'red' ? 'Red cells, 42 days' : 'Platelets, 5 days'}
              </button>
            ))}
          </div>
          <select
            aria-label="Site"
            value={only ?? ''}
            onChange={(e) => setParams(e.target.value ? { site: e.target.value } : {})}
            className="field w-auto! max-sm:min-h-10"
          >
            <option value="">All sites</option>
            {n.sites.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name}
              </option>
            ))}
          </select>
        </>
      }
    >
      <div className="sticky top-0 z-20 lg:top-[57px] mb-4 flex min-h-14 flex-wrap items-center gap-4 rounded-xl border border-line bg-card/95 px-4 py-2">
        <form
          onSubmit={(e) => {
            e.preventDefault()
            if (found) go(`/bags/${found.id}`)
          }}
          className="relative w-52"
        >
          <Search size={15} className="absolute top-1/2 left-3 -translate-y-1/2 text-faint" />
          <input
            aria-label="Find a bag"
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder="B-23044"
            className="field pl-9! font-mono placeholder:text-faint"
          />
        </form>
        {shown ? (
          <p className="text-sm">
            <b className="font-mono font-medium">{shown.code}</b> {shown.group},{' '}
            {shown.state === 'travelling' ? `on the road in ${shown.place}` : shown.place}. {daysText(shown.left)} left.
            {shown.testing
              ? ' Waiting for its infection tests.'
              : shown.held
                ? ` Held: ${shown.held.toLowerCase()}.`
                : shown.chance !== undefined && shown.chance !== null
                  ? ` Chance of being used in time: ${percent(shown.chance)}.`
                  : ''}
          </p>
        ) : q.trim() && all ? (
          <p className="text-sm text-soft">No bag here has that number. Try the five digits on a bag.</p>
        ) : (
          <p className="flex flex-wrap items-center gap-x-4 gap-y-1 text-sm text-soft">
            <span className="flex items-center gap-1.5">
              <BagIcon kind={kind} level={1} size={22} />
              Fresh
            </span>
            <span className="flex items-center gap-1.5">
              <BagIcon kind={kind} level={0.15} size={22} />
              Nearly expired
            </span>
            <span className="flex items-center gap-1.5">
              <BagIcon kind={kind} level={0.6} size={22} held />
              Held for a decision
            </span>
            <span className="flex items-center gap-1.5">
              <BagIcon kind={kind} level={1} size={22} faint />
              Still being tested
            </span>
          </p>
        )}
      </div>
      <div className="space-y-4">
        {sites.map((s) => {
          const mine = data.filter((b) => b.site === s.id && b.kind === kind && b.state === 'stored')
          const old = mine.filter((b) => b.left < soon).length
          return (
            <section key={s.id} className="card p-5">
              <h2 className="text-xl font-semibold">
                {siteName(n, s.id)}{' '}
                <span className="font-sans text-sm font-normal text-soft">
                  {all && bags(mine.length)}
                  {old ? `, ${old} with under ${kind === 'red' ? 'a week' : '36 hours'} left` : ''}
                </span>
              </h2>
              <div className="mt-3 divide-y divide-line">
                {groups.map((g) => {
                  const row = mine.filter((b) => b.group === g)
                  return row.length === 0 ? null : (
                    <div key={g} className="grid grid-cols-[52px_minmax(0,1fr)] items-start gap-3 py-2">
                      <span className="pt-1 font-mono text-[15px] font-medium">
                        {g}
                        <span className="block text-[12px] font-normal text-faint">{row.length}</span>
                      </span>
                      <div className="flex flex-wrap gap-x-1 gap-y-1.5">
                        {row.map((b) => (
                          <button
                            key={b.id}
                            aria-label={`${b.code}, ${daysText(b.left)} left`}
                            onMouseEnter={() => setTip(b)}
                            onMouseLeave={() => setTip(null)}
                            onFocus={() => setTip(b)}
                            onBlur={() => setTip(null)}
                            onClick={() => go(`/bags/${b.id}`)}
                            className={`rounded transition-transform hover:z-10 hover:scale-150 ${found?.id === b.id ? 'scale-150 bg-digit' : ''}`}
                          >
                            <BagIcon kind={kind} level={levelOf(b)} held={!!b.held} faint={b.testing} />
                          </button>
                        ))}
                      </div>
                    </div>
                  )
                })}
              </div>
              {mine.length === 0 && (
                <p className={`mt-2 ${error && !all ? 'text-bad' : 'text-soft'}`}>
                  {all ? 'Nothing on this shelf.' : error ? error.message : 'Loading the shelf'}
                </p>
              )}
            </section>
          )
        })}
      </div>
    </Page>
  )
}
