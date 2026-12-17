import { ArrowRight } from 'lucide-react'
import { animate, motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { day, dayKey, type FindingLine, type Overview as Data, type SampleLine, statusOrder, useGet, when } from '../api'
import { LinkButton, Loading, Page, SeverityPill, StatusPill, statusText } from '../ui'

export default function Overview() {
  const { data: d, error } = useGet<Data>('/overview')
  const samples = useGet<SampleLine[]>('/samples').data
  const open = useGet<FindingLine[]>('/findings?status=open').data ?? []
  if (!d || !samples) return <Loading error={error} />
  const p = d.period
  const signing = samples.filter((s) => s.status === 'ready' || s.status === 'confirm')

  return (
    <Page
      title="Does the paper agree with the machine?"
      lead="The last 30 days in this lab."
      actions={
        <LinkButton to="/bench">
          Start a test
          <ArrowRight size={15} />
        </LinkButton>
      }
    >
      <div className="grid items-start gap-5 xl:grid-cols-[minmax(0,1fr)_380px]">
        <div className="min-w-0 space-y-5">
          <section className="card p-6">
            <div className="flex flex-wrap items-end gap-x-10 gap-y-3">
              <p className="leading-none">
                <Count to={p.agree} className="font-display text-[68px] leading-none font-semibold tracking-tight" />
                <span className="ml-2 font-display text-2xl text-faint">of {p.provable}</span>
              </p>
              <p className="max-w-[40ch] pb-1 text-soft">
                written entries matched what a device saw. {p.provable - p.agree} didn't, across {p.sheets} lab sheets.
              </p>
            </div>
            <Month samples={samples} days={30} />
          </section>
          <section className="card p-6">
            <h2 className="text-lg font-semibold">What reading the paper alone would have missed</h2>
            <p className="max-w-[62ch] text-soft">
              Some problems show on the page, like a missing signature. The rest look perfect until you compare them with a device.
            </p>
            <Split paper={p.paperOnly} device={p.needDevice} />
          </section>
          <section className="card p-6">
            <h2 className="mb-1 text-lg font-semibold">Where every sample is</h2>
            <div className="mt-3 flex flex-wrap gap-2">
              {statusOrder
                .filter((s) => d.counts[s])
                .map((s) => (
                  <Link key={s} to={`/samples?status=${s}`} className="rounded-xl border border-line bg-white px-4 py-2.5 hover:border-ink">
                    <span className="block font-display text-2xl font-semibold">{d.counts[s]}</span>
                    <span className="text-sm text-soft">{statusText(s)}</span>
                  </Link>
                ))}
            </div>
          </section>
        </div>
        <div className="min-w-0 space-y-5">
          <section className="card flex flex-col p-6">
            <h2 className="text-lg font-semibold">Needs you now</h2>
            {open.length + signing.length === 0 && <p className="mt-2 text-soft">Nothing is waiting. Every sheet has a decision.</p>}
            <ul className="mt-3 divide-y divide-line">
              {open.map((f) => (
                <li key={f.id}>
                  <Link to={`/review?id=${f.id}`} className="group block py-3">
                    <span className="mb-1 flex items-center justify-between">
                      <SeverityPill severity={f.severity} />
                      <span className="font-mono text-[13px] text-faint">{f.sampleId}</span>
                    </span>
                    <span className="font-medium group-hover:underline">{f.title}</span>
                  </Link>
                </li>
              ))}
              {signing.map((s) => (
                <li key={s.id}>
                  <Link to={`/samples/${s.id}`} className="group flex items-center justify-between gap-3 py-3">
                    <span>
                      <span className="font-medium group-hover:underline">{s.product}</span>
                      <span className="block font-mono text-[13px] text-faint">{s.id}</span>
                    </span>
                    <StatusPill status={s.status} />
                  </Link>
                </li>
              ))}
            </ul>
          </section>
          <section className="card p-6">
            <h2 className="text-lg font-semibold">Kinds of problem</h2>
            <ul className="mt-3 space-y-2.5">
              {p.rules.map((r) => {
                const n = r.confirmed + r.open + r.cleared,
                  most = Math.max(...p.rules.map((x) => x.confirmed + x.open + x.cleared))
                return (
                  <li key={r.rule} title={`${r.confirmed} confirmed, ${r.open} open, ${r.cleared} cleared`} className="text-sm">
                    <span className="flex justify-between">
                      <span>{r.title}</span>
                      <span className="font-mono">{n}</span>
                    </span>
                    <span className="mt-1 block h-2 rounded-r bg-ink/6">
                      <motion.span
                        initial={{ width: 0 }}
                        animate={{ width: `${(n / most) * 100}%` }}
                        transition={{ duration: 0.6 }}
                        className="block h-2 rounded-r bg-pen"
                      />
                    </span>
                  </li>
                )
              })}
            </ul>
          </section>
          <section className="card p-6">
            <h2 className="text-lg font-semibold">Just now</h2>
            <ul className="mt-3 space-y-2.5">
              {d.activity.slice(0, 6).map((a) => (
                <li key={a.seq} className="flex justify-between gap-3 text-sm">
                  <span>
                    <span className="font-medium">{a.action}</span> <span className="text-soft">{a.subject}</span>
                  </span>
                  <span className="shrink-0 text-faint">{when(a.at)}</span>
                </li>
              ))}
            </ul>
          </section>
        </div>
      </div>
    </Page>
  )
}

function Count({ to, className }: { to: number; className: string }) {
  const ref = useRef<HTMLSpanElement>(null)
  const from = useRef(0)
  useEffect(() => {
    const c = animate(from.current, to, {
      duration: 0.8,
      onUpdate: (v) => {
        if (ref.current) ref.current.textContent = String(Math.round(v))
      },
    })
    from.current = to
    return () => c.stop()
  }, [to])
  return (
    <span ref={ref} className={className}>
      {to}
    </span>
  )
}

/** One square per lab sheet, stacked by day. Every square opens the record behind it. */
function Month({ samples, days }: { samples: SampleLine[]; days: number }) {
  const go = useNavigate()
  const [tip, setTip] = useState<SampleLine | null>(null)
  const [now] = useState(() => Date.now()) // if this moved at each hover, every column would be new to React and animate again
  const columns = Array.from({ length: days }, (_, i) => {
    const at = now - (days - 1 - i) * 86_400_000
    const key = dayKey(at)
    return { at, key, list: samples.filter((s) => dayKey(s.createdAt) === key && !['waiting', 'testing'].includes(s.status)).reverse() }
  })
  const bad = (s: SampleLine) => s.openCount + s.confirmedCount > 0
  return (
    <div className="mt-8" data-guide="month">
      <div className="flex min-h-[132px] items-end gap-[3px] border-b border-line pb-1" onMouseLeave={() => setTip(null)}>
        {columns.map((c, i) => (
          <div key={c.key} className="flex min-w-0 flex-1 flex-col-reverse items-center gap-[3px]">
            {c.list.map((s) => (
              <motion.button
                key={s.id}
                initial={{ opacity: 0, y: -14 }}
                animate={{ opacity: 1, y: 0 }}
                transition={{ delay: 0.1 + i * 0.014 }}
                aria-label={`${s.id}, ${bad(s) ? 'problem found' : 'agreed'}`}
                onMouseEnter={() => setTip(s)}
                onFocus={() => setTip(s)}
                onClick={() => go(`/samples/${s.id}`)}
                className={`grid aspect-square w-full max-w-5 place-items-center rounded-[4px] transition-transform hover:scale-125 ${bad(s) ? 'bg-bad' : 'bg-[#9fc7b6]'}`}
              >
                {bad(s) && <span className="block h-[2px] w-1/2 rotate-45 rounded bg-white" />}
              </motion.button>
            ))}
          </div>
        ))}
      </div>
      <div className="mt-1.5 flex justify-between text-[13px] text-faint">
        <span>{day(columns[0].at)}</span>
        <span>{day(columns[Math.floor(days / 2)].at)}</span>
        <span>Today</span>
      </div>
      <div className="mt-3 flex min-h-6 flex-wrap items-center gap-x-5 gap-y-1 text-sm">
        {tip ? (
          <span>
            <span className="font-mono">{tip.id}</span> {tip.product}.{' '}
            <span className={bad(tip) ? 'text-bad' : 'text-ok'}>
              {bad(tip)
                ? `${tip.openCount + tip.confirmedCount} problem${tip.openCount + tip.confirmedCount > 1 ? 's' : ''}`
                : 'Everything agreed'}
            </span>
          </span>
        ) : (
          <>
            <span className="flex items-center gap-2 text-soft">
              <span className="size-3 rounded-[3px] bg-[#9fc7b6]" />
              Agreed
            </span>
            <span className="flex items-center gap-2 text-soft">
              <span className="grid size-3 place-items-center rounded-[3px] bg-bad">
                <span className="block h-[1.5px] w-1.5 rotate-45 bg-white" />
              </span>
              Problem found
            </span>
            <span className="text-faint">Point at a square, or click to open it</span>
          </>
        )}
      </div>
    </div>
  )
}

function Split({ paper, device }: { paper: number; device: number }) {
  const total = Math.max(1, paper + device)
  return (
    <div className="mt-5">
      <div className="flex h-14 gap-[2px]">
        <motion.div
          initial={{ width: 0 }}
          animate={{ width: `${(paper / total) * 100}%` }}
          transition={{ duration: 0.6 }}
          className="rounded-l-lg border border-paper-line bg-paper"
        />
        <motion.div
          initial={{ width: 0 }}
          animate={{ width: `${(device / total) * 100}%` }}
          transition={{ duration: 0.6, delay: 0.25 }}
          className="rounded-r-lg bg-glass"
        />
      </div>
      <div className="mt-2 grid text-sm" style={{ gridTemplateColumns: `${Math.max(34, (paper / total) * 100)}% 1fr` }}>
        <span>
          <b className="font-display text-xl">{paper}</b>
          <br />
          visible on paper
        </span>
        <span>
          <b className="font-display text-xl">{device}</b>
          <br />
          needed the device record
        </span>
      </div>
    </div>
  )
}
