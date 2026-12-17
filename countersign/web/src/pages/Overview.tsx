import { ArrowRight } from 'lucide-react'
import { animate, motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { day, dayKey, type FindingLine, type Overview as Data, type SampleLine, statusOrder, useGet, when, onDay } from '../api'
import { LinkButton, Loading, Page, SeverityPill, StatusPill, statusText } from '../ui'

/** The squares drop in and the numbers count up once. Coming back to the page shows it as it was. */
let shown = false

export default function Overview() {
  const { data: d, error } = useGet<Data>('/overview')
  const samples = useGet<SampleLine[]>('/samples').data
  const open = useGet<FindingLine[]>('/findings?status=open').data ?? []
  useEffect(() => {
    if (d && samples) shown = true
  })
  if (!d || !samples) return <Loading error={error} />
  const p = d.period
  const r = d.readings
  // One line for each test, with its worst problem. Four lines about one plate would hide the others.
  const worst = open
    .filter((f, i) => open.findIndex((x) => x.sampleId === f.sampleId) === i)
    .map((f) => [f, open.filter((x) => x.sampleId === f.sampleId).length - 1] as const)
  const signing = samples.filter((s) => s.status === 'ready' || s.status === 'confirm')

  return (
    <Page
      title="What the machines said"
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
                <Count to={r.fromMachine} className="font-display text-[68px] leading-none font-semibold tracking-tight" />
                <span className="ml-2 font-display text-2xl text-soft">of {r.total}</span>
              </p>
              <p className="max-w-[44ch] pb-1 text-soft">
                readings came straight from a machine. {r.fromPhoto} were read from a photo, and{' '}
                {r.typed === 1 ? '1 was' : `${r.typed} were`} typed by hand. Tests kept on paper are counted in the site report.
              </p>
            </div>
            <Month samples={samples} days={30} />
          </section>
          <section className="card p-6">
            <h2 className="text-lg font-semibold">Readings nobody used</h2>
            <p className="max-w-[62ch] text-soft">
              A reading that was taken and left out is always kept. With a reason it is usually harmless. Without one, somebody has to ask.
            </p>
            <Split explained={r.explained} unexplained={r.unexplained} />
          </section>
          {d.overdue.length > 0 && (
            <section className="card p-6">
              <h2 className="text-lg font-semibold">Plates that never came back</h2>
              <p className="text-soft">Each was given a number. Nobody has seen them since.</p>
              <ul className="mt-3 divide-y divide-line">
                {d.overdue.map((o) => (
                  <li key={o.id}>
                    <Link to={`/samples/${o.id}`} className="group flex flex-wrap items-center justify-between gap-x-4 gap-y-1 py-3">
                      <span>
                        <span className="font-medium group-hover:underline">{o.product}</span>
                        <span className="ml-2 font-mono text-[13px] text-soft">{o.id}</span>
                      </span>
                      <span className="text-sm text-bad">
                        {o.collected ? 'Collected, never counted' : 'Never collected'}. Labelled {onDay(o.labelledAt)}
                      </span>
                    </Link>
                  </li>
                ))}
              </ul>
            </section>
          )}
          {d.strays.length > 0 && (
            <section className="card p-6">
              <h2 className="text-lg font-semibold">Readings that belong to no test</h2>
              <p className="max-w-[62ch] text-soft">Somebody used a machine, and no test here knows about it. Ask who it was, and why.</p>
              <ul className="mt-3 divide-y divide-line">
                {d.strays.map((x) => (
                  <li key={`${x.boxId}:${x.seq}`} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 py-3">
                    <span>
                      <span className="font-medium">{x.machine}</span>
                      <span className="ml-2 text-sm text-soft">{x.name ? `It was called ${x.name}` : 'No test was open'}</span>
                    </span>
                    <span className="text-sm text-soft">
                      <span className="mr-3 font-mono text-[15px] text-ink">
                        {x.value ?? 'No number in it'} {x.unit}
                      </span>
                      {when(x.at)}
                    </span>
                  </li>
                ))}
              </ul>
              {d.strayCount > d.strays.length && (
                <p className="mt-2 text-sm text-soft">And {d.strayCount - d.strays.length} more. The audit trail has them all.</p>
              )}
            </section>
          )}
          <section className="card p-6">
            <h2 className="mb-1 text-lg font-semibold">Where every test is</h2>
            <p className="text-soft">All of them, however old.</p>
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
            {open.length + signing.length + d.quiet.length === 0 && (
              <p className="mt-2 text-soft">Nothing is waiting. Every test has a decision.</p>
            )}
            <ul className="mt-3 divide-y divide-line">
              {d.quiet.map((m) => (
                <li key={m.id}>
                  <Link to="/boxes" className="group block py-3">
                    <span className="font-medium text-bad group-hover:underline">{m.name} has gone quiet</span>
                    <span className="block text-sm text-soft">It last spoke {onDay(m.lastAt)}.</span>
                  </Link>
                </li>
              ))}
              {worst.map(([f, more]) => (
                <li key={f.id}>
                  <Link to={`/review?id=${f.id}`} className="group block py-3">
                    <span className="mb-1 flex items-center justify-between">
                      <SeverityPill severity={f.severity} />
                      <span className="font-mono text-[13px] text-faint">{f.sampleId}</span>
                    </span>
                    <span className="font-medium group-hover:underline">{f.title}</span>
                    {more > 0 && <span className="block text-sm text-soft">and {more} more in this test</span>}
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
            <p className="text-soft">
              {p.problems === 0 ? 'None found in the last 30 days.' : `${p.problems} found in the last 30 days, decided or not.`}
            </p>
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
                        initial={shown ? false : { width: 0 }}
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
            <h2 className="text-lg font-semibold">What happened last</h2>
            <ul data-rolls className="mt-3 space-y-2.5">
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
  const from = useRef(shown ? to : 0)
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

/** One square per test, stacked by day. Every square opens the record behind it. */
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
                initial={shown ? false : { opacity: 0, y: -14 }}
                animate={{ opacity: 1, y: 0 }}
                transition={{ delay: 0.1 + i * 0.014 }}
                aria-label={`${s.id}, ${bad(s) ? 'problem found' : 'no problem'}`}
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
                : 'No problem'}
            </span>
          </span>
        ) : (
          <>
            <span className="flex items-center gap-2 text-soft">
              <span className="size-3 rounded-[3px] bg-[#9fc7b6]" />
              No problem
            </span>
            <span className="flex items-center gap-2 text-soft">
              <span className="grid size-3 place-items-center rounded-[3px] bg-bad">
                <span className="block h-[1.5px] w-1.5 rotate-45 bg-white" />
              </span>
              Problem found
            </span>
            <span className="text-faint">Each square is one test. Point at it, or click to open it</span>
          </>
        )}
      </div>
    </div>
  )
}

function Split({ explained, unexplained }: { explained: number; unexplained: number }) {
  const total = Math.max(1, explained + unexplained)
  if (explained + unexplained === 0) return <p className="mt-4 text-soft">None in the last 30 days.</p>
  return (
    <div className="mt-5">
      <div className="flex h-12 gap-[2px]">
        {explained > 0 && (
          <motion.div
            initial={shown ? false : { width: 0 }}
            animate={{ width: `${(explained / total) * 100}%` }}
            transition={{ duration: 0.6 }}
            className="rounded-l-lg bg-[#9fc7b6]"
          />
        )}
        {unexplained > 0 && (
          <motion.div
            initial={shown ? false : { width: 0 }}
            animate={{ width: `${(unexplained / total) * 100}%` }}
            transition={{ duration: 0.6, delay: 0.2 }}
            className="rounded-r-lg bg-bad"
          />
        )}
      </div>
      <div className="mt-2 flex justify-between gap-6 text-sm">
        <span>
          <b className="font-display text-xl">{explained}</b> with a reason
        </span>
        <span className="text-right">
          <b className="font-display text-xl">{unexplained}</b> with no reason
        </span>
      </div>
    </div>
  )
}
